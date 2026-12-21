using UnityEngine;

namespace HumanXR
{
    /// <summary>
    /// Drives an imported, Humanoid-rigged anatomy model (skeleton / skinned muscles / organs parented to the
    /// spine) from the reconstructed pose. Bones are only ROTATED (aimed parent->child), so the asset's bone
    /// lengths are preserved; the whole rig is uniformly scaled to the participant's calibrated torso.
    ///
    /// Requirements: the model's Animator must use a Humanoid avatar and be in T-pose or A-pose at bind time,
    /// with no Animator controller playing (or disable the Animator after Awake).
    /// </summary>
    public class HumanoidRetargeter : MonoBehaviour
    {
        [SerializeField] Animator animator;

        // (bone to aim, bone whose position is the aim target, source joint at bone, source joint at child)
        static readonly (HumanBodyBones bone, HumanBodyBones child, Kp from, Kp to)[] Limbs =
        {
            (HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, Kp.LeftShoulder, Kp.LeftElbow),
            (HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand, Kp.LeftElbow, Kp.LeftWrist),
            (HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, Kp.RightShoulder, Kp.RightElbow),
            (HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand, Kp.RightElbow, Kp.RightWrist),
            (HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, Kp.LeftHip, Kp.LeftKnee),
            (HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, Kp.LeftKnee, Kp.LeftAnkle),
            (HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, Kp.RightHip, Kp.RightKnee),
            (HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, Kp.RightKnee, Kp.RightAnkle),
        };

        Transform _hips, _neck, _head, _spineTop;
        Quaternion _bindHipsInRig;        // hips rotation expressed in the rig's (right, up, forward) frame at bind
        float _bindTorsoLength;
        Vector3 _bindScale;

        void Awake()
        {
            if (animator == null) animator = GetComponentInChildren<Animator>();
            if (animator == null || !animator.isHuman) { Debug.LogError("[HumanXR] HumanoidRetargeter needs a Humanoid Animator.", this); enabled = false; return; }
            _hips = animator.GetBoneTransform(HumanBodyBones.Hips);
            _neck = animator.GetBoneTransform(HumanBodyBones.Neck);
            _head = animator.GetBoneTransform(HumanBodyBones.Head);
            _spineTop = animator.GetBoneTransform(HumanBodyBones.UpperChest) ?? animator.GetBoneTransform(HumanBodyBones.Chest) ?? animator.GetBoneTransform(HumanBodyBones.Spine);

            var lua = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm).position;
            var rua = animator.GetBoneTransform(HumanBodyBones.RightUpperArm).position;
            var lul = animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg).position;
            var rul = animator.GetBoneTransform(HumanBodyBones.RightUpperLeg).position;
            _bindTorsoLength = Vector3.Distance((lua + rua) * 0.5f, (lul + rul) * 0.5f);
            // Assumes the model faces its +Z with +Y up, which is the convention for Unity Humanoid imports.
            _bindHipsInRig = Quaternion.Inverse(transform.rotation) * _hips.rotation;
            _bindScale = transform.localScale;
            animator.enabled = false; // we pose the bones directly
        }

        public void Apply(BodyPose3D pose, BodyProfile profile)
        {
            if (!enabled || !pose.HasTorso) return;

            // 1. Root: uniform scale from torso length, yaw from the torso, hips oriented by the full torso frame.
            transform.localScale = _bindScale * (profile.TorsoLength / Mathf.Max(0.05f, _bindTorsoLength));
            Vector3 flatFwd = Vector3.ProjectOnPlane(pose.Forward, Vector3.up);
            if (flatFwd.sqrMagnitude > 1e-4f) transform.rotation = Quaternion.LookRotation(flatFwd, Vector3.up);
            _hips.rotation = pose.TorsoRotation * _bindHipsInRig;
            _hips.position += pose.HipMid - HipCenter();

            // 2. Spine: aim the upper spine at the neck.
            if (_spineTop != null && _neck != null) Aim(_spineTop, _neck.position, pose.Neck);

            // 3. Limbs, parents before children.
            foreach (var (bone, child, from, to) in Limbs)
            {
                var b = animator.GetBoneTransform(bone);
                var c = animator.GetBoneTransform(child);
                if (b == null || c == null) continue;
                if (!pose.Usable(from) || !pose.Usable(to)) continue;
                Vector3 targetDir = pose[to] - pose[from];
                Aim(b, c.position, b.position + targetDir);
            }

            // 4. Head: aim neck at head centre.
            if (_neck != null && _head != null) Aim(_neck, _head.position, pose.HeadCenter);
        }

        Vector3 HipCenter() => (animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg).position +
                                animator.GetBoneTransform(HumanBodyBones.RightUpperLeg).position) * 0.5f;

        /// <summary>Rotate <paramref name="bone"/> so the vector bone->currentChildPos points at targetPos.</summary>
        static void Aim(Transform bone, Vector3 currentChildPos, Vector3 targetPos)
        {
            Vector3 cur = currentChildPos - bone.position, tgt = targetPos - bone.position;
            if (cur.sqrMagnitude < 1e-8f || tgt.sqrMagnitude < 1e-8f) return;
            bone.rotation = Quaternion.FromToRotation(cur, tgt) * bone.rotation;
        }
    }
}
