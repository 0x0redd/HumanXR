using UnityEngine;

namespace HumanXR
{
    /// <summary>World-space 3D body estimate for the target person.</summary>
    public class BodyPose3D
    {
        public readonly Vector3[] Joints = new Vector3[Coco.Count];
        public readonly float[] Confidence = new float[Coco.Count];
        /// <summary>Joint observed with adequate confidence and reconstructed this frame.</summary>
        public readonly bool[] Valid = new bool[Coco.Count];
        /// <summary>Joint not observed but filled in (e.g. hips below the camera view). Show faded, never as fact.</summary>
        public readonly bool[] Inferred = new bool[Coco.Count];

        public Vector3 ShoulderMid, HipMid, Neck, HeadCenter;
        public Vector3 Right, Up, Forward;   // person's own axes
        public Quaternion TorsoRotation = Quaternion.identity;
        public float Depth;                  // horizontal distance from the camera to the body plane, metres
        public bool HasTorso;
        public double Time;

        public bool Usable(Kp k) => Valid[(int)k] || Inferred[(int)k];
        public Vector3 this[Kp k] => Joints[(int)k];
    }

    /// <summary>
    /// Lifts 2D keypoints to 3D with a calibrated-body-proportion model:
    ///  1. Body depth from projected torso length / shoulder width / hip width vs. known metric sizes.
    ///     Rotation away from the camera only shrinks a projection, so the minimum estimate is the least foreshortened.
    ///  2. Shoulders and hips placed on their camera rays at that depth (planar torso approximation).
    ///  3. Elbows, wrists, knees, ankles solved along their rays at the calibrated bone length from the
    ///     parent joint (Taylor 2000), resolving the forward/backward ambiguity by temporal continuity.
    ///  4. One Euro smoothing per joint in world space, weighted by keypoint confidence.
    /// </summary>
    public class BodyReconstructor
    {
        public float KeypointThreshold = 0.35f;
        public float NoseForwardOffset = 0.10f;
        public float MinCutoff = 1.2f, Beta = 0.8f;

        public BodyProfile Profile = new();
        public BodyPose3D Pose { get; } = new();

        [Tooltip("Height of the ankle keypoint above the floor (m), for the floor-contact depth cue.")]
        public float AnkleHeight = 0.08f;
        /// <summary>
        /// Size of the person relative to <see cref="Profile"/>, learned from the floor-contact depth cue while the profile
        /// is not calibrated (1 = average adult). Calibration takes precedence.
        /// </summary>
        public float AutoScale { get; private set; } = 1f;
        /// <summary>True when the last frame's distance came from the feet on the floor rather than body proportions.</summary>
        public bool DepthFromFloor { get; private set; }
        /// <summary>The proportions actually used: the calibrated profile, or the default scaled by <see cref="AutoScale"/>.</summary>
        public BodyProfile EffectiveProfile => Profile.Calibrated ? Profile : (_scaled != null && _scaledFor == AutoScale && _scaledBase == Profile ? _scaled : RebuildScaled());

        BodyProfile _scaled, _scaledBase;
        float _scaledFor = -1f;
        BodyProfile RebuildScaled() { _scaledBase = Profile; _scaledFor = AutoScale; return _scaled = Profile.Scaled(AutoScale); }

        readonly OneEuroFilter3[] _filters = new OneEuroFilter3[Coco.Count];
        readonly OneEuroFilter3 _headFilter = new();
        readonly OneEuroFilter1 _depthFilter = new(0.8f, 0.4f);
        readonly Vector3[] _prevPos = new Vector3[Coco.Count];
        readonly Vector3[] _prevVel = new Vector3[Coco.Count];
        readonly double[] _prevTTime = new double[Coco.Count];
        readonly Vector3[] _raw = new Vector3[Coco.Count];
        readonly Vector3[] _rayDir = new Vector3[Coco.Count];
        readonly bool[] _seen = new bool[Coco.Count];
        Vector3 _camPos;
        double _lastDepthTime = -10;

        static readonly (Kp parent, Kp child)[] LimbChain =
        {
            (Kp.LeftShoulder, Kp.LeftElbow), (Kp.LeftElbow, Kp.LeftWrist),
            (Kp.RightShoulder, Kp.RightElbow), (Kp.RightElbow, Kp.RightWrist),
            (Kp.LeftHip, Kp.LeftKnee), (Kp.LeftKnee, Kp.LeftAnkle),
            (Kp.RightHip, Kp.RightKnee), (Kp.RightKnee, Kp.RightAnkle),
        };

