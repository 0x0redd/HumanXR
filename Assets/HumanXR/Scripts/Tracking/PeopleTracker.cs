using System.Collections.Generic;
using UnityEngine;

namespace HumanXR
{
    /// <summary>One person currently in view, with a stable ID and a smoothed 3D point above their head.</summary>
    public class TrackedPerson
    {
        public int Id;
        public readonly PersonDetection Detection = new();
        public double LastSeen;
        public int Hits;
        /// <summary>World position just above the person's head (where their selection button floats).</summary>
        public Vector3 Anchor;
        public bool HasAnchor;
        public float Distance;
        internal readonly OneEuroFilter3 AnchorFilter = new(0.6f, 0.3f);
    }

    /// <summary>
    /// Follows every detected person (not just the target) frame to frame by box overlap, and places a
    /// world anchor over each head. Depth comes from the person's shoulder width (or height when the whole
    /// body is visible) using average adult sizes: good to ~10-15%, which is plenty for a button.
    /// </summary>
    public class PeopleTracker
    {
        public float MaxAgeSeconds = 0.6f;
        public float MinIoU = 0.2f;
        public float KeypointThreshold = 0.35f;
        public float AssumedShoulderWidth = 0.37f;
        public float AssumedHeight = 1.70f;
        public float AnchorAboveHead = 0.22f;

        public readonly List<TrackedPerson> People = new();
        int _nextId = 1;
        readonly List<(float iou, int track, int det)> _pairs = new();
        readonly bool[] _detUsed = new bool[64];
        readonly List<TrackedPerson> _matched = new();

        public void Reset() { People.Clear(); }

        public void Update(PoseFrame frame, FrameSource source)
        {
            double now = frame.Frame.CaptureTime;
            int nd = Mathf.Min(frame.People.Count, _detUsed.Length);
            System.Array.Clear(_detUsed, 0, _detUsed.Length);
            _pairs.Clear(); _matched.Clear();
            for (int t = 0; t < People.Count; t++)
                for (int d = 0; d < nd; d++)
                {
                    float iou = YoloPoseDecoder.IoU(People[t].Detection.Box, frame.People[d].Box);
                    if (iou >= MinIoU) _pairs.Add((iou, t, d));
                }
            _pairs.Sort((a, b) => b.iou.CompareTo(a.iou));
            foreach (var (_, t, d) in _pairs)
            {
                var tp = People[t];
                if (_detUsed[d] || _matched.Contains(tp)) continue;
                _detUsed[d] = true; _matched.Add(tp);
                Observe(tp, frame.People[d], frame, source, now);
            }
            for (int d = 0; d < nd; d++)
            {
                if (_detUsed[d]) continue;
                var tp = new TrackedPerson { Id = _nextId++ };
                People.Add(tp);
                Observe(tp, frame.People[d], frame, source, now);
            }
            People.RemoveAll(p => now - p.LastSeen > MaxAgeSeconds);
        }

        void Observe(TrackedPerson tp, PersonDetection det, PoseFrame frame, FrameSource source, double now)
        {
            tp.Detection.CopyFrom(det);
            tp.LastSeen = now;
            tp.Hits++;
            if (source == null) return;
            var cam = frame.Frame.CameraPose;
            Vector3 camFwd = cam.rotation * Vector3.forward;
            Vector3 planeN = Vector3.ProjectOnPlane(camFwd, Vector3.up);
            planeN = planeN.sqrMagnitude > 0.05f ? planeN.normalized : camFwd;
            Vector3 A(Vector2 vp)
            {
                Vector3 d = source.ViewportPointToRay(vp, cam).direction.normalized;
                return d / Mathf.Max(0.05f, Vector3.Dot(d, planeN));
            }
            bool S(Kp k) => det.Confidence[(int)k] >= KeypointThreshold;

            float depth = float.PositiveInfinity;
            if (S(Kp.LeftShoulder) && S(Kp.RightShoulder))
            {
                float w = (A(det.Keypoints[(int)Kp.LeftShoulder]) - A(det.Keypoints[(int)Kp.RightShoulder])).magnitude;
                if (w > 1e-3f) depth = Mathf.Min(depth, AssumedShoulderWidth / w);
            }
            var box = det.Box;
            bool fullBody = box.yMin > 0.02f && box.yMax < 0.98f && (S(Kp.LeftAnkle) || S(Kp.RightAnkle));
            if (fullBody)
            {
                float h = (A(new Vector2(box.center.x, box.yMax)) - A(new Vector2(box.center.x, box.yMin))).magnitude;
                if (h > 1e-3f) depth = Mathf.Min(depth, AssumedHeight / h);
            }
            if (float.IsInfinity(depth)) depth = tp.HasAnchor ? tp.Distance : 2f;
            depth = Mathf.Clamp(depth, 0.5f, 7f);
            tp.Distance = depth;

            // Head top: box top when it is inside the image, otherwise above the face keypoints.
            Vector3 head;
            if (box.yMax < 0.97f) head = cam.position + A(new Vector2(box.center.x, box.yMax)) * depth + Vector3.up * AnchorAboveHead;
            else
            {
                Vector2 face = S(Kp.Nose) ? det.Keypoints[(int)Kp.Nose] : new Vector2(box.center.x, 0.95f);
                head = cam.position + A(face) * depth + Vector3.up * (AnchorAboveHead + 0.18f);
            }
            tp.Anchor = tp.AnchorFilter.Filter(head, now);
            tp.HasAnchor = true;
        }

        public TrackedPerson Find(int id)
        {
            foreach (var p in People) if (p.Id == id) return p;
            return null;
        }

        /// <summary>The tracked person that best overlaps <paramref name="box"/>, if any.</summary>
        public TrackedPerson Overlapping(Rect box, float minIoU = 0.3f)
        {
            TrackedPerson best = null;
            foreach (var p in People)
            {
                float iou = YoloPoseDecoder.IoU(p.Detection.Box, box);
                if (iou > minIoU) { minIoU = iou; best = p; }
            }
            return best;
        }
    }
}
