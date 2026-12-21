using UnityEngine;

namespace HumanXR
{
    /// <summary>
    /// Aspect-preserving fit of a WxH image into an SxS model input with padding.
    /// Model pixel coords are top-left origin (row 0 = top), viewport is bottom-left origin.
    /// </summary>
    public readonly struct Letterbox
    {
        public readonly int Size;
        public readonly float DrawW, DrawH, PadX, PadY;

        public Letterbox(int srcW, int srcH, int size)
        {
            Size = size;
            float s = (float)size / Mathf.Max(srcW, srcH);
            DrawW = srcW * s; DrawH = srcH * s;
            PadX = (size - DrawW) * 0.5f; PadY = (size - DrawH) * 0.5f;
        }

        /// <summary>Shader params: srcUV = dstUV * xy + zw.</summary>
        public Vector4 ShaderScaleOffset => new(Size / DrawW, Size / DrawH, -PadX / DrawW, -PadY / DrawH);

        /// <summary>Model pixel (x right, y down) -> source viewport (bottom-left origin).</summary>
        public Vector2 ModelToViewport(float x, float y)
        {
            float vBottomUp = Size - y; // padding is symmetric, so flipping before un-padding is fine
            return new Vector2((x - PadX) / DrawW, (vBottomUp - PadY) / DrawH);
        }

        /// <summary>Model box (center x/y, w/h in model pixels) -> viewport rect.</summary>
        public Rect ModelBoxToViewport(float cx, float cy, float w, float h)
        {
            var min = ModelToViewport(cx - w * 0.5f, cy + h * 0.5f);
            return new Rect(min.x, min.y, w / DrawW, h / DrawH);
        }
    }
}
