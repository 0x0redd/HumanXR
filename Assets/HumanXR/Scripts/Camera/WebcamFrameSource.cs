using UnityEngine;

namespace HumanXR
{
    /// <summary>
    /// Editor/desktop test source: a PC webcam treated as a pinhole camera rigidly attached to
    /// <see cref="cameraAnchor"/> (defaults to Camera.main). Lets you develop the whole pipeline
    /// without building to the headset. Intrinsics are approximated from a horizontal FOV.
    /// </summary>
    public class WebcamFrameSource : FrameSource
    {
        [Tooltip("Leave empty for the first available webcam.")]
        [SerializeField] string deviceName = "";
        [SerializeField] Vector2Int requestedResolution = new(1280, 720);
        [Tooltip("Typical laptop webcams are 60-78 degrees horizontally.")]
        [SerializeField, Range(30, 120)] float horizontalFov = 65f;
        [SerializeField] Transform cameraAnchor;
        [Tooltip("Mirror horizontally (most webcams deliver a non-mirrored image; leave off).")]
        [SerializeField] bool mirror;

        WebCamTexture _tex;
        CameraFrame _frame;
        bool _new;
        int _frameId;

        public override bool IsReady => _tex != null && _tex.isPlaying && _tex.width > 16;
        public override bool HasNewFrame => _new;
        public override Vector2Int Resolution => IsReady ? new Vector2Int(_tex.width, _tex.height) : Vector2Int.zero;
        public override string Status => WebCamTexture.devices.Length == 0 ? "no webcam found"
            : IsReady ? $"webcam {_tex.width}x{_tex.height}" : "starting webcam";

        void OnEnable()
        {
            if (WebCamTexture.devices.Length == 0) return;
            string dev = string.IsNullOrEmpty(deviceName) ? WebCamTexture.devices[0].name : deviceName;
            _tex = new WebCamTexture(dev, requestedResolution.x, requestedResolution.y, 30);
            _tex.Play();
        }

        void OnDisable()
        {
            if (_tex != null) { _tex.Stop(); Destroy(_tex); _tex = null; }
        }

        void Update()
        {
            _new = IsReady && _tex.didUpdateThisFrame;
            if (!_new) return;
            var anchor = cameraAnchor != null ? cameraAnchor : (Camera.main != null ? Camera.main.transform : transform);
            _frame.Texture = _tex;
            _frame.CameraPose = new Pose(anchor.position, anchor.rotation);
            _frame.CaptureTime = Time.realtimeSinceStartupAsDouble;
            _frame.FrameId = ++_frameId;
        }

        public override CameraFrame GetFrame() => _frame;

        public override Ray ViewportPointToRay(Vector2 viewport, Pose cameraPose)
        {
            float aspect = (float)_tex.height / Mathf.Max(1, _tex.width);
            float tanH = Mathf.Tan(horizontalFov * 0.5f * Mathf.Deg2Rad);
            float x = (viewport.x * 2f - 1f) * tanH * (mirror ? -1f : 1f);
            float y = (viewport.y * 2f - 1f) * tanH * aspect;
            var dir = cameraPose.rotation * new Vector3(x, y, 1f).normalized;
            return new Ray(cameraPose.position, dir);
        }
    }
}
