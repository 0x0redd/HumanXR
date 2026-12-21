using System;
using System.Threading.Tasks;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Android;
using UnityEngine.XR.MagicLeap;
using MLPermissions = MagicLeap.Android.Permissions;

namespace HumanXR
{
    /// <summary>
    /// Magic Leap 2 RGB camera via MLCamera (CV camera stream, RGBA), with per-frame intrinsics and the
    /// camera pose at capture time from MLCVCamera.GetFramePose.
    ///
    /// GetFramePose reports the pose in the headset's own tracking space, not in the app's floor-level
    /// XR Origin space, so poses go through a <see cref="CameraPoseAligner"/> that learns the mapping while
    /// the head is still. Until then (and if the sensor pose is unavailable) the camera pose is derived
    /// from the head pose plus the camera's mounting offset.
    /// Needs android.permission.CAMERA, requested here at start.
    /// </summary>
    public class MagicLeapFrameSource : FrameSource
    {
        [Tooltip("CV is the stream Magic Leap reserves for computer vision; Main also works if CV is busy.")]
        [SerializeField] MLCamera.Identifier cameraId = MLCamera.Identifier.CV;
        [SerializeField] Vector2Int requestedResolution = new(1280, 960);
        [Tooltip("The XR camera (head). Defaults to Camera.main.")]
        [SerializeField] Transform viewer;
        [Tooltip("RGB camera position relative to the eye centre (m), head frame.")]
        [SerializeField] Vector3 headToCameraOffset = new(0.005f, 0.0275f, 0.038f);
        [Tooltip("Used only if the camera reports no intrinsics.")]
        [SerializeField, Range(30, 120)] float fallbackHorizontalFov = 75f;
        [Tooltip("Typical time from exposure to the frame callback (s).")]
        [SerializeField, Range(0f, 0.2f)] float captureLatency = 0.04f;
        [Tooltip("Head speeds below these count as still, for pose alignment.")]
        [SerializeField] float stillDegPerSec = 6f;
        [SerializeField] float stillMetersPerSec = 0.06f;

        MLCamera _camera;
        Texture2D _tex;
        CameraFrame _frame;
        int _frameId;
        bool _pending, _new;
        PinholeIntrinsics _intrinsics;
        bool _hasIntrinsics;
        readonly CameraPoseAligner _aligner = new();
        bool _permissionGranted, _permissionDenied, _starting, _capturing;
        string _status = "requesting camera permission";
        Vector3 _lastViewerPos;
        Quaternion _lastViewerRot = Quaternion.identity;
        float _stillFor;
        bool _sensorPoseOk;

        public override bool IsReady => _tex != null && _frameId > 0;
        public override bool HasNewFrame => _new;
        public override Vector2Int Resolution => _tex != null ? new Vector2Int(_tex.width, _tex.height) : Vector2Int.zero;

        public override string Status
        {
            get
            {
                if (_permissionDenied) return "Camera permission denied (Settings > Apps > HumanXR > Permissions)";
                if (!IsReady) return _status;
                string pose = !_sensorPoseOk ? "head pose" : _aligner.HasAlignment ? "pose aligned" : "aligning pose - hold your head still";
                return $"ML2 camera {Resolution.x}x{Resolution.y} | {pose}";
            }
        }

        /// <summary>The mapping from camera tracking space to world space; exposed for the HUD/tests.</summary>
        public CameraPoseAligner Aligner => _aligner;

        void Start()
        {
            if (viewer == null && Camera.main != null) viewer = Camera.main.transform;
            _aligner.HeadToCameraOffset = headToCameraOffset;
            if (viewer != null) { _lastViewerPos = viewer.position; _lastViewerRot = viewer.rotation; }
            MLPermissions.RequestPermission(Permission.Camera, OnPermissionGranted, OnPermissionDenied, OnPermissionDenied);
        }

        void OnPermissionGranted(string permission) { _permissionGranted = true; _permissionDenied = false; _ = StartCameraAsync(); }
        void OnPermissionDenied(string permission) { _permissionDenied = true; }

        async Task StartCameraAsync()
        {
            if (_starting || _capturing) return;
            _starting = true;
            try
            {
                _status = "waiting for the camera";
                while (this != null && isActiveAndEnabled)
                {
                    if (MLCamera.GetDeviceAvailabilityStatus(cameraId, out bool available).IsOk && available) break;
                    await Task.Delay(500);
                }
                if (this == null || !isActiveAndEnabled) return;

                var ctx = MLCamera.ConnectContext.Create();
                ctx.CamId = cameraId;
                ctx.Flags = MLCamera.ConnectFlag.CamOnly;
                ctx.EnableVideoStabilization = false;
                _camera = await MLCamera.CreateAndConnectAsync(ctx);
                if (_camera == null) { _status = "could not connect to the camera"; return; }

                var caps = MLCamera.GetImageStreamCapabilitiesForCamera(_camera, MLCamera.CaptureType.Video);
                if (!MLCamera.TryGetBestFitStreamCapabilityFromCollection(caps, requestedResolution.x, requestedResolution.y, MLCamera.CaptureType.Video, out var cap))
                { _status = "camera has no video stream"; return; }

                var config = new MLCamera.CaptureConfig
                {
                    CaptureFrameRate = MLCamera.CaptureFrameRate._30FPS,
                    StreamConfigs = new[] { MLCamera.CaptureStreamConfig.Create(cap, MLCamera.OutputFormat.RGBA_8888) },
                };
                var result = _camera.PrepareCapture(config, out _);
                if (!result.IsOk) { _status = "camera prepare failed: " + result; return; }
                await _camera.PreCaptureAEAWBAsync();
                _camera.OnRawVideoFrameAvailable += OnFrame;
                result = await _camera.CaptureVideoStartAsync();
                if (!result.IsOk) { _camera.OnRawVideoFrameAvailable -= OnFrame; _status = "camera start failed: " + result; return; }
                _capturing = true;
                _status = $"camera started {cap.Width}x{cap.Height}, waiting for first frame";
            }
            catch (Exception e)
            {
                _status = "camera error: " + e.Message;
                Debug.LogException(e);
            }
            finally { _starting = false; }
        }

