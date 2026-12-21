using NUnit.Framework;
using UnityEngine;

namespace HumanXR.Tests
{
    /// <summary>
    /// Synthetic end-to-end check of the 2D->3D lifting: a known 3D body is projected through an ideal pinhole
    /// camera, the projections are fed to the reconstructor, and the recovered joints are compared with ground truth.
    /// </summary>
    public class ReconstructionTests
    {
        class PinholeSource : FrameSource
        {
            public float TanHalfFov = Mathf.Tan(35f * Mathf.Deg2Rad), Aspect = 0.75f;
            public override bool IsReady => true;
            public override bool HasNewFrame => true;
            public override Vector2Int Resolution => new(1280, 960);
            public override CameraFrame GetFrame() => default;
            public override Ray ViewportPointToRay(Vector2 v, Pose cam)
            {
                var d = new Vector3((v.x * 2 - 1) * TanHalfFov, (v.y * 2 - 1) * TanHalfFov * Aspect, 1);
                return new Ray(cam.position, cam.rotation * d);
            }
            public Vector2 Project(Vector3 world, Pose cam)
            {
                var p = Quaternion.Inverse(cam.rotation) * (world - cam.position);
                return new Vector2((p.x / p.z / TanHalfFov + 1) * 0.5f, (p.y / p.z / (TanHalfFov * Aspect) + 1) * 0.5f);
            }
        }

        GameObject _go;
        PinholeSource _src;
        readonly Pose _cam = new(new Vector3(0, 1.6f, 0), Quaternion.Euler(10, 0, 0)); // wearer looking slightly down

        [SetUp] public void SetUp() { _go = new GameObject("src"); _src = _go.AddComponent<PinholeSource>(); }
        [TearDown] public void TearDown() => Object.DestroyImmediate(_go);

        /// <summary>Person 2 m away facing the camera; left arm moves from hanging to reaching toward the camera.</summary>
        /// <param name="scale">Person size relative to the default profile.</param>
        static Vector3[] Body(float armForward01, float scale = 1f, float dist = 2f)
        {
            var p = new BodyProfile().Scaled(scale);
            var j = new Vector3[Coco.Count];
            // Person faces -Z, so their left side is world +X. Feet on the floor: ankle keypoints 8 cm up.
            float hipY = 0.08f + p.Thigh + p.Shin, shoulderY = hipY + p.TorsoLength;
            j[(int)Kp.LeftShoulder] = new Vector3(p.ShoulderWidth / 2, shoulderY, dist);
            j[(int)Kp.RightShoulder] = new Vector3(-p.ShoulderWidth / 2, shoulderY, dist);
            j[(int)Kp.LeftHip] = new Vector3(p.HipWidth / 2, hipY, dist);
            j[(int)Kp.RightHip] = new Vector3(-p.HipWidth / 2, hipY, dist);
            j[(int)Kp.Nose] = new Vector3(0, shoulderY + 0.17f * scale, dist - 0.1f);
            float a = armForward01 * 80f * Mathf.Deg2Rad;   // shoulder flexion up to 80 degrees
            Vector3 upperDir = new(0, -Mathf.Cos(a), -Mathf.Sin(a));
            j[(int)Kp.LeftElbow] = j[(int)Kp.LeftShoulder] + upperDir * p.UpperArm;
            j[(int)Kp.LeftWrist] = j[(int)Kp.LeftElbow] + upperDir * p.Forearm;
            j[(int)Kp.RightElbow] = j[(int)Kp.RightShoulder] + Vector3.down * p.UpperArm;
            j[(int)Kp.RightWrist] = j[(int)Kp.RightElbow] + Vector3.down * p.Forearm;
            j[(int)Kp.LeftKnee] = j[(int)Kp.LeftHip] + Vector3.down * p.Thigh;
            j[(int)Kp.RightKnee] = j[(int)Kp.RightHip] + Vector3.down * p.Thigh;
            j[(int)Kp.LeftAnkle] = j[(int)Kp.LeftKnee] + Vector3.down * p.Shin;
            j[(int)Kp.RightAnkle] = j[(int)Kp.RightKnee] + Vector3.down * p.Shin;
            return j;
        }

        PersonDetection Observe(Vector3[] joints)
        {
            var det = new PersonDetection { Score = 1f };
            for (int k = 0; k < Coco.Count; k++)
            {
                bool present = k == (int)Kp.Nose || k >= (int)Kp.LeftShoulder;
                det.Keypoints[k] = present ? _src.Project(joints[k], _cam) : Vector2.zero;
                det.Confidence[k] = present ? 0.9f : 0f;
            }
            return det;
        }

