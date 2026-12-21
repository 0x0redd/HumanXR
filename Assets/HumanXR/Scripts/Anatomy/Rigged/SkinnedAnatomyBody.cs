using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace HumanXR
{
    /// <summary>
    /// The BodyParts3D anatomy (real bones, muscles, organs, nerves, skin) skinned to a 19-bone rig and
    /// driven by the reconstructed 3D pose of the selected person.
    ///
    /// Retargeting: torso bones take position and orientation from the shoulder / hip keypoints; every
    /// limb bone hangs off its parent's anatomical joint (carried from the rest pose) and is swung toward
    /// the observed child keypoint. Directions come from the person, proportions from the calibrated
    /// <see cref="BodyProfile"/>, so the body always stays connected even when a keypoint is noisy.
    /// </summary>
    public class SkinnedAnatomyBody : MonoBehaviour
    {
        [SerializeField] TextAsset rigJson;
        [SerializeField] TextAsset skeletonData, muscleData, organData, nervousData, skinData;
        [SerializeField] Shader shader;
        [Tooltip("Share of arm elevation taken by the clavicle/scapula (scapulohumeral rhythm, roughly 1:2).")]
        [SerializeField, Range(0f, 0.6f)] float girdleRhythm = 0.33f;

        public class LayerRuntime
        {
            public AnatomyLayerData Data;
            public SkinnedMeshRenderer Renderer;
            public Material Material;
            public Texture2D StateTexture;
            public Color32[] State;
            public float Alpha;
        }

        public bool IsLoaded { get; private set; }
        public string LoadError { get; private set; }
        public readonly List<LayerRuntime> Layers = new();
        public int BoneCount => _bones?.Length ?? 0;
        /// <summary>0..1 per bone: 1 if its driving keypoints were observed, lower if it was inferred or left at rest.</summary>
        public float[] BoneConfidence { get; private set; }
        /// <summary>Joint angular speed (deg/s) of each bone relative to its parent, smoothed.</summary>
        public float[] BoneAngularSpeed { get; private set; }
        public int[] BoneParent { get; private set; }
        public string[] BoneNames { get; private set; }

        Transform _rig;
        Transform[] _bones;
        Vector3[] _restHead, _restTail;
        Quaternion[] _restRot;
        Matrix4x4[] _restInv;          // rest world -> bone local
        Matrix4x4[] _skin;             // bone localToWorld * bindpose, refreshed after each pose
        Quaternion[] _delta, _prevLocal;
        double _prevPoseTime = -1;
        readonly BodyProfile _reference = new();
        static readonly int AlphaId = Shader.PropertyToID("_Alpha");
        static readonly int StateId = Shader.PropertyToID("_PartState");

        // bone indices (fixed by build_anatomy_rig.py)
        const int Pelvis = 0, Spine = 1, Chest = 2, Neck = 3, Head = 4,
                  LClav = 5, LUpper = 6, LFore = 7, LHand = 8, RClav = 9, RUpper = 10, RFore = 11, RHand = 12,
                  LThigh = 13, LShin = 14, LFoot = 15, RThigh = 16, RShin = 17, RFoot = 18;

        void Awake() => Load();

        bool _loadAttempted;

        /// <summary>Builds the rig and layer meshes once (safe to call repeatedly).</summary>
        public void Load()
        {
            if (IsLoaded || _loadAttempted) return;
            _loadAttempted = true;
            try
            {
                if (rigJson == null || skeletonData == null) { LoadError = "anatomy data not assigned"; return; }
                if (shader == null) shader = Shader.Find("HumanXR/AnatomySkinned");
                BuildRig(JsonUtility.FromJson<AnatomyRigJson>(rigJson.text));
                AddLayer(skeletonData, AnatomyLayer.Skeleton, 3000);
                AddLayer(organData, AnatomyLayer.Organs, 3001);
                AddLayer(nervousData, AnatomyLayer.Nervous, 3002);
                AddLayer(muscleData, AnatomyLayer.Muscles, 3003);
                AddLayer(skinData, AnatomyLayer.Skin, 3004);
                RefreshSkinMatrices();
                IsLoaded = true;
            }
            catch (System.Exception e)
            {
                LoadError = e.Message;
                Debug.LogError("[HumanXR] Could not load the anatomy model: " + e);
            }
        }

        void BuildRig(AnatomyRigJson rig)
        {
            int n = rig.bones.Length;
            if (n != 19) throw new System.FormatException($"expected 19 rig bones, got {n} - rebuild with Tools~/build_anatomy_rig.py");
            _rig = new GameObject("Rig").transform;
            _rig.SetParent(transform, false);
            _bones = new Transform[n]; _restHead = new Vector3[n]; _restTail = new Vector3[n];
            _restRot = new Quaternion[n]; _restInv = new Matrix4x4[n]; _skin = new Matrix4x4[n];
            _delta = new Quaternion[n]; _prevLocal = new Quaternion[n];
            BoneConfidence = new float[n]; BoneAngularSpeed = new float[n]; BoneParent = new int[n]; BoneNames = new string[n];
            for (int i = 0; i < n; i++)
            {
                var b = rig.bones[i];
                BoneNames[i] = b.name; BoneParent[i] = b.parent;
                _restHead[i] = new Vector3(b.head[0], b.head[1], b.head[2]);
                _restTail[i] = new Vector3(b.tail[0], b.tail[1], b.tail[2]);
                // Torso bones keep the world axes so their non-uniform scale is width / height / depth.
                _restRot[i] = i is Pelvis or Spine or Chest ? Quaternion.identity
                            : Quaternion.FromToRotation(Vector3.up, _restTail[i] - _restHead[i]);
                var t = new GameObject(b.name).transform;
                t.SetParent(_rig, false);
                _bones[i] = t;
                _delta[i] = _prevLocal[i] = Quaternion.identity;
            }
            ResetToRest();
            for (int i = 0; i < n; i++) _restInv[i] = Matrix4x4.TRS(_restHead[i], _restRot[i], Vector3.one).inverse;
        }

        public void ResetToRest()
        {
            for (int i = 0; i < _bones.Length; i++)
            {
                _bones[i].SetPositionAndRotation(transform.TransformPoint(_restHead[i]), transform.rotation * _restRot[i]);
                _bones[i].localScale = Vector3.one;
                _delta[i] = Quaternion.identity;
            }
        }

        void AddLayer(TextAsset data, AnatomyLayer layer, int queue)
        {
            if (data == null) return;
            var d = AnatomyLayerData.Load(data.bytes, layer);
            var go = new GameObject("Layer_" + layer);
            go.transform.SetParent(transform, false);
            var smr = go.AddComponent<SkinnedMeshRenderer>();
            var bind = new Matrix4x4[_bones.Length];
            for (int i = 0; i < bind.Length; i++) bind[i] = _bones[i].worldToLocalMatrix * go.transform.localToWorldMatrix;
            d.Mesh.bindposes = bind;
            smr.sharedMesh = d.Mesh;
            smr.bones = _bones;
            smr.quality = SkinQuality.Bone4;
            smr.updateWhenOffscreen = false;
            smr.localBounds = new Bounds(Vector3.zero, Vector3.one * 60f);   // follows the person anywhere in the room
            smr.shadowCastingMode = ShadowCastingMode.Off;
            smr.receiveShadows = false;
            smr.lightProbeUsage = LightProbeUsage.Off;
            smr.reflectionProbeUsage = ReflectionProbeUsage.Off;
            smr.skinnedMotionVectors = false;

            var mat = new Material(shader) { name = "Anatomy " + layer, renderQueue = queue };
            var tex = new Texture2D(Mathf.Max(1, d.Parts.Length), 1, TextureFormat.RGBA32, false, true)
            { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, name = "PartState " + layer };
            var state = new Color32[d.Parts.Length];
            for (int i = 0; i < state.Length; i++) state[i] = new Color32(0, 0, 255, 255);
            tex.SetPixels32(state); tex.Apply(false, false);
            mat.SetTexture(StateId, tex);
            mat.SetFloat(AlphaId, 0f);
            smr.sharedMaterial = mat;
            Layers.Add(new LayerRuntime { Data = d, Renderer = smr, Material = mat, StateTexture = tex, State = state });
        }

        void OnDestroy()
        {
            foreach (var l in Layers)
            {
                if (l.Material != null) Destroy(l.Material);
                if (l.StateTexture != null) Destroy(l.StateTexture);
                if (l.Data?.Mesh != null) Destroy(l.Data.Mesh);
            }
        }

        public void SetLayerAlpha(LayerRuntime l, float a)
        {
            l.Alpha = a;
            l.Material.SetFloat(AlphaId, a);
            l.Renderer.enabled = a > 0.005f || HasHighlight(l);
        }

        static bool HasHighlight(LayerRuntime l)
        {
            foreach (var s in l.State) if (s.r > 0) return true;
            return false;
        }

        public void PushState(LayerRuntime l)
        {
            l.StateTexture.SetPixels32(l.State);
            l.StateTexture.Apply(false, false);
        }

        // ------------------------------------------------------------------------------- posing
        Vector3 Carry(int bone, Vector3 restPoint) => _bones[bone].localToWorldMatrix.MultiplyPoint3x4(_restInv[bone].MultiplyPoint3x4(restPoint));

        void Set(int i, Vector3 pos, Quaternion delta, Vector3 scale)
        {
            _delta[i] = delta;
            _bones[i].SetPositionAndRotation(pos, delta * _restRot[i]);
            _bones[i].localScale = scale;
        }

        Vector3 RestDir(int i) => (_restTail[i] - _restHead[i]).normalized;

        /// <summary>Rotation that keeps the parent's twist but swings the bone onto <paramref name="target"/>.</summary>
        Quaternion Aim(int i, Quaternion parentDelta, Vector3 target)
        {
            Vector3 from = parentDelta * RestDir(i);
            if (target.sqrMagnitude < 1e-8f) return parentDelta;
            return Quaternion.FromToRotation(from, target.normalized) * parentDelta;
        }

        static float Clamp(float v, float lo, float hi) => Mathf.Clamp(float.IsFinite(v) ? v : 1f, lo, hi);

        public void UpdatePose(BodyPose3D pose, BodyProfile profile)
        {
            if (!IsLoaded || !pose.HasTorso) return;
            // Keep the rig in world space regardless of where this object sits in the hierarchy.
            transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            transform.localScale = Vector3.one;

            float sw = Clamp(profile.ShoulderWidth / _reference.ShoulderWidth, 0.7f, 1.4f);
            float shw = Clamp(profile.HipWidth / _reference.HipWidth, 0.7f, 1.4f);
            float sh = Clamp(profile.TorsoLength / _reference.TorsoLength, 0.7f, 1.4f);
            float st = Mathf.Sqrt(sw * sh);
            float sUpper = Clamp(profile.UpperArm / _reference.UpperArm, 0.7f, 1.4f);
            float sFore = Clamp(profile.Forearm / _reference.Forearm, 0.7f, 1.4f);
            float sThigh = Clamp(profile.Thigh / _reference.Thigh, 0.7f, 1.4f);
            float sShin = Clamp(profile.Shin / _reference.Shin, 0.7f, 1.4f);

            bool U(Kp k) => pose.Usable(k);
            bool V(Kp k) => pose.Valid[(int)k];
            Vector3 up = pose.ShoulderMid - pose.HipMid;
            up = up.sqrMagnitude > 1e-6f ? up.normalized : Vector3.up;

            // --- torso -------------------------------------------------------------------------
            Quaternion chestRot = Frame(pose[Kp.RightShoulder] - pose[Kp.LeftShoulder], up, pose.TorsoRotation);
            Quaternion pelvisRot = Frame(pose[Kp.RightHip] - pose[Kp.LeftHip], up, pose.TorsoRotation);
            Set(Pelvis, pose.HipMid, pelvisRot, new Vector3(shw, sh, st));
            Set(Spine, Vector3.Lerp(pose.HipMid, pose.ShoulderMid, 0.3f), Quaternion.Slerp(pelvisRot, chestRot, 0.5f),
                new Vector3((sw + shw) * 0.5f, sh, st));
            Set(Chest, pose.ShoulderMid, chestRot, new Vector3(sw, sh, st));
            BoneConfidence[Pelvis] = V(Kp.LeftHip) && V(Kp.RightHip) ? 1f : 0.45f;
            BoneConfidence[Spine] = BoneConfidence[Pelvis];
            BoneConfidence[Chest] = 1f;

            // --- neck & head ---------------------------------------------------------------------
            Vector3 neckPos = Carry(Chest, _restHead[Neck]);
            Vector3 toHead = pose.HeadCenter - neckPos;
            float neckRest = (_restTail[Neck] - _restHead[Neck]).magnitude;
            Quaternion neckDelta = Aim(Neck, chestRot, toHead);
            Set(Neck, neckPos, neckDelta, new Vector3(st, Clamp(toHead.magnitude / neckRest, 0.75f * sh, 1.3f * sh), st));
            Quaternion headDelta = neckDelta;
            bool face = V(Kp.Nose) && (V(Kp.LeftEar) || V(Kp.RightEar) || (V(Kp.LeftEye) && V(Kp.RightEye)));
            if (face)
            {
                Vector3 back = V(Kp.LeftEar) && V(Kp.RightEar) ? (pose[Kp.LeftEar] + pose[Kp.RightEar]) * 0.5f
                             : V(Kp.LeftEar) ? pose[Kp.LeftEar] : V(Kp.RightEar) ? pose[Kp.RightEar]
                             : (pose[Kp.LeftEye] + pose[Kp.RightEye]) * 0.5f - chestRot * Vector3.forward * 0.08f;
                Vector3 headUp = neckDelta * Vector3.up;
                Vector3 fwd = Vector3.ProjectOnPlane(pose[Kp.Nose] - back, headUp);
                if (fwd.sqrMagnitude > 1e-6f) headDelta = Quaternion.LookRotation(fwd.normalized, headUp);
            }
            Set(Head, Carry(Neck, _restTail[Neck]), headDelta, Vector3.one * Mathf.Lerp(1f, sh, 0.5f));
            BoneConfidence[Neck] = BoneConfidence[Head] = face ? 1f : 0.6f;

            // --- arms -----------------------------------------------------------------------------
            Arm(pose, LClav, LUpper, LFore, LHand, Kp.LeftShoulder, Kp.LeftElbow, Kp.LeftWrist, chestRot, sw, st, sUpper, sFore);
            Arm(pose, RClav, RUpper, RFore, RHand, Kp.RightShoulder, Kp.RightElbow, Kp.RightWrist, chestRot, sw, st, sUpper, sFore);

            // --- legs -----------------------------------------------------------------------------
            Leg(pose, LThigh, LShin, LFoot, Kp.LeftHip, Kp.LeftKnee, Kp.LeftAnkle, pelvisRot, st, sThigh, sShin);
            Leg(pose, RThigh, RShin, RFoot, Kp.RightHip, Kp.RightKnee, Kp.RightAnkle, pelvisRot, st, sThigh, sShin);

            UpdateJointSpeeds(pose.Time);
            RefreshSkinMatrices();
        }

        static Quaternion Frame(Vector3 right, Vector3 up, Quaternion fallback)
        {
            Vector3 fwd = Vector3.Cross(right, up);
            return fwd.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(fwd.normalized, up) : fallback;
        }

        void Arm(BodyPose3D pose, int clav, int upper, int fore, int hand, Kp sh, Kp el, Kp wr,
                 Quaternion chestRot, float sw, float st, float sUpper, float sFore)
        {
            bool elbow = pose.Usable(sh) && pose.Usable(el);
            bool wrist = elbow && pose.Usable(wr);

            Vector3 armTarget = elbow ? pose[el] - pose[sh] : chestRot * RestDir(upper);
            // Shoulder girdle: clavicle + scapula follow part of the arm's swing (mostly elevation).
            Quaternion armSwing = Quaternion.FromToRotation(chestRot * RestDir(upper), armTarget.normalized);
            Quaternion clavDelta = Quaternion.Slerp(Quaternion.identity, armSwing, girdleRhythm) * chestRot;
            Set(clav, Carry(Chest, _restHead[clav]), clavDelta, new Vector3(st, sw, st));

            Quaternion upperDelta = Aim(upper, chestRot, armTarget);
            Set(upper, Carry(clav, _restTail[clav]), upperDelta, new Vector3(st, sUpper, st));

            Quaternion foreDelta = wrist ? Aim(fore, upperDelta, pose[wr] - pose[el]) : upperDelta;
            Set(fore, Carry(upper, _restTail[upper]), foreDelta, new Vector3(st, sFore, st));
            Set(hand, Carry(fore, _restTail[fore]), foreDelta, Vector3.one * st);

            float cu = elbow ? (pose.Valid[(int)el] ? 1f : 0.45f) : 0.25f;
            float cf = wrist ? (pose.Valid[(int)wr] ? 1f : 0.45f) : 0.25f;
            BoneConfidence[clav] = 1f; BoneConfidence[upper] = cu; BoneConfidence[fore] = BoneConfidence[hand] = Mathf.Min(cu, cf);
        }

        void Leg(BodyPose3D pose, int thigh, int shin, int foot, Kp hip, Kp knee, Kp ankle, Quaternion pelvisRot,
                 float st, float sThigh, float sShin)
        {
            bool k = pose.Usable(hip) && pose.Usable(knee);
            bool a = k && pose.Usable(ankle);
            Quaternion thighDelta = k ? Aim(thigh, pelvisRot, pose[knee] - pose[hip]) : pelvisRot;
            Set(thigh, Carry(Pelvis, _restHead[thigh]), thighDelta, new Vector3(st, sThigh, st));
            Quaternion shinDelta = a ? Aim(shin, thighDelta, pose[ankle] - pose[knee]) : thighDelta;
            Set(shin, Carry(thigh, _restTail[thigh]), shinDelta, new Vector3(st, sShin, st));
            // Feet: no foot keypoints in COCO-17, so keep them level and facing where the pelvis faces.
            Vector3 fwd = Vector3.ProjectOnPlane(shinDelta * Vector3.forward, Vector3.up);
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.ProjectOnPlane(pelvisRot * Vector3.forward, Vector3.up);
            Quaternion footDelta = fwd.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(fwd.normalized, Vector3.up) : Quaternion.identity;
            Set(foot, Carry(shin, _restTail[shin]), footDelta, Vector3.one * st);

            float ck = k ? (pose.Valid[(int)knee] ? 1f : 0.45f) : 0.25f;
            float ca = a ? (pose.Valid[(int)ankle] ? 1f : 0.45f) : 0.25f;
            BoneConfidence[thigh] = ck; BoneConfidence[shin] = BoneConfidence[foot] = Mathf.Min(ck, ca);
        }

        void UpdateJointSpeeds(double t)
        {
            float dt = (float)(t - _prevPoseTime);
            bool ok = _prevPoseTime > 0 && dt > 1e-3f && dt < 0.5f;
            for (int i = 0; i < _bones.Length; i++)
            {
                int p = BoneParent[i];
                Quaternion local = p >= 0 ? Quaternion.Inverse(_delta[p]) * _delta[i] : _delta[i];
                float speed = ok ? Quaternion.Angle(local, _prevLocal[i]) / dt : 0f;
                BoneAngularSpeed[i] = Mathf.Lerp(BoneAngularSpeed[i], p >= 0 ? speed : 0f, 0.35f);
                _prevLocal[i] = local;
            }
            _prevPoseTime = t;
        }

        void RefreshSkinMatrices()
        {
            for (int i = 0; i < _bones.Length; i++) _skin[i] = _bones[i].localToWorldMatrix * _restInv[i];
        }

        // ------------------------------------------------------------------------------- queries
        /// <summary>Current world position of a rest-pose point carried by <paramref name="bone"/>.</summary>
        public Vector3 WorldPoint(int bone, Vector3 restPoint) => _skin[bone].MultiplyPoint3x4(restPoint);

        public Vector3 PartCenter(AnatomyPartInfo p) => WorldPoint(p.Bone, p.RestCenter);

        /// <summary>
        /// Finds the visible structure under a pointer ray using each part's sample points.
        /// Nearer structures win; nearly invisible layers only when nothing else is close.
        /// </summary>
        public bool Pick(Ray ray, float minLayerAlpha, out LayerRuntime layer, out AnatomyPartInfo part, out Vector3 point)
        {
            layer = null; part = null; point = default;
            if (!IsLoaded) return false;
            float best = float.MaxValue;
            foreach (var l in Layers)
            {
                if (!l.Renderer.enabled || l.Alpha < 0.02f) continue;
                float penalty = l.Alpha < minLayerAlpha ? 0.6f : 0f;
                foreach (var p in l.Data.Parts)
                {
                    if (l.State[p.Index].b < 40) continue;
                    for (int s = 0; s < p.Samples.Length; s++)
                    {
                        Vector3 w = _skin[p.SampleBones[s]].MultiplyPoint3x4(p.Samples[s]);
                        Vector3 rel = w - ray.origin;
                        float t = Vector3.Dot(rel, ray.direction);
                        if (t < 0.05f) continue;
                        float perp = (rel - ray.direction * t).magnitude;
                        float tol = 0.03f + 0.012f * t;
                        if (perp > tol) continue;
                        float score = t + penalty + perp * 2f;
                        if (score < best) { best = score; layer = l; part = p; point = w; }
                    }
                }
            }
            return part != null;
        }
    }
}
