using UnityEngine;

namespace HumanXR
{
    /// <summary>Running metrics for the HUD and the evaluation report (guide section 11).</summary>
    public class PerformanceStats
    {
        public float Fps { get; private set; }
        public float InferenceMs { get; private set; }
        /// <summary>Camera capture -> pose drawn on screen, in ms.</summary>
        public float LatencyMs { get; private set; }
        public float InferenceHz { get; private set; }
        /// <summary>Fraction of processed frames in which the target was detected (since last reset).</summary>
        public float DetectionRate => _processed == 0 ? 0 : (float)_detected / _processed;

        int _processed, _detected;
        double _lastInference = -1;

        public void TickFrame(float dt)
        {
            if (dt > 0) Fps = Fps <= 0 ? 1f / dt : Mathf.Lerp(Fps, 1f / dt, 0.05f);
        }

        public void OnInference(float ms, bool targetFound, double now)
        {
            InferenceMs = InferenceMs <= 0 ? ms : Mathf.Lerp(InferenceMs, ms, 0.1f);
            if (_lastInference > 0)
            {
                float hz = 1f / Mathf.Max(1e-3f, (float)(now - _lastInference));
                InferenceHz = InferenceHz <= 0 ? hz : Mathf.Lerp(InferenceHz, hz, 0.1f);
            }
            _lastInference = now;
            _processed++;
            if (targetFound) _detected++;
        }

        public void OnRender(double captureTime, double now)
        {
            float ms = (float)((now - captureTime) * 1000.0);
            LatencyMs = LatencyMs <= 0 ? ms : Mathf.Lerp(LatencyMs, ms, 0.1f);
        }

        public void ResetCounters() { _processed = 0; _detected = 0; }
    }
}
