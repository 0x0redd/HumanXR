using System;
using UnityEngine;

namespace HumanXR
{
    /// <summary>
    /// Body segment lengths in metres, measured between COCO keypoints (not exact anatomical landmarks).
    /// Defaults are rough adult averages; calibration replaces them with the participant's values.
    /// </summary>
    [Serializable]
    public class BodyProfile
    {
        public float ShoulderWidth = 0.37f;  // L shoulder kp <-> R shoulder kp
        public float HipWidth = 0.26f;       // L hip kp <-> R hip kp
        public float TorsoLength = 0.50f;    // shoulder midpoint <-> hip midpoint
        public float UpperArm = 0.29f;       // shoulder -> elbow
        public float Forearm = 0.26f;        // elbow -> wrist
        public float Thigh = 0.42f;          // hip -> knee
        public float Shin = 0.42f;           // knee -> ankle
        public bool Calibrated;

        public const float RefShoulderWidth = 0.37f, RefTorsoLength = 0.50f;

        /// <summary>Lateral scale relative to the reference body used to lay out torso anatomy.</summary>
        public float WidthScale => ShoulderWidth / RefShoulderWidth;
        public float HeightScale => TorsoLength / RefTorsoLength;

        public float LengthOf(Kp parent, Kp child) => (parent, child) switch
        {
            (Kp.LeftShoulder, Kp.LeftElbow) or (Kp.RightShoulder, Kp.RightElbow) => UpperArm,
            (Kp.LeftElbow, Kp.LeftWrist) or (Kp.RightElbow, Kp.RightWrist) => Forearm,
            (Kp.LeftHip, Kp.LeftKnee) or (Kp.RightHip, Kp.RightKnee) => Thigh,
            (Kp.LeftKnee, Kp.LeftAnkle) or (Kp.RightKnee, Kp.RightAnkle) => Shin,
            _ => 0f
        };

        public BodyProfile Clone() => (BodyProfile)MemberwiseClone();

        /// <summary>Copy with every length multiplied by <paramref name="s"/> (a larger or smaller person, same proportions).</summary>
        public BodyProfile Scaled(float s)
        {
            var c = Clone();
            c.ShoulderWidth *= s; c.HipWidth *= s; c.TorsoLength *= s;
            c.UpperArm *= s; c.Forearm *= s; c.Thigh *= s; c.Shin *= s;
            return c;
        }

        public override string ToString() =>
            $"shoulders {ShoulderWidth:F2} m, torso {TorsoLength:F2} m, upper arm {UpperArm:F2}, forearm {Forearm:F2}, thigh {Thigh:F2}, shin {Shin:F2}";
    }
}
