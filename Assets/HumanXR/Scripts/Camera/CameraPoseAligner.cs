using UnityEngine;

namespace HumanXR
{
    /// <summary>
    /// Maps camera poses reported in a sensor's own tracking space into Unity world space.
    ///
    /// Magic Leap 2 reports the RGB camera pose (MLCVCamera.GetFramePose) relative to where the headset
    /// started tracking (its "unbounded" space), not relative to the app's floor-level XR Origin. Both
    /// spaces are gravity-aligned, so they differ only by a heading (yaw) and an offset. The camera is
    /// rigidly mounted on the headset, so while the head holds still the camera's world pose is known
    /// from the head pose plus the mounting offset; comparing the two gives the yaw and offset.
    /// The estimate is smoothed over many still-head samples and snaps when tracking jumps (relocalisation).
    /// </summary>
    public class CameraPoseAligner
    {
        /// <summary>Camera position in the head (eye-centre) frame. ML2 RGB camera: about 0.5 cm right, 2.75 cm up, 3.8 cm forward.</summary>
        public Vector3 HeadToCameraOffset = new(0.005f, 0.0275f, 0.038f);
        /// <summary>Weight of each new sample once aligned (exponential smoothing).</summary>
        public float Smoothing = 0.1f;
        /// <summary>A sample this far from the estimate is treated as a tracking jump and replaces it.</summary>
        public float SnapDistance = 0.25f;
        public float SnapAngleDeg = 8f;

        public bool HasAlignment { get; private set; }
        public float YawDeg { get; private set; }
        public Vector3 Offset { get; private set; }
        public int Samples { get; private set; }

        Quaternion Rotation => Quaternion.Euler(0f, YawDeg, 0f);

        public void Reset() { HasAlignment = false; Samples = 0; YawDeg = 0f; Offset = Vector3.zero; }

        /// <summary>
        /// Adds a pair of poses taken at the same moment: the head in Unity world space and the camera in
        /// sensor space. Only call this while the head is still, because the two clocks are not synchronised.
        /// Returns false when the sample can't be used (looking almost straight up or down).
        /// </summary>
        public bool AddSample(Pose headWorld, Pose cameraSensor)
        {
            Vector3 headFwd = headWorld.rotation * Vector3.forward;
            Vector3 camFwd = cameraSensor.rotation * Vector3.forward;
            if (Mathf.Abs(headFwd.y) > 0.85f || Mathf.Abs(camFwd.y) > 0.85f) return false;

            float yaw = Mathf.DeltaAngle(Heading(camFwd), Heading(headFwd));
            Vector3 camWorld = headWorld.position + headWorld.rotation * HeadToCameraOffset;
            Vector3 offset = camWorld - Quaternion.Euler(0f, yaw, 0f) * cameraSensor.position;

            bool jump = HasAlignment && (Mathf.Abs(Mathf.DeltaAngle(YawDeg, yaw)) > SnapAngleDeg || (offset - Offset).magnitude > SnapDistance);
            if (!HasAlignment || jump)
            {
                YawDeg = yaw; Offset = offset; HasAlignment = true; Samples = 1;
                return true;
            }
            float k = Mathf.Max(Smoothing, 1f / (Samples + 1)); // plain average for the first samples
            YawDeg = Mathf.Repeat(YawDeg + Mathf.DeltaAngle(YawDeg, yaw) * k + 180f, 360f) - 180f;
            Offset = Vector3.Lerp(Offset, offset, k);
            Samples++;
            return true;
        }

        public Pose ToWorld(Pose cameraSensor)
        {
            var r = Rotation;
            return new Pose(r * cameraSensor.position + Offset, r * cameraSensor.rotation);
        }

        /// <summary>Camera pose implied by the head pose alone (used until aligned, or if the sensor pose is unavailable).</summary>
        public Pose FromHead(Pose headWorld) =>
            new(headWorld.position + headWorld.rotation * HeadToCameraOffset, headWorld.rotation);

        static float Heading(Vector3 v) => Mathf.Atan2(v.x, v.z) * Mathf.Rad2Deg;
    }
}
