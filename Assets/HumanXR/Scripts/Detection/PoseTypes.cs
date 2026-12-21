using UnityEngine;

namespace HumanXR
{
    /// <summary>One detected person in viewport space (0,0 bottom-left .. 1,1 top-right).</summary>
    public class PersonDetection
    {
        public Rect Box;                 // viewport-space bounding box
        public float Score;
        public readonly Vector2[] Keypoints = new Vector2[Coco.Count];
        public readonly float[] Confidence = new float[Coco.Count];

        public float Area => Box.width * Box.height;

        public void CopyFrom(PersonDetection o)
        {
            Box = o.Box; Score = o.Score;
            System.Array.Copy(o.Keypoints, Keypoints, Coco.Count);
            System.Array.Copy(o.Confidence, Confidence, Coco.Count);
        }
    }

    /// <summary>All people found in one camera frame, plus the frame's capture metadata.</summary>
    public class PoseFrame
    {
        public CameraFrame Frame;
        public readonly System.Collections.Generic.List<PersonDetection> People = new();
        public float InferenceMs;
    }
}
