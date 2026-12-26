using UnityEngine;
using UnityEngine.UI;

namespace HumanXR
{
    /// <summary>
    /// World-space name card over the selected BodyParts3D structure: name, system and FMA id, and a
    /// short description, joined to the part by a thin line. It turns to face the viewer.
    /// </summary>
    public class PartLabel : MonoBehaviour
    {
        const float PixelsToMetres = 0.0005f;   // 640 px wide card = 0.32 m
        const float Lift = 0.16f;               // card bottom this far above the top of the part

        Canvas _canvas;
        Image _accent;
        Text _name, _meta, _info;
        LineRenderer _stalk;
        Renderer _target;
        Bounds? _area;
        float _hideAt;
        Camera _viewer;

        public static PartLabel Create(Transform parent)
        {
            var go = new GameObject("Part Label");
            go.transform.SetParent(parent, false);
            var label = go.AddComponent<PartLabel>();
            label.Build();
            label.Hide();
            return label;
        }

        public void Show(Renderer target, Camera viewer, string title, string meta, string info, Color accent)
        {
            _target = target;
            _area = null;
            _hideAt = 0f;
            _viewer = viewer;
            _name.text = title;
            _meta.text = meta;
            _info.text = info;
            _accent.color = accent;
            _stalk.startColor = _stalk.endColor = accent;
            gameObject.SetActive(true);
            if (target != null) LateUpdate();
        }

        /// <summary>Card over a fixed region (e.g. the whole body) that hides itself after <paramref name="seconds"/>.</summary>
        public void ShowOver(Bounds area, Camera viewer, string title, string meta, string info, Color accent, float seconds)
        {
            Show(null, viewer, title, meta, info, accent);
            _area = area;
            _hideAt = seconds > 0f ? Time.time + seconds : 0f;
            gameObject.SetActive(true);
            LateUpdate();
        }

        public void Hide()
        {
            _target = null;
            _area = null;
            gameObject.SetActive(false);
        }

        void LateUpdate()
        {
            if ((_target == null && !_area.HasValue) || (_hideAt > 0f && Time.time >= _hideAt)) { Hide(); return; }
            var b = _target != null ? _target.bounds : _area.Value;
            Vector3 top = new Vector3(b.center.x, b.max.y, b.center.z);
            Vector3 cardBottom = top + Vector3.up * Lift;
            float cardHeight = ((RectTransform)_canvas.transform).sizeDelta.y * PixelsToMetres;
            transform.position = cardBottom + Vector3.up * (cardHeight * 0.5f);

            if (_viewer == null) _viewer = Camera.main;
            if (_viewer != null)
            {
                Vector3 away = transform.position - _viewer.transform.position;
                if (away.sqrMagnitude > 1e-4f) transform.rotation = Quaternion.LookRotation(away, Vector3.up);
            }
            _stalk.SetPosition(0, top);
            _stalk.SetPosition(1, cardBottom);
        }

        void Build()
        {
            var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            var canvasGo = new GameObject("Card", typeof(RectTransform));
            canvasGo.transform.SetParent(transform, false);
            _canvas = canvasGo.AddComponent<Canvas>();
            _canvas.renderMode = RenderMode.WorldSpace;
            _canvas.sortingOrder = 20;
            var rect = (RectTransform)canvasGo.transform;
            rect.sizeDelta = new Vector2(640f, 250f);
            rect.localScale = Vector3.one * PixelsToMetres;

            var bg = NewChild<Image>(canvasGo.transform, "Background");
            Stretch(bg.rectTransform, Vector2.zero, Vector2.zero);
            bg.color = new Color(0.04f, 0.07f, 0.09f, 0.93f);
            bg.raycastTarget = false;

            _accent = NewChild<Image>(canvasGo.transform, "Accent");
            var ar = _accent.rectTransform;
            ar.anchorMin = new Vector2(0f, 0f); ar.anchorMax = new Vector2(0f, 1f);
            ar.pivot = new Vector2(0f, 0.5f); ar.sizeDelta = new Vector2(10f, 0f); ar.anchoredPosition = Vector2.zero;
            _accent.raycastTarget = false;

            _name = NewText(canvasGo.transform, "Name", font, 40, FontStyle.Bold, new Color(0.97f, 0.98f, 0.96f));
            Place(_name.rectTransform, 24f, 18f, 56f);
            _meta = NewText(canvasGo.transform, "Meta", font, 24, FontStyle.Normal, new Color(0.62f, 0.86f, 0.80f));
            Place(_meta.rectTransform, 24f, 76f, 32f);
            _info = NewText(canvasGo.transform, "Info", font, 24, FontStyle.Normal, new Color(0.86f, 0.89f, 0.88f));
            Place(_info.rectTransform, 24f, 114f, 120f);
            _info.verticalOverflow = VerticalWrapMode.Truncate;

            _stalk = gameObject.AddComponent<LineRenderer>();
            _stalk.positionCount = 2;
            _stalk.useWorldSpace = true;
            _stalk.startWidth = _stalk.endWidth = 0.004f;
            _stalk.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _stalk.receiveShadows = false;
            var shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default");
            _stalk.sharedMaterial = new Material(shader) { color = Color.white };
        }

        static T NewChild<T>(Transform parent, string name) where T : Component
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return go.AddComponent<T>();
        }

        static Text NewText(Transform parent, string name, Font font, int size, FontStyle style, Color color)
        {
            var t = NewChild<Text>(parent, name);
            t.font = font;
            t.fontSize = size;
            t.fontStyle = style;
            t.color = color;
            t.alignment = TextAnchor.UpperLeft;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Truncate;
            t.supportRichText = false;
            t.raycastTarget = false;
            return t;
        }

        static void Stretch(RectTransform r, Vector2 min, Vector2 max)
        {
            r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one;
            r.offsetMin = min; r.offsetMax = max;
        }

        static void Place(RectTransform r, float left, float top, float height)
        {
            r.anchorMin = new Vector2(0f, 1f); r.anchorMax = new Vector2(1f, 1f);
            r.pivot = new Vector2(0.5f, 1f);
            r.offsetMin = new Vector2(left, -top - height);
            r.offsetMax = new Vector2(-20f, -top);
        }
    }
}
