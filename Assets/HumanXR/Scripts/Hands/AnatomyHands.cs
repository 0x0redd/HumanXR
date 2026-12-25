using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Hands;

namespace HumanXR
{
    /// <summary>
    /// Anatomy on the user's own hands: the BodyParts3D bones, muscles and tendons, arteries and veins and
    /// skin of each hand, skinned to the 26 hand joints and driven by hand tracking (Unity XR Hands, so it
    /// runs on any OpenXR headset with XR_EXT_hand_tracking). Layers follow the app's view mode.
    /// In the Editor without hand tracking, the Blender test animations play on hands held in front of
    /// the camera so the overlay can be checked without a headset.
    /// </summary>
    public class AnatomyHands : MonoBehaviour
    {
        [SerializeField] GameObject leftModel, rightModel;
        [Tooltip("Assets/HumanXR/Art/Hands/AnatomyHands.json: names of the structures in each layer.")]
        [SerializeField] TextAsset partsJson;
        [SerializeField] Shader shader;
        [Tooltip("Space the hand joint poses are given in (the XR origin / OVRCameraRig TrackingSpace). Defaults to the viewer's parent.")]
        [SerializeField] Transform trackingSpace;
        [SerializeField] Transform viewer;
        [SerializeField] AnimationClip[] leftClips, rightClips;
        [Tooltip("In the Editor, play the test animations when no hand tracking is running.")]
        [SerializeField] bool previewWithoutTracking = true;
        [SerializeField] float fadeSpeed = 6f;
        [Tooltip("Joint speed (deg/s) at which a structure is fully highlighted in Movement mode.")]
        [SerializeField] float movingSpeed = 180f;

        public ViewMode Mode { get; set; } = ViewMode.Combined;
        /// <summary>False hides the hands whatever the tracking state.</summary>
        public bool Visible { get; set; } = true;
        public bool IsTracked(bool left) => (left ? _left : _right)?.Tracked ?? false;
        public bool Previewing { get; private set; }
        public string Status { get; private set; } = "";

        static readonly string[] LayerNames = { "Bones", "Muscles", "Vessels", "Skin" };
        static readonly int AlphaId = Shader.PropertyToID("_Alpha");
        static readonly int StateId = Shader.PropertyToID("_PartState");
        static readonly List<XRHandSubsystem> s_Subsystems = new();
        static readonly string[] PreviewOrder = { "Wave", "Fist", "Pinch", "Point" };

        class Layer
        {
            public int Kind;
            public SkinnedMeshRenderer Renderer;
            public Material Material;
            public Texture2D StateTexture;
            public Color32[] State;
            public int[] PartJoint;
        }

        class Hand
        {
            public bool Left;
            public HandRig Rig;
            public readonly List<Layer> Layers = new();
            public readonly Vector3[] Joints = new Vector3[HandJoints.Count];
            public readonly Quaternion[] PrevFrames = new Quaternion[HandJoints.Count];
            public readonly float[] Speed = new float[HandJoints.Count];
            public bool Tracked, HasPose;
            public float LastSeen = -10f, Alpha, PrevTime = -1f;
            public GameObject PreviewSource;
            public Transform[] PreviewBones;
            public AnimationClip[] Clips;
        }

        Hand _left, _right;
        XRHandSubsystem _subsystem;
        [Serializable] class PartsFile { public LayerInfo[] layers; }
        [Serializable] class LayerInfo { public string name; public PartInfo[] parts; }
        [Serializable] class PartInfo { public string name, id, concept, system, joint; }

        void Awake()
        {
            if (shader == null) shader = Shader.Find("HumanXR/AnatomySkinned");
            if (viewer == null && Camera.main != null) viewer = Camera.main.transform;
            if (trackingSpace == null && viewer != null) trackingSpace = viewer.parent;
            var parts = partsJson != null ? JsonUtility.FromJson<PartsFile>(partsJson.text) : null;
            _left = CreateHand(leftModel, true, parts, leftClips);
            _right = CreateHand(rightModel, false, parts, rightClips);
        }

