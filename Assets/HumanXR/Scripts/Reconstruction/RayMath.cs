using UnityEngine;

namespace HumanXR
{
    public static class RayMath
    {
        /// <summary>
        /// Points on ray o + t*d (d normalised) at distance <paramref name="length"/> from <paramref name="center"/>.
        /// Returns false (and the closest point in t0 = t1) when the ray misses the sphere, which happens when the
        /// observed 2D limb is longer than the calibrated bone (noise or a calibration error).
        /// </summary>
        public static bool RaySphere(Vector3 o, Vector3 d, Vector3 center, float length, out float t0, out float t1)
        {
            Vector3 oc = o - center;
            float b = Vector3.Dot(d, oc);
            float c = oc.sqrMagnitude - length * length;
            float disc = b * b - c;
            if (disc < 0f) { t0 = t1 = -b; return false; }
            float s = Mathf.Sqrt(disc);
            t0 = -b - s; t1 = -b + s;
            return true;
        }

        public static bool RayPlane(Ray r, Vector3 planePoint, Vector3 normal, out float t)
        {
            float denom = Vector3.Dot(r.direction, normal);
            t = 0f;
            if (Mathf.Abs(denom) < 1e-5f) return false;
            t = Vector3.Dot(planePoint - r.origin, normal) / denom;
            return t > 0f;
        }

        /// <summary>Interior angle at b (degrees) of the polyline a-b-c.</summary>
        public static float JointAngle(Vector3 a, Vector3 b, Vector3 c) => Vector3.Angle(a - b, c - b);
    }
}
