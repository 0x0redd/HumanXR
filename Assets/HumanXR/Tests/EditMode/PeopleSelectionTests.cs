using NUnit.Framework;
using UnityEngine;

namespace HumanXR.Tests
{
    public class PeopleSelectionTests
    {
        static PersonDetection Person(float x, float w = 0.2f)
        {
            var p = new PersonDetection { Box = new Rect(x, 0.1f, w, 0.8f), Score = 0.9f };
            for (int k = 0; k < Coco.Count; k++) { p.Keypoints[k] = new Vector2(x + w / 2, 0.5f); p.Confidence[k] = 0.9f; }
            return p;
        }

        static PoseFrame Frame(double t, params PersonDetection[] people)
        {
            var f = new PoseFrame { Frame = new CameraFrame { CaptureTime = t, CameraPose = Pose.identity } };
            f.People.AddRange(people);
            return f;
        }

        [Test]
        public void PeopleTracker_KeepsIdsWhilePeopleMove()
        {
            var tracker = new PeopleTracker();
            tracker.Update(Frame(0.0, Person(0.1f), Person(0.6f)), null);
            Assert.AreEqual(2, tracker.People.Count);
            int left = tracker.Overlapping(new Rect(0.1f, 0.1f, 0.2f, 0.8f)).Id;
            int right = tracker.Overlapping(new Rect(0.6f, 0.1f, 0.2f, 0.8f)).Id;
            Assert.AreNotEqual(left, right);

            // both walk a little to the right; detections arrive in the opposite order
            tracker.Update(Frame(0.1, Person(0.63f), Person(0.13f)), null);
            Assert.AreEqual(2, tracker.People.Count);
            Assert.AreEqual(left, tracker.Overlapping(new Rect(0.13f, 0.1f, 0.2f, 0.8f)).Id);
            Assert.AreEqual(right, tracker.Overlapping(new Rect(0.63f, 0.1f, 0.2f, 0.8f)).Id);

            // one leaves: dropped after MaxAgeSeconds
            tracker.Update(Frame(0.2, Person(0.65f)), null);
            tracker.Update(Frame(1.0, Person(0.66f)), null);
            Assert.AreEqual(1, tracker.People.Count);
            Assert.AreEqual(right, tracker.People[0].Id);
        }

        [Test]
        public void TargetTracker_WaitsForExplicitChoiceAndFollowsIt()
        {
            var t = new TargetPersonTracker { AutoAcquire = false };
            var a = Person(0.1f, 0.3f);    // larger, would win automatic acquisition
            var b = Person(0.6f);
            Assert.IsFalse(t.Update(Frame(0.0, a, b), 0.0));
            Assert.AreEqual(TrackingState.Searching, t.State);

            t.ForceTarget(b, 0.0);
            Assert.IsTrue(t.Update(Frame(0.1, a, Person(0.62f)), 0.1));
            Assert.AreEqual(0.62f, t.Target.Box.x, 1e-4f);

            t.Release();
            Assert.IsFalse(t.Update(Frame(0.2, a, b), 0.2));
            Assert.IsFalse(t.HasTarget);
        }
    }
}
