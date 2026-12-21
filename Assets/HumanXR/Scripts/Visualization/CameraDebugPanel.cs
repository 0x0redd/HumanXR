using UnityEngine;

namespace HumanXR
{
    /// <summary>
    /// Floating panel showing the camera image with detected boxes/keypoints drawn on top (Phase 2 debugging).
    /// Use it to verify orientation: keypoints must sit on the person in the image. If they are upside-down,
    /// toggle "Flip Source Vertically" on the PoseEstimator.
    /// </summary>
    public class CameraDebugPanel : MonoBehaviour
    {
        [SerializeField] FrameSource source;
        [SerializeField] Renderer imageQuad;
        [SerializeField] Material markerMaterial;
        [SerializeField] float panelHeight = 0.3f;

        Transform[] _markers;
        Transform[] _boxCorners;
        Renderer[] _markerRenderers;
        MaterialPropertyBlock _mpb, _markerMpb;
        const float MarkerSize = 0.008f;
        static readonly int ColorId = Shader.PropertyToID("_BaseColor");
        static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");

        public void SetSource(FrameSource s) => source = s;

        void Awake()
        {
            _mpb = new MaterialPropertyBlock();
            _markerMpb = new MaterialPropertyBlock();
            _markers = new Transform[Coco.Count];
            _markerRenderers = new Renderer[Coco.Count];
            for (int k = 0; k < Coco.Count; k++)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
                Destroy(go.GetComponent<Collider>());
                go.transform.SetParent(imageQuad.transform, false);
                _markerRenderers[k] = go.GetComponent<Renderer>();
                _markerRenderers[k].sharedMaterial = markerMaterial;
                _markers[k] = go.transform;
            }
            _boxCorners = new Transform[4];
            for (int i = 0; i < 4; i++)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
                Destroy(go.GetComponent<Collider>());
                go.transform.SetParent(imageQuad.transform, false);
                go.GetComponent<Renderer>().sharedMaterial = markerMaterial;
                _boxCorners[i] = go.transform;
            }
        }

        void LateUpdate()
        {
            if (source == null || !source.IsReady) return;
            var tex = source.GetFrame().Texture;
            if (tex == null) return;
            var res = source.Resolution;
            imageQuad.transform.localScale = new Vector3(panelHeight * res.x / Mathf.Max(1, res.y), panelHeight, 1);
            imageQuad.GetPropertyBlock(_mpb);
            _mpb.SetTexture(BaseMapId, tex);
            _mpb.SetColor(ColorId, Color.white);
            imageQuad.SetPropertyBlock(_mpb);
        }

        public void Show(PersonDetection target, bool tracked)
        {
            for (int k = 0; k < Coco.Count; k++)
            {
                bool on = tracked && target.Confidence[k] > 0.3f;
                _markers[k].gameObject.SetActive(on);
                if (!on) continue;
                // Quad local space is -0.5..0.5; viewport is 0..1 bottom-left.
                _markers[k].localPosition = new Vector3(target.Keypoints[k].x - 0.5f, target.Keypoints[k].y - 0.5f, -0.002f);
                // Parent quad is scaled (w, h); undo it so markers stay square at MarkerSize metres.
                var ps = imageQuad.transform.localScale;
                _markers[k].localScale = new Vector3(MarkerSize / ps.x, MarkerSize / ps.y, 1);
                _markerMpb.SetColor(ColorId, Color.Lerp(Color.red, Color.green, target.Confidence[k]));
                _markerRenderers[k].SetPropertyBlock(_markerMpb);
            }
            // Box as four thin edges.
            var b = target.Box;
            SetEdge(0, tracked, new Vector2(b.center.x, b.yMin), new Vector2(b.width, 0.004f));
            SetEdge(1, tracked, new Vector2(b.center.x, b.yMax), new Vector2(b.width, 0.004f));
            SetEdge(2, tracked, new Vector2(b.xMin, b.center.y), new Vector2(0.004f, b.height));
            SetEdge(3, tracked, new Vector2(b.xMax, b.center.y), new Vector2(0.004f, b.height));
        }

        void SetEdge(int i, bool on, Vector2 center, Vector2 size)
        {
            _boxCorners[i].gameObject.SetActive(on);
            _boxCorners[i].localPosition = new Vector3(center.x - 0.5f, center.y - 0.5f, -0.001f);
            _boxCorners[i].localScale = new Vector3(size.x, size.y, 1);
        }
    }
}
