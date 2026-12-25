using System.Collections.Generic;
using UnityEngine;

namespace HumanXR
{
    /// <summary>
    /// The 26 hand joints, in Unity XR Hands order (XRHandJointID Wrist .. LittleTip, index = id - 1),
    /// and how they chain into bones.
    /// </summary>
    public static class HandJoints
    {
        public const int Count = 26;
        public const int Wrist = 0, Palm = 1,
            ThumbMetacarpal = 2, ThumbProximal = 3, ThumbDistal = 4, ThumbTip = 5,
            IndexMetacarpal = 6, IndexProximal = 7, IndexIntermediate = 8, IndexDistal = 9, IndexTip = 10,
            MiddleMetacarpal = 11, MiddleProximal = 12, MiddleIntermediate = 13, MiddleDistal = 14, MiddleTip = 15,
            RingMetacarpal = 16, RingProximal = 17, RingIntermediate = 18, RingDistal = 19, RingTip = 20,
            LittleMetacarpal = 21, LittleProximal = 22, LittleIntermediate = 23, LittleDistal = 24, LittleTip = 25;

        public static readonly string[] Names =
        {
            "Wrist", "Palm",
            "ThumbMetacarpal", "ThumbProximal", "ThumbDistal", "ThumbTip",
            "IndexMetacarpal", "IndexProximal", "IndexIntermediate", "IndexDistal", "IndexTip",
            "MiddleMetacarpal", "MiddleProximal", "MiddleIntermediate", "MiddleDistal", "MiddleTip",
            "RingMetacarpal", "RingProximal", "RingIntermediate", "RingDistal", "RingTip",
            "LittleMetacarpal", "LittleProximal", "LittleIntermediate", "LittleDistal", "LittleTip",
        };

        /// <summary>The joint each bone segment points to (-1 for fingertips).</summary>
        public static readonly int[] Next = BuildNext();
        /// <summary>The joint before it along the finger (-1 for the wrist).</summary>
        public static readonly int[] Prev = BuildPrev();

        public static bool IsThumb(int j) => j >= ThumbMetacarpal && j <= ThumbTip;
        public static bool IsTip(int j) => j is ThumbTip or IndexTip or MiddleTip or RingTip or LittleTip;

        static int[] BuildNext()
        {
            var n = new int[Count];
            for (int j = 0; j < Count; j++) n[j] = IsTip(j) ? -1 : j + 1;
            n[Wrist] = MiddleProximal;   // the hand's long axis
            n[Palm] = MiddleProximal;
            return n;
        }

        static int[] BuildPrev()
        {
            var p = new int[Count];
            for (int j = 0; j < Count; j++) p[j] = j - 1;
            p[Wrist] = -1; p[Palm] = Wrist;
            foreach (int m in new[] { ThumbMetacarpal, IndexMetacarpal, MiddleMetacarpal, RingMetacarpal, LittleMetacarpal }) p[m] = Wrist;
            return p;
        }
    }

    /// <summary>
    /// Orientation of every hand joint built from joint positions only. The rest pose of the model and
    /// the live tracked hand go through the same construction, so a bone's rotation is
    /// frame(live) * frame(rest)^-1 and no runtime's per-joint axis convention matters.
    ///   hand:    forward = wrist -> middle MCP, up = palm normal (forward x radial)
    ///   fingers: forward = along the segment, up = forward x radial (flexion stays about the radial axis)
    ///   thumb:   forward = along the segment, up = palm normal (the thumb flexes across the palm)
    /// </summary>
    public static class HandFrames
    {
        public static void Compute(IReadOnlyList<Vector3> p, Quaternion[] rot)
        {
            Vector3 fwdHand = Dir(p[HandJoints.MiddleProximal] - p[HandJoints.Wrist], Vector3.forward);
            Vector3 radial = Dir(p[HandJoints.IndexProximal] - p[HandJoints.LittleProximal], Vector3.right);
            Vector3 palmNormal = Vector3.Cross(fwdHand, radial);
            if (palmNormal.sqrMagnitude < 1e-8f) palmNormal = Vector3.Cross(fwdHand, Vector3.up);
            if (palmNormal.sqrMagnitude < 1e-8f) palmNormal = Vector3.Cross(fwdHand, Vector3.right);
            palmNormal.Normalize();
            var hand = Quaternion.LookRotation(fwdHand, palmNormal);

            for (int j = 0; j < HandJoints.Count; j++)
            {
                if (j is HandJoints.Wrist or HandJoints.Palm) { rot[j] = hand; continue; }
                int next = HandJoints.Next[j];
                Vector3 seg = next >= 0 ? p[next] - p[j] : p[j] - p[HandJoints.Prev[j]];
                if (seg.sqrMagnitude < 1e-10f) { rot[j] = hand; continue; }
                seg.Normalize();
                Vector3 up = HandJoints.IsThumb(j) ? palmNormal : Vector3.Cross(seg, radial);
                up -= Vector3.Dot(up, seg) * seg;
                rot[j] = up.sqrMagnitude < 1e-8f ? Quaternion.LookRotation(seg, palmNormal) : Quaternion.LookRotation(seg, up);
            }
        }

        static Vector3 Dir(Vector3 v, Vector3 fallback) => v.sqrMagnitude > 1e-10f ? v.normalized : fallback;