        public BodyReconstructor()
        {
            for (int i = 0; i < Coco.Count; i++) _filters[i] = new OneEuroFilter3();
            ClearLimbHistory();
        }

        void ClearLimbHistory()
        {
            for (int i = 0; i < Coco.Count; i++) _prevTTime[i] = double.NegativeInfinity;
        }

        public void ResetFilters()
        {
            foreach (var f in _filters) f.Reset();
            _headFilter.Reset(); _depthFilter.Reset();
            ClearLimbHistory();
            _lastDepthTime = -10;
        }

        /// <summary>Forget the learned size of the person (new person chosen).</summary>
        public void ResetAutoScale() => AutoScale = 1f;

        float FloorDepth(PersonDetection person, Vector3 planeN)
        {
            const float minConf = 0.5f;
            // Standing only: hips clearly above the ankles in the image.
            bool hips = person.Confidence[(int)Kp.LeftHip] >= minConf || person.Confidence[(int)Kp.RightHip] >= minConf;
            if (!hips) return -1f;
            float hipY = Mathf.Max(person.Confidence[(int)Kp.LeftHip] >= minConf ? person.Keypoints[(int)Kp.LeftHip].y : 0f,
                                   person.Confidence[(int)Kp.RightHip] >= minConf ? person.Keypoints[(int)Kp.RightHip].y : 0f);
            float sum = 0f; int n = 0;
            foreach (var k in new[] { Kp.LeftAnkle, Kp.RightAnkle })
            {
                int i = (int)k;
                var vp = person.Keypoints[i];
                // Ankles at the image edge are usually clipped guesses, not the real ankle.
                if (person.Confidence[i] < minConf || vp.y < 0.03f || vp.x < 0.02f || vp.x > 0.98f || hipY - vp.y < 0.12f) continue;
                Vector3 d = _rayDir[i];
                if (d.y > -0.12f) continue;                      // too shallow: tiny height errors become big depth errors
                float tHit = (AnkleHeight - _camPos.y) / d.y;
                if (tHit <= 0f) continue;
                sum += Vector3.Dot(d * tHit, planeN); n++;
            }
            if (n == 0) return -1f;
            float zf = sum / n;
            return zf > 0.4f && zf < 8f ? zf : -1f;
        }

