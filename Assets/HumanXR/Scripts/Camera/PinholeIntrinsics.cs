using UnityEngine;

namespace HumanXR
{
    /// <summary>
    /// Pinhole camera intrinsics in pixels, with the principal point measured from the image's top-left
    /// corner (the usual camera-calibration convention, as reported by the Magic Leap 2 camera).
    /// Converts HumanXR viewport points ((0,0) = bottom-left) into camera-space directions
    /// (Unity convention: +x right, +y up, +z forward).
    /// </summary>
    public readonly struct PinholeIntrinsics
    {
        public readonly Vector2 Focal;
        public readonly Vector2 Principal;
        public readonly Vector2Int Size;

        public PinholeIntrinsics(Vector2 focal, Vector2 principal, Vector2Int size)
        {
            Focal = focal; Principal = principal; Size = size;
        }

        /// <summary>Intrinsics for a centred pinhole with the given horizontal field of view.</summary>
        public static PinholeIntrinsics FromHorizontalFov(Vector2Int size, float horizontalFovDeg)
        {
            float f = size.x * 0.5f / Mathf.Tan(horizontalFovDeg * 0.5f * Mathf.Deg2Rad);
            return new PinholeIntrinsics(new Vector2(f, f), new Vector2(size.x * 0.5f, size.y * 0.5f), size);
        }

        /// <summary>The same camera at another resolution (calibration is often given at full sensor size).</summary>
        public PinholeIntrinsics ScaledTo(Vector2Int size)
        {
            if (Size == size || Size.x <= 0 || Size.y <= 0) return this;
            var s = new Vector2((float)size.x / Size.x, (float)size.y / Size.y);
            return new PinholeIntrinsics(Vector2.Scale(Focal, s), Vector2.Scale(Principal, s), size);
        }

        public Vector3 ViewportToDirection(Vector2 viewport)
        {
            float u = viewport.x * Size.x;
            float vFromTop = (1f - viewport.y) * Size.y;
            return new Vector3((u - Principal.x) / Focal.x, -(vFromTop - Principal.y) / Focal.y, 1f).normalized;
        }

        public Ray ViewportPointToRay(Vector2 viewport, Pose cameraPose) =>
            new(cameraPose.position, cameraPose.rotation * ViewportToDirection(viewport));
    }
}