        /// <summary>Overall hand size relative to the rest pose: palm width and middle finger length.</summary>
        public static float SizeRatio(IReadOnlyList<Vector3> live, IReadOnlyList<Vector3> rest)
        {
            float w = Ratio(live, rest, HandJoints.IndexProximal, HandJoints.LittleProximal);
            float l = (Ratio(live, rest, HandJoints.MiddleProximal, HandJoints.MiddleIntermediate)
                     + Ratio(live, rest, HandJoints.MiddleIntermediate, HandJoints.MiddleDistal)
                     + Ratio(live, rest, HandJoints.MiddleDistal, HandJoints.MiddleTip)) / 3f;
            return Mathf.Clamp((w + l) * 0.5f, 0.6f, 1.6f);
        }

        static float Ratio(IReadOnlyList<Vector3> a, IReadOnlyList<Vector3> b, int i, int j)
        {
            float rb = Vector3.Distance(b[i], b[j]);
            return rb > 1e-5f ? Vector3.Distance(a[i], a[j]) / rb : 1f;
        }
    }

    /// <summary>
    /// One skinned anatomy hand (the FBX from Tools~/blender_build_hands.py). Its bones are flattened
    /// under the model root at load, then each frame every bone is put on its joint, turned by
    /// frame(live) * frame(rest)^-1 and stretched along its segment to the live bone length, so bones,
    /// tendons, vessels and skin follow each finger and fit the user's hand size.
    /// </summary>
    public class HandRig
    {
        public readonly Transform Root;
        public readonly Transform[] Bones = new Transform[HandJoints.Count];
        public readonly Vector3[] RestPositions = new Vector3[HandJoints.Count];   // root space
        public readonly List<SkinnedMeshRenderer> Renderers = new();
        public readonly Quaternion[] LiveFrames = new Quaternion[HandJoints.Count];
        readonly Quaternion[] _restFrames = new Quaternion[HandJoints.Count];
        readonly Quaternion[] _restBoneRot = new Quaternion[HandJoints.Count];
        readonly float[] _restLength = new float[HandJoints.Count];
        readonly int[] _lengthAxis = new int[HandJoints.Count];
        readonly Vector3[] _restScale = new Vector3[HandJoints.Count];

        public bool IsValid { get; }
        public string Missing { get; }

        public HandRig(Transform root)
        {
            Root = root;
            var all = root.GetComponentsInChildren<Transform>(true);
            var missing = new List<string>();
            for (int j = 0; j < HandJoints.Count; j++)
            {
                foreach (var t in all) if (t.name == HandJoints.Names[j]) { Bones[j] = t; break; }
                if (Bones[j] == null) missing.Add(HandJoints.Names[j]);
            }
            Missing = string.Join(", ", missing);
            IsValid = missing.Count == 0;
            root.GetComponentsInChildren(true, Renderers);
            if (!IsValid) return;

            for (int j = 0; j < HandJoints.Count; j++)
            {
                RestPositions[j] = root.InverseTransformPoint(Bones[j].position);
                _restBoneRot[j] = Quaternion.Inverse(root.rotation) * Bones[j].rotation;
            }
            HandFrames.Compute(RestPositions, _restFrames);
            for (int j = 0; j < HandJoints.Count; j++)
            {
                int next = HandJoints.Next[j];
                Vector3 seg = next >= 0 ? RestPositions[next] - RestPositions[j] : Vector3.zero;
                _restLength[j] = seg.magnitude;
                // which local axis of the bone runs along its segment (Y for Blender bones)
                Vector3 local = Quaternion.Inverse(_restBoneRot[j]) * seg;
                Vector3 a = new(Mathf.Abs(local.x), Mathf.Abs(local.y), Mathf.Abs(local.z));
                _lengthAxis[j] = a.x >= a.y && a.x >= a.z ? 0 : a.y >= a.z ? 1 : 2;
            }
            // Flatten: every bone directly under the root, so a bone's scale doesn't leak into its children.
            for (int j = 0; j < HandJoints.Count; j++) { Bones[j].SetParent(root, true); _restScale[j] = Bones[j].localScale; }
            foreach (var r in Renderers)
            {
                r.updateWhenOffscreen = false;
                r.localBounds = new Bounds(Vector3.zero, Vector3.one * 2f);
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
                r.skinnedMotionVectors = false;
            }
        }

        /// <summary>Poses the hand from live joint positions given in the root's space.</summary>
        public void Apply(IReadOnlyList<Vector3> joints)
        {
            if (!IsValid) return;
            HandFrames.Compute(joints, LiveFrames);
            float size = HandFrames.SizeRatio(joints, RestPositions);
            for (int j = 0; j < HandJoints.Count; j++)
            {
                var b = Bones[j];
                b.localPosition = joints[j];
                b.localRotation = LiveFrames[j] * Quaternion.Inverse(_restFrames[j]) * _restBoneRot[j];
                Vector3 s = Vector3.one * size;
                int next = HandJoints.Next[j];
                if (next >= 0 && _restLength[j] > 1e-4f && j != HandJoints.Wrist && j != HandJoints.Palm)
                    s[_lengthAxis[j]] = Mathf.Clamp(Vector3.Distance(joints[j], joints[next]) / _restLength[j], 0.5f, 2f);
                b.localScale = Vector3.Scale(_restScale[j], s);
            }
        }

        public void ResetToRest() => Apply(RestPositions);
    }
}
