using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.XR.Hands;

namespace HumanXR.Tests
{
    /// <summary>The anatomy hands: joint naming, the position-only joint frames and the skinned FBX driver.</summary>
    public class AnatomyHandTests
    {
        const string Dir = "Assets/HumanXR/Art/Hands/";

        static GameObject Load(string side) => AssetDatabase.LoadAssetAtPath<GameObject>(Dir + $"AnatomyHand_{side}.fbx");

        static Vector3[] RestJoints(GameObject model)
        {
            var all = model.GetComponentsInChildren<Transform>(true);
            return HandJoints.Names.Select(n => model.transform.InverseTransformPoint(all.First(t => t.name == n).position)).ToArray();
        }

        [Test]
        public void JointNamesMatchUnityXRHands()
        {
            for (int i = 0; i < HandJoints.Count; i++)
                Assert.AreEqual(XRHandJointIDUtility.FromIndex(i).ToString(), HandJoints.Names[i]);
        }

        [TestCase("L"), TestCase("R")]
        public void ModelHasEveryJointLayerAndClip(string side)
        {
            var model = Load(side);
            Assert.NotNull(model, "run Tools~/blender_build_hands.py");
            var names = model.GetComponentsInChildren<Transform>(true).Select(t => t.name).ToHashSet();
            foreach (var n in HandJoints.Names) Assert.IsTrue(names.Contains(n), "missing bone " + n);
            var layers = model.GetComponentsInChildren<SkinnedMeshRenderer>(true).Select(r => r.name.Split('_')[0]).OrderBy(n => n);
            CollectionAssert.AreEqual(new[] { "Bones", "Muscles", "Skin", "Vessels" }, layers);
            var clips = AssetDatabase.LoadAllAssetsAtPath(Dir + $"AnatomyHand_{side}.fbx").OfType<AnimationClip>()
                .Where(c => !c.name.StartsWith("__preview__")).Select(c => c.name).ToArray();
            foreach (var n in new[] { "Open", "Fist", "Pinch", "Point", "Wave" }) CollectionAssert.Contains(clips, n);
        }

        [Test]
        public void HandsAreAnatomicallyLeftAndRight()
        {
            // rest pose: anatomical position, palms facing +Z, left hand on -X (Unity's left)
            var l = RestJoints(Load("L"));
            var r = RestJoints(Load("R"));
            Assert.Less(l[HandJoints.Wrist].x, -0.15f);
            Assert.Greater(r[HandJoints.Wrist].x, 0.15f);
            // thumbs point away from the body, fingers curl slightly forward (towards the palm side)
            Assert.Less(l[HandJoints.ThumbTip].x, l[HandJoints.LittleTip].x);
            Assert.Greater(r[HandJoints.ThumbTip].x, r[HandJoints.LittleTip].x);
            Assert.Greater(l[HandJoints.IndexTip].z, l[HandJoints.IndexProximal].z);
            Assert.Greater(r[HandJoints.IndexTip].z, r[HandJoints.IndexProximal].z);
            // plausible adult hand: wrist to middle fingertip 16-21 cm
            float len = Vector3.Distance(l[HandJoints.Wrist], l[HandJoints.MiddleTip]);
            Assert.That(len, Is.InRange(0.16f, 0.21f));
        }

        [Test]
        public void RigidMotionTurnsEveryFrameTheSameWay()
        {
            var rest = RestJoints(Load("L"));
            var q = Quaternion.Euler(30, -70, 15);
            var live = rest.Select(p => q * p + new Vector3(0.3f, 1.2f, -0.4f)).ToArray();
            var a = new Quaternion[HandJoints.Count];
            var b = new Quaternion[HandJoints.Count];
            HandFrames.Compute(rest, a);
            HandFrames.Compute(live, b);
            for (int j = 0; j < HandJoints.Count; j++)
                Assert.Less(Quaternion.Angle(b[j] * Quaternion.Inverse(a[j]), q), 0.05f, HandJoints.Names[j]);
            Assert.AreEqual(1f, HandFrames.SizeRatio(live, rest), 1e-4f);
        }