        /// <returns>False if the torso could not be placed (no depth estimate available).</returns>
        public bool Reconstruct(PersonDetection person, CameraFrame frame, FrameSource source)
        {
            var pose = Pose;
            var P = EffectiveProfile;
            double t = frame.CaptureTime;
            _camPos = frame.CameraPose.position;
            Vector3 camFwd = frame.CameraPose.rotation * Vector3.forward;
            // A standing torso is roughly a vertical plane facing the wearer. Using the horizontal viewing direction
            // (rather than the camera axis) keeps placement correct when the wearer tilts their head.
            Vector3 planeN = Vector3.ProjectOnPlane(camFwd, Vector3.up);
            planeN = planeN.sqrMagnitude > 0.05f ? planeN.normalized : camFwd;

            for (int k = 0; k < Coco.Count; k++)
            {
                _seen[k] = person.Confidence[k] >= KeypointThreshold;
                pose.Confidence[k] = person.Confidence[k];
                pose.Valid[k] = false; pose.Inferred[k] = false;
                if (_seen[k]) _rayDir[k] = source.ViewportPointToRay(person.Keypoints[k], frame.CameraPose).direction.normalized;
            }

            // --- 1. distance of the body plane ---------------------------------------------------
            // A(k) = where keypoint k's ray meets a vertical plane 1 m away. Lengths measured on that plane scale
            // linearly with the plane distance, so distance = metric length / unit-plane length.
            Vector3 A(Kp k) => _rayDir[(int)k] / Mathf.Max(1e-4f, Vector3.Dot(_rayDir[(int)k], planeN));
            bool S(Kp k) => _seen[(int)k];
            float z = float.PositiveInfinity;
            void Consider(float metric, float projected) { if (projected > 1e-4f) z = Mathf.Min(z, metric / projected); }

            if (S(Kp.LeftShoulder) && S(Kp.RightShoulder))
                Consider(P.ShoulderWidth, (A(Kp.LeftShoulder) - A(Kp.RightShoulder)).magnitude);
            if (S(Kp.LeftHip) && S(Kp.RightHip))
                Consider(P.HipWidth, (A(Kp.LeftHip) - A(Kp.RightHip)).magnitude);
            if (S(Kp.LeftShoulder) && S(Kp.RightShoulder) && S(Kp.LeftHip) && S(Kp.RightHip))
                Consider(P.TorsoLength, ((A(Kp.LeftShoulder) + A(Kp.RightShoulder)) - (A(Kp.LeftHip) + A(Kp.RightHip))).magnitude * 0.5f);
            else
            {
                // One side only: the shoulder->hip line is slanted because hips are narrower than shoulders.
                float side = Mathf.Sqrt(P.TorsoLength * P.TorsoLength +
                                        0.25f * (P.ShoulderWidth - P.HipWidth) * (P.ShoulderWidth - P.HipWidth));
                if (S(Kp.LeftShoulder) && S(Kp.LeftHip)) Consider(side, (A(Kp.LeftShoulder) - A(Kp.LeftHip)).magnitude);
                if (S(Kp.RightShoulder) && S(Kp.RightHip)) Consider(side, (A(Kp.RightShoulder) - A(Kp.RightHip)).magnitude);
            }

            // Floor contact: the floor height is known (floor-level tracking origin), so a visible ankle's ray
            // meets the floor at the person's true distance with no assumption about their size.
            float zFloor = FloorDepth(person, planeN);
            DepthFromFloor = false;
            if (zFloor > 0f)
            {
                if (!Profile.Calibrated && !float.IsInfinity(z) && z > 0.3f)
                {
                    float prev = AutoScale;
                    AutoScale = Mathf.Clamp(Mathf.Lerp(AutoScale, AutoScale * zFloor / z, 0.15f), 0.8f, 1.3f);
                    if (Mathf.Abs(AutoScale - prev) > 0.004f)
                    {
                        // Bone lengths are changing: limb branch history from the old lengths can't be trusted.
                        ClearLimbHistory();
                        P = EffectiveProfile;
                    }
                }
                z = zFloor;
                DepthFromFloor = true;
            }

            if (float.IsInfinity(z) || z < 0.3f || z > 8f)
            {
                // No usable measurement: keep last depth briefly, otherwise give up on this frame.
                if (t - _lastDepthTime > 0.5 || !_depthFilter.Initialized) { pose.HasTorso = false; return false; }
                z = _depthFilter.Value;
            }
            else { z = _depthFilter.Filter(z, t); _lastDepthTime = t; }
            pose.Depth = z;

            // --- 2. torso joints on their rays -------------------------------------------------
            for (int k = (int)Kp.Nose; k <= (int)Kp.RightHip; k++)
            {
                if (!_seen[k] || (k > (int)Kp.RightShoulder && k < (int)Kp.LeftHip)) continue; // limbs solved below
                // Face points sit in front of the shoulder plane (nose most, ears least).
                float offset = k == (int)Kp.Nose ? NoseForwardOffset
                             : k <= (int)Kp.RightEye ? NoseForwardOffset * 0.7f : 0f;
                _raw[k] = _camPos + A((Kp)k) * (z - offset);
                pose.Valid[k] = true;
            }

            if (!pose.Valid[(int)Kp.LeftShoulder] || !pose.Valid[(int)Kp.RightShoulder]) { pose.HasTorso = false; return false; }

            // Hips outside the camera view (common at close range): infer straight down, flag as inferred.
            Vector3 shoulderMidRaw = (_raw[(int)Kp.LeftShoulder] + _raw[(int)Kp.RightShoulder]) * 0.5f;
            Vector3 shoulderAxis = _raw[(int)Kp.RightShoulder] - _raw[(int)Kp.LeftShoulder];
            for (int side = 0; side < 2; side++)
            {
                var hip = side == 0 ? Kp.LeftHip : Kp.RightHip;
                if (pose.Valid[(int)hip]) continue;
                float sgn = side == 0 ? -1f : 1f;
                _raw[(int)hip] = shoulderMidRaw + Vector3.down * P.TorsoLength
                                 + shoulderAxis.normalized * (sgn * P.HipWidth * 0.5f);
                pose.Inferred[(int)hip] = true;
            }

            // --- 3. limbs: ray / sphere with calibrated bone lengths --------------------------
            // Each child joint lies on its camera ray at bone-length distance from its parent: usually two
            // candidates (toward / away from the camera). Choose with
            //  (a) a constant-velocity prediction, which carries the limb through the point where both
            //      candidates merge (ray tangent to the sphere) without flipping to the mirror branch, and
            //  (b) an anatomical prior: shoulders/hips extend backward much less than they flex forward.
            Vector3 bodyFwd = Vector3.Cross((_raw[(int)Kp.RightShoulder] - _raw[(int)Kp.LeftShoulder]) +
                                            (_raw[(int)Kp.RightHip] - _raw[(int)Kp.LeftHip]), Vector3.up);
            bodyFwd = bodyFwd.sqrMagnitude > 1e-6f ? bodyFwd.normalized : -planeN;
            foreach (var (parent, child) in LimbChain)
            {
                int c = (int)child, p = (int)parent;
                if (!_seen[c] || !pose.Valid[p]) continue;
                float len = P.LengthOf(parent, child);
                RayMath.RaySphere(_camPos, _rayDir[c], _raw[p], len, out float t0, out float t1);
                Vector3 c0 = _camPos + _rayDir[c] * t0, c1 = _camPos + _rayDir[c] * t1;

                float dtPrev = (float)(t - _prevTTime[c]);
                bool hasHistory = dtPrev < 0.5f;
                Vector3 reference = hasHistory
                    ? _prevPos[c] + _prevVel[c] * dtPrev
                    : _raw[p] + Vector3.down * len;            // first sight: neutral A-pose, limb hanging in the body plane
                bool proximal = child is Kp.LeftElbow or Kp.RightElbow or Kp.LeftKnee or Kp.RightKnee;
                float w = proximal ? 1f : 0.3f;
                float Cost(Vector3 cand) => Vector3.Distance(cand, reference)
                    + w * Mathf.Max(0f, Vector3.Dot(cand - _raw[p], -bodyFwd));
                float pick = Cost(c0) <= Cost(c1) ? t0 : t1;
                if (pick <= 0.1f) continue;

                Vector3 pos = _camPos + _rayDir[c] * pick;
                if (hasHistory && dtPrev > 1e-3f)
                    _prevVel[c] = Vector3.Lerp(_prevVel[c], (pos - _prevPos[c]) / dtPrev, 0.5f);
                else _prevVel[c] = Vector3.zero;
                _prevPos[c] = pos; _prevTTime[c] = t;
                _raw[c] = pos;
                pose.Valid[c] = true;
            }

            // --- 4. smoothing ---------------------------------------------------------------
            for (int k = 0; k < Coco.Count; k++)
            {
                if (pose.Valid[k] || pose.Inferred[k])
                    pose.Joints[k] = _filters[k].Filter(_raw[k], t, pose.Inferred[k] ? 0.5f : Mathf.Lerp(0.4f, 1f, pose.Confidence[k]));
            }

            // --- derived torso frame ----------------------------------------------------------
            pose.ShoulderMid = (pose[Kp.LeftShoulder] + pose[Kp.RightShoulder]) * 0.5f;
            pose.HipMid = (pose[Kp.LeftHip] + pose[Kp.RightHip]) * 0.5f;
            Vector3 right = (pose[Kp.RightShoulder] - pose[Kp.LeftShoulder]) + (pose[Kp.RightHip] - pose[Kp.LeftHip]);
            Vector3 up = pose.ShoulderMid - pose.HipMid;
            Vector3 fwd = Vector3.Cross(right, up);
            if (fwd.sqrMagnitude < 1e-6f) fwd = -camFwd;
            pose.TorsoRotation = Quaternion.LookRotation(fwd.normalized, up.normalized);
            pose.Right = pose.TorsoRotation * Vector3.right;
            pose.Up = pose.TorsoRotation * Vector3.up;
            pose.Forward = pose.TorsoRotation * Vector3.forward;
            pose.Neck = pose.ShoulderMid + pose.Up * (0.07f * P.HeightScale);

            Vector3 head;
            if (pose.Valid[(int)Kp.LeftEar] && pose.Valid[(int)Kp.RightEar])
                head = (pose[Kp.LeftEar] + pose[Kp.RightEar]) * 0.5f;
            else if (pose.Valid[(int)Kp.Nose])
                head = pose[Kp.Nose] - pose.Forward * 0.09f + pose.Up * 0.02f;
            else
                head = pose.Neck + pose.Up * 0.17f;
            pose.HeadCenter = _headFilter.Filter(head, t);

            pose.HasTorso = true;
            pose.Time = t;
            return true;
        }
    }
}
