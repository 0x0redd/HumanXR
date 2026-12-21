using System.Collections.Generic;
using UnityEngine;

namespace HumanXR
{
    public enum CalibrationMode
    {
        /// <summary>Participant stands on a floor marker at a known horizontal distance. Most accurate.</summary>
        KnownDistance,
        /// <summary>No marker: assume an average shoulder width and derive the rest. Scale error = shoulder-width error.</summary>
        AssumedShoulderWidth,
    }

    /// <summary>
    /// Neutral-pose calibration (A-pose / relaxed T-pose, facing the wearer). Each sample places all keypoints
    /// on a fronto-parallel plane at the participant's distance and measures segment lengths; the median over
    /// the capture window becomes the participant's <see cref="BodyProfile"/>.
    /// </summary>
    public class BodyCalibration
    {
        public CalibrationMode Mode = CalibrationMode.KnownDistance;
        public float KnownDistance = 2.0f;
        public float Duration = 2.5f;
        public float KeypointThreshold = 0.5f;

        public bool IsRunning { get; private set; }
        public float Progress => IsRunning ? Mathf.Clamp01(_elapsed / Duration) : 0f;
        public string Message { get; private set; } = "";

        float _elapsed;
        double _lastTime;
        readonly List<float> _shoulder = new(), _hip = new(), _torso = new(), _upper = new(), _fore = new(), _thigh = new(), _shin = new();
        readonly Vector3[] _p = new Vector3[Coco.Count];
        readonly bool[] _ok = new bool[Coco.Count];

        public void Begin()
        {
            IsRunning = true; _elapsed = 0; _lastTime = -1;
            foreach (var l in new[] { _shoulder, _hip, _torso, _upper, _fore, _thigh, _shin }) l.Clear();
            Message = "Hold still: stand upright, arms slightly away from the body, facing the headset";
        }

        public void Cancel() { IsRunning = false; Message = "Calibration cancelled"; }

        /// <returns>A finished profile when calibration completes successfully, otherwise null.</returns>
        public BodyProfile AddSample(PersonDetection person, CameraFrame frame, FrameSource source, BodyProfile current)
        {
            if (!IsRunning) return null;
            if (_lastTime >= 0) _elapsed += (float)(frame.CaptureTime - _lastTime);
            _lastTime = frame.CaptureTime;

            var cam = frame.CameraPose;
            Vector3 fwd = cam.rotation * Vector3.forward;
            for (int k = 0; k < Coco.Count; k++) _ok[k] = person.Confidence[k] >= KeypointThreshold;
            bool Ok(Kp k) => _ok[(int)k];

            if (!(Ok(Kp.LeftShoulder) && Ok(Kp.RightShoulder) && Ok(Kp.LeftHip) && Ok(Kp.RightHip)))
            {
                Message = "Need shoulders and hips in view - step back a little";
                return Finish(current);
            }

            Vector3 planePoint, planeNormal;
            if (Mode == CalibrationMode.KnownDistance)
            {
                // Vertical plane at the marker distance, robust to the wearer tilting their head.
                Vector3 flat = Vector3.ProjectOnPlane(fwd, Vector3.up).normalized;
                planePoint = cam.position + flat * KnownDistance;
                planeNormal = flat;
            }
            else
            {
                // Same vertical-plane model as BodyReconstructor: distance = shoulder width / width on a 1 m plane.
                Vector3 flat = Vector3.ProjectOnPlane(fwd, Vector3.up).normalized;
                Vector3 l = Ray(person, Kp.LeftShoulder, frame, source).direction, r = Ray(person, Kp.RightShoulder, frame, source).direction;
                float proj = (l / Vector3.Dot(l, flat) - r / Vector3.Dot(r, flat)).magnitude;
                float d = current.ShoulderWidth / Mathf.Max(proj, 1e-4f);
                planePoint = cam.position + flat * d;
                planeNormal = flat;
            }

            for (int k = 0; k < Coco.Count; k++)
            {
                if (!_ok[k]) continue;
                if (!RayMath.RayPlane(Ray(person, (Kp)k, frame, source), planePoint, planeNormal, out float t)) { _ok[k] = false; continue; }
                _p[k] = cam.position + Ray(person, (Kp)k, frame, source).direction * t;
            }

            float D(Kp a, Kp b) => Vector3.Distance(_p[(int)a], _p[(int)b]);
            void Add(List<float> list, Kp a, Kp b) { if (Ok(a) && Ok(b)) list.Add(D(a, b)); }

            _shoulder.Add(D(Kp.LeftShoulder, Kp.RightShoulder));
            _hip.Add(D(Kp.LeftHip, Kp.RightHip));
            _torso.Add(Vector3.Distance((_p[(int)Kp.LeftShoulder] + _p[(int)Kp.RightShoulder]) * 0.5f,
                                        (_p[(int)Kp.LeftHip] + _p[(int)Kp.RightHip]) * 0.5f));
            Add(_upper, Kp.LeftShoulder, Kp.LeftElbow); Add(_upper, Kp.RightShoulder, Kp.RightElbow);
            Add(_fore, Kp.LeftElbow, Kp.LeftWrist); Add(_fore, Kp.RightElbow, Kp.RightWrist);
            Add(_thigh, Kp.LeftHip, Kp.LeftKnee); Add(_thigh, Kp.RightHip, Kp.RightKnee);
            Add(_shin, Kp.LeftKnee, Kp.LeftAnkle); Add(_shin, Kp.RightKnee, Kp.RightAnkle);

            Message = $"Calibrating... {Mathf.RoundToInt(Progress * 100)}%";
            return Finish(current);
        }

        BodyProfile Finish(BodyProfile current)
        {
            if (_elapsed < Duration) return null;
            IsRunning = false;
            if (_shoulder.Count < 5) { Message = "Calibration failed: body not visible long enough. Try again."; return null; }

            var p = current.Clone();
            if (Mode == CalibrationMode.KnownDistance) p.ShoulderWidth = Median(_shoulder);
            p.HipWidth = Median(_hip);
            p.TorsoLength = Median(_torso);
            // Limbs that were never visible keep their values, rescaled to the participant's torso.
            float s = p.TorsoLength / current.TorsoLength;
            p.UpperArm = _upper.Count >= 5 ? Median(_upper) : current.UpperArm * s;
            p.Forearm = _fore.Count >= 5 ? Median(_fore) : current.Forearm * s;
            p.Thigh = _thigh.Count >= 5 ? Median(_thigh) : current.Thigh * s;
            p.Shin = _shin.Count >= 5 ? Median(_shin) : current.Shin * s;

            if (p.ShoulderWidth < 0.2f || p.ShoulderWidth > 0.6f || p.TorsoLength < 0.3f || p.TorsoLength > 0.8f)
            {
                Message = $"Calibration rejected (implausible sizes: {p}). Check the distance setting and try again.";
                return null;
            }
            p.Calibrated = true;
            Message = "Calibrated: " + p;
            return p;
        }

        static Ray Ray(PersonDetection person, Kp k, CameraFrame f, FrameSource s) => s.ViewportPointToRay(person.Keypoints[(int)k], f.CameraPose);

        static float Median(List<float> v)
        {
            v.Sort();
            int n = v.Count;
            return n % 2 == 1 ? v[n / 2] : 0.5f * (v[n / 2 - 1] + v[n / 2]);
        }
    }
}