        Hand CreateHand(GameObject model, bool left, PartsFile parts, AnimationClip[] clips)
        {
            if (model == null) { Status = "hand models not assigned"; return null; }
            var inst = Instantiate(model, transform, false);
            inst.name = left ? "Anatomy Hand (left)" : "Anatomy Hand (right)";
            foreach (var a in inst.GetComponentsInChildren<Animator>(true)) Destroy(a);
            var rig = new HandRig(inst.transform);
            if (!rig.IsValid)
            {
                Debug.LogError($"[HumanXR] {model.name}: missing hand bones {rig.Missing} - rebuild with Tools~/blender_build_hands.py");
                Destroy(inst);
                Status = "hand model has no hand bones";
                return null;
            }
            var hand = new Hand { Left = left, Rig = rig, Clips = clips };
            int queue = 3010;
            foreach (var r in rig.Renderers)
            {
                int kind = Array.FindIndex(LayerNames, n => r.name.StartsWith(n, StringComparison.OrdinalIgnoreCase));
                if (kind < 0) { r.enabled = false; continue; }
                var info = parts?.layers != null && kind < parts.layers.Length ? parts.layers[kind] : null;
                int count = Mathf.Max(1, info?.parts?.Length ?? 1);
                var mat = new Material(shader) { name = $"Hand {LayerNames[kind]}", renderQueue = queue + kind };
                var tex = new Texture2D(count, 1, TextureFormat.RGBA32, false, true)
                { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, name = "HandPartState " + LayerNames[kind] };
                var state = new Color32[count];
                for (int i = 0; i < count; i++) state[i] = new Color32(0, 0, 255, 255);
                tex.SetPixels32(state); tex.Apply(false, false);
                mat.SetTexture(StateId, tex);
                mat.SetFloat(AlphaId, 0f);
                r.sharedMaterial = mat;
                r.enabled = false;
                var partJoint = new int[count];
                for (int i = 0; i < count; i++)
                    partJoint[i] = info?.parts != null && i < info.parts.Length ? Mathf.Max(0, Array.IndexOf(HandJoints.Names, info.parts[i].joint)) : 0;
                hand.Layers.Add(new Layer { Kind = kind, Renderer = r, Material = mat, StateTexture = tex, State = state, PartJoint = partJoint });
            }
            rig.ResetToRest();
            return hand;
        }

        void OnDisable() => Unsubscribe();

        void OnDestroy()
        {
            foreach (var h in new[] { _left, _right })
            {
                if (h == null) continue;
                foreach (var l in h.Layers) { Destroy(l.Material); Destroy(l.StateTexture); }
                if (h.PreviewSource != null) Destroy(h.PreviewSource);
            }
        }

        // ---------------------------------------------------------------------------- tracking
        void FindSubsystem()
        {
            if (_subsystem != null && _subsystem.running) return;
            Unsubscribe();
            SubsystemManager.GetSubsystems(s_Subsystems);
            foreach (var s in s_Subsystems)
            {
                if (!s.running) continue;
                _subsystem = s;
                _subsystem.updatedHands += OnUpdatedHands;
                Debug.Log("[HumanXR] Hand tracking: " + s.subsystemDescriptor.id);
                break;
            }
        }

        void Unsubscribe()
        {
            if (_subsystem != null) _subsystem.updatedHands -= OnUpdatedHands;
            _subsystem = null;
        }

        void OnUpdatedHands(XRHandSubsystem s, XRHandSubsystem.UpdateSuccessFlags flags, XRHandSubsystem.UpdateType type)
        {
            Read(_left, s.leftHand, (flags & XRHandSubsystem.UpdateSuccessFlags.LeftHandJoints) != 0);
            Read(_right, s.rightHand, (flags & XRHandSubsystem.UpdateSuccessFlags.RightHandJoints) != 0);
        }

        void Read(Hand h, XRHand xr, bool ok)
        {
            if (h == null) return;
            h.Tracked = ok && xr.isTracked;
            if (!h.Tracked) return;
            for (int j = 0; j < HandJoints.Count; j++)
            {
                if (!xr.GetJoint(XRHandJointIDUtility.FromIndex(j)).TryGetPose(out var pose)) { h.Tracked = false; return; }
                Vector3 world = trackingSpace != null ? trackingSpace.TransformPoint(pose.position) : pose.position;
                h.Joints[j] = h.Rig.Root.InverseTransformPoint(world);
            }
            h.LastSeen = Time.unscaledTime;
            Pose(h);
        }

        void Pose(Hand h)
        {
            h.Rig.Apply(h.Joints);
            float now = Time.unscaledTime, dt = now - h.PrevTime;
            if (h.HasPose && dt > 1e-3f)
            {
                float k = 1f - Mathf.Exp(-dt / 0.12f);
                for (int j = 0; j < HandJoints.Count; j++)
                {
                    float speed = Quaternion.Angle(h.PrevFrames[j], h.Rig.LiveFrames[j]) / dt;
                    h.Speed[j] = Mathf.Lerp(h.Speed[j], speed, k);
                }
            }
            if (dt > 1e-3f || !h.HasPose)
            {
                Array.Copy(h.Rig.LiveFrames, h.PrevFrames, HandJoints.Count);
                h.PrevTime = now;
            }
            h.HasPose = true;
        }

        // ---------------------------------------------------------------------------- per frame
        void Update()
        {
            FindSubsystem();
            Previewing = previewWithoutTracking && Application.isEditor && _subsystem == null;
            if (Previewing) UpdatePreview();
            else foreach (var h in new[] { _left, _right }) if (h != null && h.PreviewSource != null) h.PreviewSource.SetActive(false);

            UpdateLook(_left);
            UpdateLook(_right);
            Status = _left == null || _right == null ? Status
                   : Previewing ? "hands: Editor preview"
                   : _subsystem == null ? "hand tracking off"
                   : $"hands: {(_left.Tracked ? "L" : "-")}{(_right.Tracked ? "R" : "-")}";
        }

