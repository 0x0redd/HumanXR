namespace HumanXR
{
    /// <summary>COCO-17 keypoint order used by YOLO-pose / MoveNet style models.
    /// "Left"/"Right" always refer to the observed person's own left/right.</summary>
    public enum Kp
    {
        Nose = 0, LeftEye, RightEye, LeftEar, RightEar,
        LeftShoulder, RightShoulder, LeftElbow, RightElbow, LeftWrist, RightWrist,
        LeftHip, RightHip, LeftKnee, RightKnee, LeftAnkle, RightAnkle
    }

    public static class Coco
    {
        public const int Count = 17;

        /// <summary>Bones of the stick figure (parent, child).</summary>
        public static readonly (Kp a, Kp b)[] Bones =
        {
            (Kp.LeftShoulder, Kp.RightShoulder),
            (Kp.LeftShoulder, Kp.LeftElbow), (Kp.LeftElbow, Kp.LeftWrist),
            (Kp.RightShoulder, Kp.RightElbow), (Kp.RightElbow, Kp.RightWrist),
            (Kp.LeftShoulder, Kp.LeftHip), (Kp.RightShoulder, Kp.RightHip),
            (Kp.LeftHip, Kp.RightHip),
            (Kp.LeftHip, Kp.LeftKnee), (Kp.LeftKnee, Kp.LeftAnkle),
            (Kp.RightHip, Kp.RightKnee), (Kp.RightKnee, Kp.RightAnkle),
        };

        public static string Name(Kp k) => k switch
        {
            Kp.LeftShoulder => "L shoulder", Kp.RightShoulder => "R shoulder",
            Kp.LeftElbow => "L elbow", Kp.RightElbow => "R elbow",
            Kp.LeftWrist => "L wrist", Kp.RightWrist => "R wrist",
            Kp.LeftHip => "L hip", Kp.RightHip => "R hip",
            Kp.LeftKnee => "L knee", Kp.RightKnee => "R knee",
            Kp.LeftAnkle => "L ankle", Kp.RightAnkle => "R ankle",
            _ => k.ToString()
        };
    }
}
