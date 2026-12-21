using UnityEngine;

namespace HumanXR
{
    /// <summary>
    /// A camera image plus everything needed to turn image points back into world rays.
    /// Viewport convention everywhere in HumanXR: (0,0) = bottom-left, (1,1) = top-right,
    /// matching Meta's PassthroughCameraAccess.
    /// </summary>
    public struct CameraFrame
    {
        public Texture Texture;
        /// <summary>World pose of the RGB camera at capture time (not the headset origin).</summary>
        public Pose CameraPose;
        /// <summary>Capture time in seconds (Time.realtimeSinceStartupAsDouble base).</summary>
        public double CaptureTime;
        public int FrameId;
    }

    /// <summary>Abstract camera input, so the pipeline runs on Quest (PCA) or in the Editor (webcam).</summary>
    public abstract class FrameSource : MonoBehaviour
    {
        /// <summary>True once frames are flowing.</summary>
        public abstract bool IsReady { get; }

        /// <summary>True if a new image arrived since the last Update.</summary>
        public abstract bool HasNewFrame { get; }

        public abstract Vector2Int Resolution { get; }

        /// <summary>Latest frame. Only valid when IsReady.</summary>
        public abstract CameraFrame GetFrame();

        /// <summary>World-space ray through a viewport point, using the camera pose captured with the frame.</summary>
        public abstract Ray ViewportPointToRay(Vector2 viewport, Pose cameraPose);

        /// <summary>Human-readable status for the HUD (e.g. "waiting for permission").</summary>
        public virtual string Status => IsReady ? "camera ok" : "camera starting";
    }
}