        void UpdateLook(Hand h)
        {
            if (h == null) return;
            bool show = Visible && (Previewing ? h.HasPose : h.Tracked || Time.unscaledTime - h.LastSeen < 0.15f);
            h.Alpha = Mathf.MoveTowards(h.Alpha, show ? 1f : 0f, fadeSpeed * Time.unscaledDeltaTime);
            foreach (var l in h.Layers)
            {
                float a = LayerAlpha(Mode, l.Kind) * h.Alpha;
                l.Material.SetFloat(AlphaId, a);
                l.Renderer.enabled = a > 0.005f;
                if (!l.Renderer.enabled || l.Kind != 1) continue;
                // Movement mode: muscles and tendons of the moving joints light up
                bool movement = Mode == ViewMode.Movement;
                bool changed = false;
                for (int i = 0; i < l.State.Length; i++)
                {
                    byte g = movement ? (byte)(Mathf.Clamp01(h.Speed[l.PartJoint[i]] / movingSpeed) * 255) : (byte)0;
                    if (l.State[i].g != g) { l.State[i].g = g; changed = true; }
                }
                if (changed) { l.StateTexture.SetPixels32(l.State); l.StateTexture.Apply(false, false); }
            }
        }

        /// <summary>Layer opacity per view mode: 0 bones, 1 muscles/tendons, 2 vessels, 3 skin.</summary>
        public static float LayerAlpha(ViewMode mode, int layer) => (mode, layer) switch
        {
            (ViewMode.Skeleton, 0) => 0.95f,
            (ViewMode.Skeleton, 3) => 0.10f,
            (ViewMode.Muscles, 0) => 0.25f,
            (ViewMode.Muscles, 1) => 0.85f,
            (ViewMode.Muscles, 3) => 0.08f,
            (ViewMode.Organs, 0) => 0.25f,
            (ViewMode.Organs, 2) => 0.90f,
            (ViewMode.Organs, 3) => 0.08f,
            (ViewMode.Combined, 0) => 0.80f,
            (ViewMode.Combined, 1) => 0.30f,
            (ViewMode.Combined, 2) => 0.70f,
            (ViewMode.Combined, 3) => 0.12f,
            (ViewMode.Movement, 0) => 0.50f,
            (ViewMode.Movement, 1) => 0.45f,
            (ViewMode.Movement, 2) => 0.15f,
            (ViewMode.Movement, 3) => 0.08f,
            _ => 0f,
        };

        // ---------------------------------------------------------------------------- Editor preview
        void UpdatePreview()
        {
            if (viewer == null) { if (Camera.main == null) return; viewer = Camera.main.transform; }
            Vector3 fwd = Vector3.ProjectOnPlane(viewer.forward, Vector3.up);
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
            fwd.Normalize();
            Vector3 right = Vector3.Cross(Vector3.up, fwd);
            Vector3 anchor = viewer.position + fwd * 0.45f + Vector3.down * 0.12f;
            PreviewHand(_left, anchor - right * 0.11f, fwd, leftModel);
            PreviewHand(_right, anchor + right * 0.11f, fwd, rightModel);
        }

        void PreviewHand(Hand h, Vector3 wristTarget, Vector3 fwd, GameObject model)
        {
            if (h == null || h.Clips == null || h.Clips.Length == 0) return;
            if (h.PreviewSource == null)
            {
                h.PreviewSource = Instantiate(model);
                h.PreviewSource.name = "Preview pose source " + (h.Left ? "L" : "R");
                h.PreviewSource.hideFlags = HideFlags.DontSave | HideFlags.HideInHierarchy;
                foreach (var r in h.PreviewSource.GetComponentsInChildren<Renderer>(true)) r.enabled = false;
                h.PreviewBones = new Transform[HandJoints.Count];
                var all = h.PreviewSource.GetComponentsInChildren<Transform>(true);
                for (int j = 0; j < HandJoints.Count; j++)
                    foreach (var tr in all) if (tr.name == HandJoints.Names[j]) { h.PreviewBones[j] = tr; break; }
            }
            h.PreviewSource.SetActive(true);
            // like your own hands held up in front of you: backs towards you, fingers up
            var rot = Quaternion.LookRotation(fwd, Vector3.up) * Quaternion.Euler(0, 0, 180);
            var src = h.PreviewSource.transform;
            src.SetPositionAndRotation(wristTarget - rot * h.Rig.RestPositions[HandJoints.Wrist], rot);

            float total = 0;
            var order = new List<AnimationClip>();
            foreach (var n in PreviewOrder)
                foreach (var c in h.Clips) if (c != null && c.name.EndsWith(n)) { order.Add(c); total += c.length; break; }
            if (order.Count == 0 || total <= 0) return;
            float t = Time.time % total;
            foreach (var c in order)
            {
                if (t <= c.length) { c.SampleAnimation(h.PreviewSource, t); break; }
                t -= c.length;
            }
            for (int j = 0; j < HandJoints.Count; j++)
                h.Joints[j] = h.PreviewBones[j] != null ? h.Rig.Root.InverseTransformPoint(h.PreviewBones[j].position) : h.Rig.RestPositions[j];
            Pose(h);
        }
    }
}
