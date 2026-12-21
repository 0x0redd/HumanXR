using System.Collections.Generic;
using NUnit.Framework;
using Unity.Collections;
using UnityEngine;

namespace HumanXR.Tests
{
    public class PipelineMathTests
    {
        [Test]
        public void Letterbox_MapsModelPixelsBackToViewport()
        {
            var lb = new Letterbox(640, 480, 320); // drawn 320x240, 40 px bars top and bottom
            AssertV(new Vector2(0.5f, 0.5f), lb.ModelToViewport(160, 160));
            AssertV(new Vector2(0f, 1f), lb.ModelToViewport(0, 40));      // image top-left
            AssertV(new Vector2(1f, 0f), lb.ModelToViewport(320, 280));   // image bottom-right
            var so = lb.ShaderScaleOffset;                                // dst uv -> src uv must invert the above
            Assert.AreEqual(0f, 40f / 320f * so.y + so.w, 1e-5f);
            Assert.AreEqual(1f, 280f / 320f * so.y + so.w, 1e-5f);
        }

        [Test]
        public void Decoder_ReadsRawChannelsFirstOutput()
        {
            const int n = 3, f = 56;
            var data = new NativeArray<float>(n * f, Allocator.Temp);
            void Set(int i, int c, float v) => data[c * n + i] = v;
            // candidate 1: confident person centred in the image
            Set(1, 0, 160); Set(1, 1, 160); Set(1, 2, 100); Set(1, 3, 200); Set(1, 4, 0.9f);
            for (int k = 0; k < 17; k++) { Set(1, 5 + k * 3, 160); Set(1, 6 + k * 3, 160); Set(1, 7 + k * 3, 0.8f); }
            Set(0, 4, 0.1f); Set(2, 4, 0.2f); // below threshold

            var dec = new YoloPoseDecoder { ScoreThreshold = 0.4f };
            var output = new List<PersonDetection>();
            dec.Decode(data.AsReadOnly(), f, n, new Letterbox(640, 480, 320), output);
            data.Dispose();

            Assert.AreEqual(1, output.Count);
            Assert.AreEqual(0.9f, output[0].Score, 1e-5f);
            AssertV(new Vector2(0.5f, 0.5f), output[0].Keypoints[(int)Kp.LeftWrist]);
            Assert.AreEqual(0.8f, output[0].Confidence[(int)Kp.LeftWrist], 1e-5f);
            Assert.AreEqual(100f / 320f, output[0].Box.width, 1e-5f);
        }

        [Test]
        public void RaySphere_FindsBothIntersections()
        {
            bool hit = RayMath.RaySphere(Vector3.zero, Vector3.forward, new Vector3(0, 0, 2), 0.5f, out float t0, out float t1);
            Assert.IsTrue(hit);
            Assert.AreEqual(1.5f, t0, 1e-5f);
            Assert.AreEqual(2.5f, t1, 1e-5f);
        }

        [Test]
        public void OneEuro_ConvergesToStaticValue()
        {
            var f = new OneEuroFilter3();
            Vector3 v = default;
            for (int i = 0; i < 200; i++) v = f.Filter(new Vector3(1, 2, 3), i / 30.0);
            Assert.Less((v - new Vector3(1, 2, 3)).magnitude, 1e-3f);
        }

        static void AssertV(Vector2 expected, Vector2 actual, float tol = 1e-4f) =>
            Assert.Less((expected - actual).magnitude, tol, $"expected {expected}, got {actual}");
    }
}
