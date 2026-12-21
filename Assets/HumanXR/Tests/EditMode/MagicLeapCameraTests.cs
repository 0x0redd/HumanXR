using NUnit.Framework;
using UnityEngine;

namespace HumanXR.Tests
{
    /// <summary>
    /// Math used by the Magic Leap 2 camera source: rays from camera intrinsics, and mapping camera poses
    /// from the headset's own tracking space into the app's world space.
    /// </summary>
    public class MagicLeapCameraTests
    {
        // ML2 RGB camera at 1280x960, roughly: principal point off-centre, as real calibrations are.
        static readonly PinholeIntrinsics Intr = new(new Vector2(900f, 905f), new Vector2(650f, 470f), new Vector2Int(1280, 960));

        static Vector2 Project(PinholeIntrinsics k, Vector3 camSpace)
        {
            float u = k.Principal.x + k.Focal.x * camSpace.x / camSpace.z;
            float vFromTop = k.Principal.y - k.Focal.y * camSpace.y / camSpace.z;
            return new Vector2(u / k.Size.x, 1f - vFromTop / k.Size.y);
        }

        [Test]
        public void PrincipalPointRayIsTheOpticalAxis()
        {
            var vp = new Vector2(650f / 1280f, 1f - 470f / 960f);
            var d = Intr.ViewportToDirection(vp);
            Assert.That(Vector3.Angle(d, Vector3.forward), Is.LessThan(0.01f));
        }

        [Test]
        public void RayPassesThroughTheProjectedPoint()
        {
            var cam = new Pose(new Vector3(0.1f, 1.6f, -0.2f), Quaternion.Euler(12f, 30f, 2f));
            var world = new Vector3(0.9f, 0.1f, 2.4f);           // e.g. a person's ankle 2.5 m away, well below the view centre
            var camSpace = Quaternion.Inverse(cam.rotation) * (world - cam.position);
            var vp = Project(Intr, camSpace);
            Assert.That(vp.y, Is.LessThan(0.5f), "point below the optical axis must have viewport y < 0.5 (bottom-left origin)");

            var ray = Intr.ViewportPointToRay(vp, cam);
            float miss = Vector3.Cross(ray.direction, world - ray.origin).magnitude;
            Assert.That(miss, Is.LessThan(0.001f));
        }

        [Test]
        public void ScalingKeepsRaysTheSame()
        {
            var full = new PinholeIntrinsics(new Vector2(1800f, 1810f), new Vector2(1300f, 940f), new Vector2Int(2560, 1920));
            var half = full.ScaledTo(new Vector2Int(1280, 960));
            var vp = new Vector2(0.3f, 0.7f);
            Assert.That(Vector3.Angle(full.ViewportToDirection(vp), half.ViewportToDirection(vp)), Is.LessThan(0.01f));
        }

        [Test]
        public void FovFallbackMatchesTheFieldOfView()
        {
            var k = PinholeIntrinsics.FromHorizontalFov(new Vector2Int(1280, 960), 75f);
            float edge = Vector3.Angle(k.ViewportToDirection(new Vector2(1f, 0.5f)), Vector3.forward);
            Assert.That(edge, Is.EqualTo(37.5f).Within(0.01f));
        }

        // Sensor space = world rotated by 40 deg and shifted (headset started tracking elsewhere, at eye height).
        static readonly Quaternion SensorToWorldRot = Quaternion.Euler(0f, 40f, 0f);
        static readonly Vector3 SensorToWorldPos = new(1.5f, 1.62f, -0.8f);

        static Pose ToSensor(Pose world) =>
            new(Quaternion.Inverse(SensorToWorldRot) * (world.position - SensorToWorldPos), Quaternion.Inverse(SensorToWorldRot) * world.rotation);

        [Test]
        public void AlignerRecoversTheSensorToWorldMapping()
        {
            var aligner = new CameraPoseAligner();
            var rnd = new System.Random(1);
            for (int i = 0; i < 20; i++)
            {
                var head = new Pose(new Vector3((float)rnd.NextDouble(), 1.5f + 0.2f * (float)rnd.NextDouble(), (float)rnd.NextDouble()),
                    Quaternion.Euler(-20f + 40f * (float)rnd.NextDouble(), 360f * (float)rnd.NextDouble(), -5f + 10f * (float)rnd.NextDouble()));
                Assert.IsTrue(aligner.AddSample(head, ToSensor(aligner.FromHead(head))));
            }

            // A camera pose seen later, while the head moves, maps back to where it really is.
            var truth = new Pose(new Vector3(0.4f, 1.7f, 0.2f), Quaternion.Euler(15f, -70f, 3f));
            var mapped = aligner.ToWorld(ToSensor(truth));
            Assert.That((mapped.position - truth.position).magnitude, Is.LessThan(0.001f));
            Assert.That(Quaternion.Angle(mapped.rotation, truth.rotation), Is.LessThan(0.05f));
        }

        [Test]
        public void AlignerSnapsAfterATrackingJump()
        {
            var aligner = new CameraPoseAligner();
            var head = new Pose(new Vector3(0f, 1.6f, 0f), Quaternion.Euler(5f, 10f, 0f));
            for (int i = 0; i < 10; i++) aligner.AddSample(head, ToSensor(aligner.FromHead(head)));

            // The headset relocalises: its sensor space moves by 1 m and turns 90 deg.
            var jump = Quaternion.Euler(0f, 90f, 0f);
            var camWorld = aligner.FromHead(head);
            var sensor = ToSensor(camWorld);
            var jumped = new Pose(jump * sensor.position + new Vector3(1f, 0f, 0f), jump * sensor.rotation);
            aligner.AddSample(head, jumped);

            var mapped = aligner.ToWorld(jumped);
            Assert.That((mapped.position - camWorld.position).magnitude, Is.LessThan(0.001f));
            Assert.That(Quaternion.Angle(mapped.rotation, camWorld.rotation), Is.LessThan(0.05f));
        }

        [Test]
        public void AlignerIgnoresLookingStraightDown()
        {
            var aligner = new CameraPoseAligner();
            var head = new Pose(Vector3.up * 1.6f, Quaternion.Euler(85f, 0f, 0f));
            Assert.IsFalse(aligner.AddSample(head, ToSensor(aligner.FromHead(head))));
            Assert.IsFalse(aligner.HasAlignment);
        }
    }
}