        async Task StopCameraAsync()
        {
            var cam = _camera;
            _camera = null;
            if (cam == null) return;
            cam.OnRawVideoFrameAvailable -= OnFrame;
            try
            {
                if (_capturing) await cam.CaptureVideoStopAsync();
                await cam.DisconnectAsync();
            }
            catch (Exception e) { Debug.LogException(e); }
            _capturing = false;
        }

        void OnApplicationPause(bool paused)
        {
            // The camera is released while the app is in the background, as Magic Leap recommends.
            if (paused) _ = StopCameraAsync();
            else if (_permissionGranted) _ = StartCameraAsync();
        }

        void OnDestroy()
        {
            _ = StopCameraAsync();
            if (_tex != null) Destroy(_tex);
        }

        // Invoked on the main thread by MLCamera.
        void OnFrame(MLCamera.CameraOutput output, MLCamera.ResultExtras extras, MLCamera.Metadata metadata)
        {
            if (output.Format != MLCamera.OutputFormat.RGBA_8888 || output.Planes == null || output.Planes.Length == 0) return;
            var plane = output.Planes[0];
            if (plane.Data == null) return;
            int w = (int)plane.Width, h = (int)plane.Height;
            int rowBytes = w * 4;
            int stride = plane.Stride >= rowBytes ? (int)plane.Stride : rowBytes;
            if (plane.Data.Length < stride * (h - 1) + rowBytes) return;

            if (_tex == null || _tex.width != w || _tex.height != h)
            {
                if (_tex != null) Destroy(_tex);
                _tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { name = "ML2 camera", wrapMode = TextureWrapMode.Clamp };
            }
            // Camera rows run top to bottom; Unity textures bottom to top. Flip while copying.
            NativeArray<byte> dst = _tex.GetRawTextureData<byte>();
            for (int y = 0; y < h; y++)
                NativeArray<byte>.Copy(plane.Data, y * stride, dst, (h - 1 - y) * rowBytes, rowBytes);
            _tex.Apply(false, false);

            var size = new Vector2Int(w, h);
            if (extras.Intrinsics.HasValue)
            {
                var i = extras.Intrinsics.Value;
                _intrinsics = new PinholeIntrinsics(i.FocalLength, i.PrincipalPoint, new Vector2Int((int)i.Width, (int)i.Height)).ScaledTo(size);
                _hasIntrinsics = true;
            }
            else if (!_hasIntrinsics || _intrinsics.Size != size)
            {
                _intrinsics = PinholeIntrinsics.FromHorizontalFov(size, fallbackHorizontalFov);
            }

            _frame.CameraPose = CameraPose(extras);
            _frame.Texture = _tex;
            _frame.CaptureTime = Time.realtimeSinceStartupAsDouble - captureLatency;
            _frame.FrameId = ++_frameId;
            _pending = true;
        }

        Pose CameraPose(MLCamera.ResultExtras extras)
        {
            var head = viewer != null ? new Pose(viewer.position, viewer.rotation) : Pose.identity;
            _sensorPoseOk = MLCVCamera.GetFramePose(extras.VCamTimestamp, out Matrix4x4 m).IsOk;
            if (!_sensorPoseOk) return _aligner.FromHead(head);

            var sensor = new Pose(m.GetPosition(), m.rotation);
            if (_stillFor > 0.25f) _aligner.AddSample(head, sensor);
            return _aligner.HasAlignment ? _aligner.ToWorld(sensor) : _aligner.FromHead(head);
        }

        void Update()
        {
            _new = _pending;
            _pending = false;

            if (viewer == null) return;
            float dt = Mathf.Max(Time.unscaledDeltaTime, 1e-4f);
            float degPerSec = Quaternion.Angle(_lastViewerRot, viewer.rotation) / dt;
            float mPerSec = (viewer.position - _lastViewerPos).magnitude / dt;
            _stillFor = degPerSec < stillDegPerSec && mPerSec < stillMetersPerSec ? _stillFor + dt : 0f;
            _lastViewerPos = viewer.position;
            _lastViewerRot = viewer.rotation;
        }

        public override CameraFrame GetFrame() => _frame;

        public override Ray ViewportPointToRay(Vector2 viewport, Pose cameraPose) =>
            _intrinsics.ViewportPointToRay(viewport, cameraPose);
    }
}
