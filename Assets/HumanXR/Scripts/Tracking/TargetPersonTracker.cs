using UnityEngine;

namespace HumanXR
{
    public enum TrackingState { Searching, Tracking, Holding, Lost }

    /// <summary>
    /// Chooses one target person and keeps it locked across frames (IoU continuity) instead of
    /// silently jumping between people. Handles brief dropouts: hold, then declare lost.
    /// </summary>
    public class TargetPersonTracker
    {
        /// <summary>After this long without the target the overlay is considered lost (it freezes, then fades, before that).</summary>
        public float LoseSeconds = 1.5f;
        public float MinIoUToKeep = 0.15f;
        /// <summary>Pick the largest, most central person automatically. Off when the user selects people explicitly.</summary>
        public bool AutoAcquire = true;
        /// <summary>A lost target that reappears where it was within this time is picked up again.</summary>
        public float ReacquireSeconds = 4f;

        public TrackingState State { get; private set; } = TrackingState.Searching;
        public PersonDetection Target { get; } = new();
        public int TargetId { get; private set; }
        public int PeopleInView { get; private set; }
        public bool PartlyOutOfView { get; private set; }

        double _lastSeen = -1;
        bool _switchRequested;

        /// <summary>Ask to lock onto a different person on the next frame (explicit target selection).</summary>
        public void RequestSwitch() => _switchRequested = true;

        public void Reset() { State = TrackingState.Searching; _lastSeen = -1; _switchRequested = false; }

        /// <summary>Lock onto a specific detection now (e.g. the person whose button was pressed).</summary>
        public void ForceTarget(PersonDetection person, double now)
        {
            Target.CopyFrom(person);
            TargetId++;
            _lastSeen = now;
            _switchRequested = false;
            State = TrackingState.Tracking;
        }

        /// <summary>Stop following anyone.</summary>
        public void Release() => Reset();

        public bool HasTarget => State is TrackingState.Tracking or TrackingState.Holding;

        /// <returns>True if <see cref="Target"/> was updated from this frame.</returns>
        public bool Update(PoseFrame frame, double now)
        {
            PeopleInView = frame.People.Count;
            PersonDetection best = null;

            bool haveTarget = State is TrackingState.Tracking or TrackingState.Holding ||
                              (State == TrackingState.Lost && now - _lastSeen < ReacquireSeconds);
            if (haveTarget && !_switchRequested)
            {
                float bestIoU = MinIoUToKeep;
                foreach (var p in frame.People)
                {
                    float iou = YoloPoseDecoder.IoU(p.Box, Target.Box);
                    if (iou > bestIoU) { bestIoU = iou; best = p; }
                }
            }
            else if (AutoAcquire || _switchRequested)
            {
                // Initial acquisition: largest, most central person. On switch: largest *other* person.
                float bestScore = float.MinValue;
                foreach (var p in frame.People)
                {
                    if (_switchRequested && haveTarget && YoloPoseDecoder.IoU(p.Box, Target.Box) > 0.3f) continue;
                    float centrality = 1f - Mathf.Abs(p.Box.center.x - 0.5f);
                    float s = p.Area * centrality * p.Score;
                    if (s > bestScore) { bestScore = s; best = p; }
                }
                if (best != null) TargetId++;
                _switchRequested = false;
            }

            if (best != null)
            {
                Target.CopyFrom(best);
                _lastSeen = now;
                State = TrackingState.Tracking;
                var b = best.Box;
                PartlyOutOfView = b.xMin < 0.02f || b.xMax > 0.98f || b.yMin < 0.02f || b.yMax > 0.98f;
                return true;
            }

            if (_lastSeen < 0) State = TrackingState.Searching;
            else State = now - _lastSeen < LoseSeconds ? TrackingState.Holding : TrackingState.Lost;
            return false;
        }

        /// <summary>Seconds since the target was last observed.</summary>
        public float TimeSinceSeen(double now) => _lastSeen < 0 ? float.PositiveInfinity : (float)(now - _lastSeen);
    }
}
