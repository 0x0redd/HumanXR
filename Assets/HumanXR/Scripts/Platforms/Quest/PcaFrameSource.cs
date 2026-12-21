using System;
using Meta.XR;
using UnityEngine;
#if UNITY_ANDROID && !UNITY_EDITOR
using UnityEngine.Android;
#endif

namespace HumanXR
{
    /// <summary>
    /// Quest 3 / 3S RGB camera via Meta's Passthrough Camera API (MRUK PassthroughCameraAccess).
    /// The horizonos.permission.HEADSET_CAMERA permission is requested once, by OVRManager
    /// ("Permission Requests On Startup > Passthrough Camera Access"), as Meta recommends a single requester.
    /// This class only reports the permission state.
    /// </summary>
    public class PcaFrameSource : FrameSource
    {
        [SerializeField] PassthroughCameraAccess cameraAccess;

        const string CameraPermission = "horizonos.permission.HEADSET_CAMERA";
        CameraFrame _frame;
        int _frameId;
        bool _hasPermission = true;
        float _nextPermissionCheck;

        public override bool IsReady => cameraAccess != null && cameraAccess.IsPlaying;
        public override bool HasNewFrame => IsReady && cameraAccess.IsUpdatedThisFrame;
        public override Vector2Int Resolution => IsReady ? cameraAccess.CurrentResolution : Vector2Int.zero;

        public override string Status
        {
            get
            {
                if (!PassthroughCameraAccess.IsSupported) return "Passthrough Camera API not supported on this device/OS";
                if (!_hasPermission) return "Waiting for camera permission (if denied: Settings > Privacy > Permissions)";
                return IsReady ? $"PCA {Resolution.x}x{Resolution.y}" : "waiting for camera permission / first frame";
            }
        }

        void Awake()
        {
            if (cameraAccess == null) cameraAccess = GetComponent<PassthroughCameraAccess>();
        }

        void Update()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!IsReady && Time.unscaledTime >= _nextPermissionCheck)
            {
                _hasPermission = Permission.HasUserAuthorizedPermission(CameraPermission);
                _nextPermissionCheck = Time.unscaledTime + 1f;
            }
#endif
            if (!HasNewFrame) return;
            _frame.Texture = cameraAccess.GetTexture();
            // Pose is sampled at the image timestamp by MRUK, not at render time.
            _frame.CameraPose = cameraAccess.GetCameraPose();
            double age = (DateTime.UtcNow - cameraAccess.Timestamp).TotalSeconds;
            _frame.CaptureTime = Time.realtimeSinceStartupAsDouble - Math.Clamp(age, 0.0, 1.0);
            _frame.FrameId = ++_frameId;
        }

        public override CameraFrame GetFrame() => _frame;

        public override Ray ViewportPointToRay(Vector2 viewport, Pose cameraPose) =>
            cameraAccess.ViewportPointToRay(viewport, cameraPose);
    }
}