        [Test]
        public void RecoversBodyAndForwardReach()
        {
            var recon = new BodyReconstructor();
            double t = 0;
            void Step(Vector3[] body) { recon.Reconstruct(Observe(body), new CameraFrame { CameraPose = _cam, CaptureTime = t }, _src); t += 1 / 30.0; }

            for (int i = 0; i < 30; i++) Step(Body(0));        // settle in neutral pose
            for (int i = 0; i <= 30; i++) Step(Body(i / 30f));  // reach forward gradually
            for (int i = 0; i < 60; i++) Step(Body(1));         // hold, let the filters converge

            var truth = Body(1);
            var pose = recon.Pose;
            Assert.IsTrue(pose.HasTorso);
            Assert.AreEqual(2f, pose.Depth, 0.05f, "body depth along camera forward");
            foreach (var k in new[] { Kp.LeftShoulder, Kp.RightShoulder, Kp.LeftHip, Kp.LeftElbow, Kp.LeftWrist, Kp.RightElbow, Kp.RightWrist, Kp.LeftKnee, Kp.RightAnkle })
            {
                Assert.IsTrue(pose.Valid[(int)k], k + " valid");
                float err = Vector3.Distance(truth[(int)k], pose[k]);
                Assert.Less(err, 0.06f, $"{k} error {err:F3} m (expected {truth[(int)k]}, got {pose[k]})");
            }
            // The person faces the camera (-Z).
            Assert.Greater(Vector3.Dot(pose.Forward, Vector3.back), 0.9f);
        }

        [Test]
        public void LargerPersonIsPlacedByFeetOnFloorAndScaleIsLearned()
        {
            // 15% larger than average, 2.5 m away, whole body visible. Proportions alone would place them ~2.2 m.
            var recon = new BodyReconstructor();
            double t = 0;
            for (int i = 0; i < 90; i++)
            {
                recon.Reconstruct(Observe(Body(0, 1.15f, 2.5f)), new CameraFrame { CameraPose = _cam, CaptureTime = t }, _src);
                t += 1 / 30.0;
            }
            Assert.IsTrue(recon.DepthFromFloor);
            Assert.AreEqual(2.5f, recon.Pose.Depth, 0.05f);
            Assert.AreEqual(1.15f, recon.AutoScale, 0.04f);
            var truth = Body(0, 1.15f, 2.5f);
            foreach (var k in new[] { Kp.LeftShoulder, Kp.LeftWrist, Kp.RightKnee, Kp.LeftAnkle })
                Assert.Less(Vector3.Distance(truth[(int)k], recon.Pose[k]), 0.08f, $"{k}: truth {truth[(int)k]:F3} got {recon.Pose[k]:F3} scale {recon.AutoScale:F4} depth {recon.Pose.Depth:F3} elbow {recon.Pose[Kp.LeftElbow]:F3} vs {truth[(int)Kp.LeftElbow]:F3}");

            // Feet leave the view: the learned size keeps the distance right.
            var det = Observe(Body(0, 1.15f, 2.5f));
            foreach (var k in new[] { Kp.LeftKnee, Kp.RightKnee, Kp.LeftAnkle, Kp.RightAnkle }) det.Confidence[(int)k] = 0f;
            for (int i = 0; i < 30; i++) { recon.Reconstruct(det, new CameraFrame { CameraPose = _cam, CaptureTime = t }, _src); t += 1 / 30.0; }
            Assert.IsFalse(recon.DepthFromFloor);
            Assert.AreEqual(2.5f, recon.Pose.Depth, 0.08f);
        }

        [Test]
        public void HipsOutOfViewAreInferredNotValid()
        {
            var recon = new BodyReconstructor();
            var det = Observe(Body(0));
            foreach (var k in new[] { Kp.LeftHip, Kp.RightHip, Kp.LeftKnee, Kp.RightKnee, Kp.LeftAnkle, Kp.RightAnkle }) det.Confidence[(int)k] = 0f;
            Assert.IsTrue(recon.Reconstruct(det, new CameraFrame { CameraPose = _cam, CaptureTime = 0 }, _src));
            Assert.IsFalse(recon.Pose.Valid[(int)Kp.LeftHip]);
            Assert.IsTrue(recon.Pose.Inferred[(int)Kp.LeftHip]);
            Assert.IsFalse(recon.Pose.Usable(Kp.LeftKnee));
        }
    }
}