        [Test]
        public void BendingAFingerOnlyTurnsThatFingerAboutTheRadialAxis()
        {
            var rest = RestJoints(Load("L"));
            var live = (Vector3[])rest.Clone();
            Vector3 radial = (rest[HandJoints.IndexProximal] - rest[HandJoints.LittleProximal]).normalized;
            var bend = Quaternion.AngleAxis(60f, radial);
            Vector3 pip = rest[HandJoints.MiddleIntermediate];
            foreach (int j in new[] { HandJoints.MiddleIntermediate + 1, HandJoints.MiddleTip })
                live[j] = pip + bend * (rest[j] - pip);
            var a = new Quaternion[HandJoints.Count];
            var b = new Quaternion[HandJoints.Count];
            HandFrames.Compute(rest, a);
            HandFrames.Compute(live, b);
            for (int j = 0; j < HandJoints.Count; j++)
            {
                var d = b[j] * Quaternion.Inverse(a[j]);
                if (j is HandJoints.MiddleIntermediate or HandJoints.MiddleDistal or HandJoints.MiddleTip)
                {
                    d.ToAngleAxis(out float ang, out var axis);
                    Assert.Greater(ang, 20f, HandJoints.Names[j]);
                    Assert.Greater(Mathf.Abs(Vector3.Dot(axis.normalized, radial)), 0.95f, HandJoints.Names[j] + " bends about the radial axis");
                }
                else Assert.Less(Quaternion.Angle(d, Quaternion.identity), 0.05f, HandJoints.Names[j]);
            }
        }

        [Test]
        public void DriverReproducesRestAndMovesTheSkinnedMeshRigidly()
        {
            var go = Object.Instantiate(Load("L"));
            try
            {
                var rig = new HandRig(go.transform);
                Assert.IsTrue(rig.IsValid, rig.Missing);
                var smr = rig.Renderers.First(r => r.name.StartsWith("Bones"));
                var before = Baked(smr, go.transform);

                rig.ResetToRest();
                var rest = Baked(smr, go.transform);
                Assert.Less(MaxDist(before, rest), 1e-4f, "posing at rest must not move the mesh");

                // the same hand turned and moved: every vertex follows rigidly
                var q = Quaternion.Euler(-40, 25, 80);
                var t = new Vector3(0.2f, -0.1f, 0.35f);
                rig.Apply(rig.RestPositions.Select(p => q * p + t).ToArray());
                var moved = Baked(smr, go.transform);
                Assert.Less(MaxDist(rest.Select(p => q * p + t).ToArray(), moved), 1e-3f);

                // a 10% larger hand (scaled about the wrist) gives a 10% larger mesh
                Vector3 w = rig.RestPositions[HandJoints.Wrist];
                rig.Apply(rig.RestPositions.Select(p => w + (p - w) * 1.1f).ToArray());
                var big = Baked(smr, go.transform);
                Assert.Less(MaxDist(rest.Select(p => w + (p - w) * 1.1f).ToArray(), big), 2.5e-3f);
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void EveryViewModeShowsSomethingOnTheHands()
        {
            foreach (ViewMode m in System.Enum.GetValues(typeof(ViewMode)))
                Assert.GreaterOrEqual(Enumerable.Range(0, 4).Max(l => AnatomyHands.LayerAlpha(m, l)), 0.45f, m.ToString());
        }

        static Vector3[] Baked(SkinnedMeshRenderer smr, Transform root)
        {
            var m = new Mesh();
            smr.BakeMesh(m, true);
            var v = m.vertices.Select(p => root.InverseTransformPoint(smr.transform.TransformPoint(p))).ToArray();
            Object.DestroyImmediate(m);
            return v;
        }

        static float MaxDist(Vector3[] a, Vector3[] b) => a.Zip(b, Vector3.Distance).Max();
    }
}
