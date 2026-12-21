using System.Collections.Generic;
using UnityEngine;

namespace HumanXR
{
    /// <summary>
    /// A floating button above every detected person. Pointing at one and pulling the trigger (or clicking
    /// in the Editor) chooses who the anatomy is shown on; the chosen person's button turns into "Hide".
    /// Buttons keep a constant apparent size and always face the viewer.
    /// </summary>
    public class PersonButtons : MonoBehaviour
    {
        [SerializeField] Material material;
        [Tooltip("Button diameter as a fraction of its distance (angular size).")]
        [SerializeField] float angularSize = 0.07f;
        [SerializeField] Color idleColor = new(0.25f, 0.65f, 1f, 0.85f);
        [SerializeField] Color hoverColor = new(1f, 0.85f, 0.25f, 0.95f);
        [SerializeField] Color selectedColor = new(0.3f, 0.95f, 0.5f, 0.9f);

        class ButtonView
        {
            public GameObject Root;
            public Renderer Disc, Ring, Arrow;
            public TextMesh Label, Icon;
            public int PersonId;
            public Vector3 Pos;
            public float Scale, Pop;
            public bool Fresh;
        }

        readonly List<ButtonView> _buttons = new();
        MaterialPropertyBlock _mpb;
        Mesh _disc, _ring, _arrow;
        int _hoverId = -1;
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        public bool Visible { get; set; } = true;

        void Awake()
        {
            _mpb = new MaterialPropertyBlock();
            _disc = Disc(0f, 0.5f, 40);
            _ring = Disc(0.5f, 0.56f, 40);
            _arrow = Arrow();
        }

        /// <summary>Person under the ray, or -1. Also remembered as the hovered button.</summary>
        public int Pick(Ray ray)
        {
            _hoverId = -1;
            if (!Visible) return -1;
            float best = float.MaxValue;
            foreach (var b in _buttons)
            {
                if (!b.Root.activeSelf) continue;
                Vector3 rel = b.Pos - ray.origin;
                float t = Vector3.Dot(rel, ray.direction);
                if (t < 0.1f) continue;
                float perp = (rel - ray.direction * t).magnitude;
                if (perp < b.Scale * 0.65f && t < best) { best = t; _hoverId = b.PersonId; }
            }
            return _hoverId;
        }

        public bool TryGetButtonPosition(int personId, out Vector3 pos)
        {
            foreach (var b in _buttons) if (b.PersonId == personId && b.Root.activeSelf) { pos = b.Pos; return true; }
            pos = default; return false;
        }

        public void Sync(IReadOnlyList<TrackedPerson> people, int selectedId, Transform viewer)
        {
            foreach (var b in _buttons) b.Fresh = false;
            if (Visible)
            {
                foreach (var p in people)
                {
                    if (!p.HasAnchor || p.Hits < 3) continue;     // ignore one-frame false detections
                    var b = Get(p.Id);
                    b.Fresh = true;
                    bool isNew = !b.Root.activeSelf;
                    b.Root.SetActive(true);
                    b.Pos = isNew ? p.Anchor : Vector3.Lerp(b.Pos, p.Anchor, 1f - Mathf.Exp(-12f * Time.deltaTime));
                    if (isNew) b.Pop = 0f;
                }
            }

            foreach (var b in _buttons)
            {
                if (!b.Fresh) { b.Root.SetActive(false); continue; }
                bool selected = b.PersonId == selectedId;
                bool hover = b.PersonId == _hoverId;
                float dist = viewer != null ? Vector3.Distance(viewer.position, b.Pos) : 2f;
                b.Pop = Mathf.MoveTowards(b.Pop, 1f, Time.deltaTime * 4f);
                float pop = Mathf.SmoothStep(0f, 1f, b.Pop);
                b.Scale = Mathf.Max(0.05f, dist * angularSize) * (hover ? 1.15f : 1f) * (selected ? 0.8f : 1f) * pop;
                var t = b.Root.transform;
                t.position = b.Pos;
                if (viewer != null) t.rotation = Quaternion.LookRotation(b.Pos - viewer.position, Vector3.up);
                t.localScale = Vector3.one * Mathf.Max(1e-3f, b.Scale);

                var c = hover ? hoverColor : selected ? selectedColor : idleColor;
                Paint(b.Disc, new Color(c.r * 0.35f, c.g * 0.35f, c.b * 0.35f, 0.75f));
                Paint(b.Ring, c);
                Paint(b.Arrow, c);
                b.Icon.text = selected ? "×" : "+";
                b.Icon.color = c;
                b.Label.text = selected ? $"Person {b.PersonId}\n<size=44>tap to hide</size>" : $"Person {b.PersonId}\n<size=44>{(hover ? "tap to show anatomy" : "show anatomy")}</size>";
                b.Label.color = hover ? hoverColor : Color.white;
            }
        }

        void Paint(Renderer r, Color c)
        {
            r.GetPropertyBlock(_mpb);
            _mpb.SetColor(BaseColorId, c);
            r.SetPropertyBlock(_mpb);
        }

        ButtonView Get(int personId)
        {
            foreach (var b in _buttons) if (b.PersonId == personId) return b;
            foreach (var b in _buttons) if (!b.Root.activeSelf && !b.Fresh) { b.PersonId = personId; return b; }
            var v = new ButtonView { PersonId = personId };
            v.Root = new GameObject("PersonButton");
            v.Root.transform.SetParent(transform, false);
            v.Disc = Part(v.Root.transform, "Disc", _disc, Vector3.zero);
            v.Ring = Part(v.Root.transform, "Ring", _ring, new Vector3(0, 0, -0.002f));
            v.Arrow = Part(v.Root.transform, "Arrow", _arrow, new Vector3(0, -0.62f, 0));
            v.Icon = Labels.Create("Icon", v.Root.transform, 0.09f, TextAnchor.MiddleCenter);
            v.Icon.transform.localPosition = new Vector3(0, 0.02f, -0.004f);
            v.Label = Labels.Create("Label", v.Root.transform, 0.035f, TextAnchor.LowerCenter);
            v.Label.transform.localPosition = new Vector3(0, 0.62f, 0);
            v.Root.SetActive(false);
            _buttons.Add(v);
            return v;
        }

        Renderer Part(Transform parent, string name, Mesh mesh, Vector3 local)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = local;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            return r;
        }

        static Mesh Disc(float inner, float outer, int seg)
        {
            var v = new List<Vector3>(); var tri = new List<int>();
            for (int i = 0; i <= seg; i++)
            {
                float a = i * Mathf.PI * 2f / seg;
                var d = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0);
                v.Add(d * inner); v.Add(d * outer);
                if (i == seg) break;
                int k = i * 2;
                tri.AddRange(new[] { k, k + 1, k + 3, k, k + 3, k + 2 });
            }
            var m = new Mesh { name = "ButtonDisc" };
            m.SetVertices(v); m.SetTriangles(tri, 0); m.RecalculateBounds();
            return m;
        }

        static Mesh Arrow()
        {
            var m = new Mesh { name = "ButtonArrow" };
            m.SetVertices(new List<Vector3> { new(-0.14f, 0.05f, 0), new(0.14f, 0.05f, 0), new(0, -0.14f, 0) });
            m.SetTriangles(new[] { 0, 2, 1 }, 0);
            m.RecalculateBounds();
            return m;
        }
    }
}
