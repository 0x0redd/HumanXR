using UnityEngine;

namespace HumanXR
{
    /// <summary>
    /// One Euro filter (Casiez et al., CHI 2012): adaptive low-pass that removes jitter when still
    /// and reduces lag when moving fast. Timestamp-aware so irregular inference rates are handled.
    /// </summary>
    public class OneEuroFilter3
    {
        public float MinCutoff, Beta, DCutoff;
        Vector3 _x, _dx;
        double _t;
        bool _init;

        public OneEuroFilter3(float minCutoff = 1.5f, float beta = 0.6f, float dCutoff = 1f)
        { MinCutoff = minCutoff; Beta = beta; DCutoff = dCutoff; }

        public bool Initialized => _init;
        public Vector3 Value => _x;

        public void Reset() => _init = false;

        static float Alpha(float cutoff, float dt)
        {
            float tau = 1f / (2f * Mathf.PI * cutoff);
            return 1f / (1f + tau / dt);
        }

        /// <param name="weight">0..1 confidence; low-confidence samples move the estimate less.</param>
        public Vector3 Filter(Vector3 x, double t, float weight = 1f)
        {
            if (!_init) { _x = x; _dx = Vector3.zero; _t = t; _init = true; return _x; }
            float dt = Mathf.Max((float)(t - _t), 1e-3f);
            _t = t;
            var dx = (x - _x) / dt;
            _dx = Vector3.Lerp(_dx, dx, Alpha(DCutoff, dt));
            float cutoff = MinCutoff + Beta * _dx.magnitude;
            _x = Vector3.Lerp(_x, x, Alpha(cutoff, dt) * Mathf.Clamp01(weight));
            return _x;
        }
    }

    public class OneEuroFilter1
    {
        readonly OneEuroFilter3 _f;
        public OneEuroFilter1(float minCutoff, float beta) { _f = new OneEuroFilter3(minCutoff, beta); }
        public float Filter(float x, double t) => _f.Filter(new Vector3(x, 0, 0), t).x;
        public bool Initialized => _f.Initialized;
        public float Value => _f.Value.x;
        public void Reset() => _f.Reset();
    }
}
