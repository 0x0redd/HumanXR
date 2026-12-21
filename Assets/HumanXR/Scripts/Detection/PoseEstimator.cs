using System;
using Unity.InferenceEngine;
using UnityEngine;

namespace HumanXR
{
    /// <summary>
    /// Runs a YOLO-pose ONNX model with Unity Inference Engine on frames from a <see cref="FrameSource"/>.
    /// Inference is asynchronous: a new frame is only submitted once the previous result is read back,
    /// so the render loop never blocks on the GPU.
    /// </summary>
    public class PoseEstimator : MonoBehaviour
    {
        [SerializeField] FrameSource source;
        [Tooltip("YOLO-pose ONNX (COCO-17). See Tools~/export_pose_model.py")]
        [SerializeField] ModelAsset modelAsset;
        [SerializeField] BackendType backend = BackendType.GPUCompute;
        [Tooltip("Used only if the model's input is dynamic.")]
        [SerializeField] int fallbackInputSize = 320;
        [SerializeField, Range(0.05f, 0.95f)] float personScoreThreshold = 0.4f;
        [SerializeField, Range(1, 8)] int maxPeople = 4;
        [Tooltip("Flip if keypoints appear upside-down on the debug panel (texture orientation differs per source).")]
        [SerializeField] bool flipSourceVertically;
        [SerializeField] Shader letterboxShader;

        public event Action<PoseFrame> OnPoseFrame;
        public bool IsRunning => _worker != null;
        public string Status { get; private set; } = "no model";
        public int InputSize => _size;
        public RenderTexture ModelInputTexture => _inputRT;
        public void SetSource(FrameSource s) => source = s;

        Model _model;
        Worker _worker;
        Tensor<float> _input;
        RenderTexture _inputRT;
        Material _letterboxMat;
        int _size;
        bool _busy;
        readonly YoloPoseDecoder _decoder = new();
        readonly PoseFrame _result = new();
        static readonly int ScaleOffsetId = Shader.PropertyToID("_ScaleOffset");

        void Start()
        {
            if (modelAsset == null)
            {
                Status = "NO MODEL ASSIGNED - export one with Tools~/export_pose_model.py";
                Debug.LogWarning("[HumanXR] " + Status, this);
                return;
            }
            _model = ModelLoader.Load(modelAsset);
            var shape = _model.inputs[0].shape;
            _size = shape.IsStatic() ? shape.Get(3) : fallbackInputSize;
            if (shape.IsStatic() && shape.Get(2) != shape.Get(3))
                Debug.LogWarning($"[HumanXR] Model input is not square ({shape}); letterboxing assumes square input.");

            _worker = new Worker(_model, backend);
            _input = new Tensor<float>(new TensorShape(1, 3, _size, _size));
            _inputRT = new RenderTexture(_size, _size, 0, RenderTextureFormat.ARGB32) { name = "PoseModelInput" };
            if (letterboxShader == null) letterboxShader = Shader.Find("Hidden/HumanXR/Letterbox");
            _letterboxMat = new Material(letterboxShader);
            Status = $"model ready ({_size}px, {backend})";
        }

        void OnDestroy()
        {
            _worker?.Dispose();
            _input?.Dispose();
            if (_inputRT != null) _inputRT.Release();
            if (_letterboxMat != null) Destroy(_letterboxMat);
        }

        void Update()
        {
            if (_worker == null || _busy || source == null || !source.HasNewFrame) return;
            _ = RunAsync(source.GetFrame());
        }

        async Awaitable RunAsync(CameraFrame frame)
        {
            _busy = true;
            try
            {
                double t0 = Time.realtimeSinceStartupAsDouble;
                var tex = frame.Texture;
                var lb = new Letterbox(tex.width, tex.height, _size);
                var so = lb.ShaderScaleOffset;
                if (flipSourceVertically) { so.w = 1f - so.w; so.y = -so.y; } // srcV = 1 - (v*sy + oy)
                _letterboxMat.SetVector(ScaleOffsetId, so);
                Graphics.Blit(tex, _inputRT, _letterboxMat);

                TextureConverter.ToTensor(_inputRT, _input, new TextureTransform().SetCoordOrigin(CoordOrigin.TopLeft));
                _worker.Schedule(_input);

                var output = _worker.PeekOutput() as Tensor<float>;
                using var cpu = await output.ReadbackAndCloneAsync();
                if (this == null) return; // destroyed while awaiting

                _decoder.ScoreThreshold = personScoreThreshold;
                _decoder.MaxPeople = maxPeople;
                _decoder.Decode(cpu.AsReadOnlyNativeArray(), cpu.shape[1], cpu.shape[2], lb, _result.People);

                if (flipSourceVertically)
                    foreach (var p in _result.People)
                    {
                        for (int k = 0; k < Coco.Count; k++) p.Keypoints[k].y = 1f - p.Keypoints[k].y;
                        p.Box = new Rect(p.Box.x, 1f - p.Box.yMax, p.Box.width, p.Box.height);
                    }

                _result.Frame = frame;
                _result.InferenceMs = (float)((Time.realtimeSinceStartupAsDouble - t0) * 1000.0);
                OnPoseFrame?.Invoke(_result);
            }
            catch (Exception e)
            {
                Status = "inference error: " + e.Message;
                Debug.LogException(e, this);
            }
            finally { _busy = false; }
        }
    }
}
