using System.Collections.Generic;
using UnityEngine;

namespace HumanXR
{
    /// <summary>
    /// Covers the external genitals with a soft, skin-coloured blur: a feathered disc that always faces
    /// the viewer and sits on the viewer's side of the genitals, so it hides them from any angle.
    /// Sized and placed from the genital meshes' bounds.
    /// </summary>
    public class ModestyBlur : MonoBehaviour
    {
        const int TextureSize = 128;
        const float Padding = 1.35f;   // disc radius relative to the genitals' bounding radius

        Bounds _area;
        Camera _viewer;
        MeshRenderer _renderer;
        Texture2D _texture;
        Material _material;

        /// <summary>True for the structures the blur covers (names from the BodyParts3D catalog).</summary>
        public static bool IsCovered(string partName)
        {
            if (string.IsNullOrEmpty(partName)) return false;
            string n = partName.ToLowerInvariant();
            // "testis" does not match the long testicular vessels that run up into the abdomen.
            return n.Contains("penis") || n.Contains("testis") || n.Contains("epididymis") || n.Contains("scrot") || n == "pubic hair";
        }

        /// <summary>Union of the world bounds of the covered parts; false when none is found.</summary>
        public static bool TryGetArea(IEnumerable<BodyPartMarker> markers, out Bounds area)
        {
            area = default;
            bool any = false;
            foreach (var m in markers)
            {
                if (m == null || !IsCovered(m.PartName)) continue;
                var r = m.GetComponent<Renderer>();
                if (r == null) continue;
                if (!any) { area = r.bounds; any = true; }
                else area.Encapsulate(r.bounds);
            }
            return any;
        }

        public static ModestyBlur Create(Transform parent, Material template, Bounds area, Color skin, Camera viewer)
        {
            var go = new GameObject("Modesty Blur");
            go.transform.SetParent(parent, false);
            var blur = go.AddComponent<ModestyBlur>();
            blur.Build(template, area, skin, viewer);
            return blur;
        }

        public void SetViewer(Camera viewer) { if (viewer != null) _viewer = viewer; }

        public void SetVisible(bool visible) { if (_renderer != null) _renderer.enabled = visible; }

        void Build(Material template, Bounds area, Color skin, Camera viewer)
        {
            _area = area;
            _viewer = viewer;
            _texture = MakeTexture(skin);
            _material = new Material(template) { name = "Modesty Blur (instance)" };
            if (_material.HasProperty("_BaseMap")) _material.SetTexture("_BaseMap", _texture);
            _material.mainTexture = _texture;
            if (_material.HasProperty("_BaseColor")) _material.SetColor("_BaseColor", Color.white);

            gameObject.AddComponent<MeshFilter>().sharedMesh = MakeQuad();
            _renderer = gameObject.AddComponent<MeshRenderer>();
            _renderer.sharedMaterial = _material;
            _renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _renderer.receiveShadows = false;
            _renderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            _renderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            LateUpdate();
        }

        void LateUpdate()
        {
            if (_viewer == null) _viewer = Camera.main;
            float radius = _area.extents.magnitude;
            Vector3 centre = _area.center;
            Vector3 eye = _viewer != null ? _viewer.transform.position : centre + Vector3.up;
            Vector3 toEye = eye - centre;
            float dist = toEye.magnitude;
            Vector3 dir = dist > 1e-4f ? toEye / dist : Vector3.up;
            // In front of the genitals as seen from the eye, but never past the eye itself.
            float offset = Mathf.Min(radius, Mathf.Max(0f, dist - 0.05f));
            transform.position = centre + dir * offset;
            transform.rotation = Quaternion.LookRotation(-dir, Mathf.Abs(dir.y) > 0.95f ? Vector3.forward : Vector3.up);
            transform.localScale = Vector3.one * (2f * radius * Padding);
            if (transform.parent != null)
            {
                var ps = transform.parent.lossyScale;
                transform.localScale = new Vector3(transform.localScale.x / ps.x, transform.localScale.y / ps.y, transform.localScale.z / ps.z);
            }
        }

        void OnDestroy()
        {
            if (_texture != null) Destroy(_texture);
            if (_material != null) Destroy(_material);
        }

        static Mesh MakeQuad()
        {
            var mesh = new Mesh { name = "Modesty Blur Quad" };
            mesh.vertices = new[] { new Vector3(-0.5f, -0.5f, 0), new Vector3(0.5f, -0.5f, 0), new Vector3(0.5f, 0.5f, 0), new Vector3(-0.5f, 0.5f, 0) };
            mesh.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) };
            mesh.triangles = new[] { 0, 2, 1, 0, 3, 2 };   // faces -Z; the quad's +Z points away from the viewer
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>Feathered disc: solid in the middle, fading smoothly to the edge, with soft blotches like blurred skin.</summary>
        static Texture2D MakeTexture(Color skin)
        {
            var tex = new Texture2D(TextureSize, TextureSize, TextureFormat.RGBA32, false)
            {
                name = "Modesty Blur",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
            };
            var px = new Color32[TextureSize * TextureSize];
            Color shade = Color.Lerp(skin, new Color(0.55f, 0.42f, 0.38f), 0.25f);
            for (int y = 0; y < TextureSize; y++)
            for (int x = 0; x < TextureSize; x++)
            {
                float u = (x + 0.5f) / TextureSize * 2f - 1f, v = (y + 0.5f) / TextureSize * 2f - 1f;
                float r = Mathf.Sqrt(u * u + v * v);
                float alpha = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.45f, 1f, r));
                float blotch = Mathf.PerlinNoise(u * 2.2f + 3.1f, v * 2.2f + 7.7f);
                var c = Color.Lerp(skin, shade, blotch * 0.6f);
                c.a = alpha * 0.97f;
                px[y * TextureSize + x] = c;
            }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            return tex;
        }
    }
}
