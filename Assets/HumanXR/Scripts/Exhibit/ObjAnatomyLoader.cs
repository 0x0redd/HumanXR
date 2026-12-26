using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace HumanXR
{
    /// <summary>
    /// Builds one GameObject per BodyParts3D OBJ object so each source mesh id stays selectable.
    /// Unity's OBJ importer merges these files, so the exhibit reads the source objects directly.
    /// </summary>
    public static class ObjAnatomyLoader
    {
        static readonly string[] Systems =
        {
            "skeletal", "muscular", "cardiac", "sensory", "arterial", "venous", "nervous",
            "respiratory", "digestive", "urinary", "lymphatic", "endocrine", "reproductive",
            "integumentary", "connective"
        };

        public static int Load(Transform root, BodyPartsCatalog catalog)
        {
            string dir = Path.Combine(Application.dataPath, "HumanXR/Art/BodyParts3D");
            int created = 0;
            foreach (var system in Systems)
            {
                string path = Path.Combine(dir, system + ".obj");
                if (!File.Exists(path))
                {
                    Debug.LogError("[HumanXR] Missing anatomy OBJ: " + path);
                    continue;
                }
                created += LoadFile(path, root, catalog, system);
            }
            return created;
        }

        static int LoadFile(string path, Transform root, BodyPartsCatalog catalog, string system)
        {
            var positions = new List<Vector3>(4096);
            var normals = new List<Vector3>(4096);
            var objects = new List<PartBuild>();
            PartBuild current = null;

            foreach (var raw in File.ReadLines(path))
            {
                if (raw.Length < 2) continue;
                if (raw[0] == 'o' && raw[1] == ' ')
                {
                    current = new PartBuild { Name = raw.Substring(2).Trim() };
                    objects.Add(current);
                }
                else if (raw[0] == 'v' && raw[1] == ' ')
                {
                    // Source: body's right at -X; Unity needs it at +X.
                    var v = ParseVec(raw); v.x = -v.x;
                    positions.Add(v);
                }
                else if (raw.StartsWith("vn "))
                {
                    var n = ParseVec(raw); n.x = -n.x;
                    normals.Add(n);
                }
                else if (raw[0] == 'f' && raw[1] == ' ' && current != null)
                {
                    ParseFace(raw, current);
                }
            }

            var systemInfo = catalog != null ? catalog.FindSystem(system) : null;
            Color color = Color.white;
            if (systemInfo != null) ColorUtility.TryParseHtmlString(systemInfo.colorHex, out color);
            if (system == "integumentary") color.a = 0.12f;
            var material = MakeMaterial(system, color);

            int made = 0;
            foreach (var part in objects)
            {
                if (part.Faces.Count == 0) continue;
                var mesh = BuildMesh(part, positions, normals);
                var go = new GameObject(part.Name);
                go.transform.SetParent(root, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = go.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                var col = go.AddComponent<MeshCollider>();
                col.sharedMesh = mesh;
                made++;
            }
            return made;
        }

        static Mesh BuildMesh(PartBuild part, List<Vector3> positions, List<Vector3> normals)
        {
            var remap = new Dictionary<long, int>();
            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var tris = new List<int>(part.Faces.Count);
            foreach (var face in part.Faces)
            {
                long key = ((long)face.v << 32) ^ (uint)face.n;
                if (!remap.TryGetValue(key, out int index))
                {
                    index = verts.Count;
                    remap[key] = index;
                    verts.Add(positions[face.v]);
                    norms.Add(face.n >= 0 && face.n < normals.Count ? normals[face.n] : Vector3.up);
                }
                tris.Add(index);
            }
            var mesh = new Mesh { name = part.Name };
            if (verts.Count > 65535) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            // X was mirrored: swap two corners of every triangle to keep the faces pointing out.
            for (int i = 0; i + 2 < tris.Count; i += 3) (tris[i + 1], tris[i + 2]) = (tris[i + 2], tris[i + 1]);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        public static Material MakeMaterial(string system, Color color)
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            var mat = new Material(shader) { name = "BodyParts3D " + system, color = color };
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
            if (system == "integumentary")
            {
                mat.SetFloat("_Surface", 1f);
                mat.SetFloat("_Blend", 0f);
                mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                mat.SetFloat("_ZWrite", 0f);
                mat.SetOverrideTag("RenderType", "Transparent");
                mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                mat.DisableKeyword("_ALPHATEST_ON");
                mat.renderQueue = 3000;
                if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
            }
            return mat;
        }

        static Vector3 ParseVec(string line)
        {
            var bits = line.Split((char[])null, System.StringSplitOptions.RemoveEmptyEntries);
            return new Vector3(Parse(bits[1]), Parse(bits[2]), Parse(bits[3]));
        }

        static float Parse(string s) => float.Parse(s, CultureInfo.InvariantCulture);

        static void ParseFace(string line, PartBuild part)
        {
            var bits = line.Split((char[])null, System.StringSplitOptions.RemoveEmptyEntries);
            if (bits.Length < 4) return;
            var corners = new Corner[bits.Length - 1];
            for (int i = 1; i < bits.Length; i++) corners[i - 1] = ParseCorner(bits[i]);
            for (int i = 1; i < corners.Length - 1; i++)
            {
                part.Faces.Add(corners[0]);
                part.Faces.Add(corners[i]);
                part.Faces.Add(corners[i + 1]);
            }
        }

        static Corner ParseCorner(string token)
        {
            var bits = token.Split('/');
            int v = int.Parse(bits[0], CultureInfo.InvariantCulture) - 1;
            int n = -1;
            if (bits.Length >= 3 && bits[2].Length > 0) n = int.Parse(bits[2], CultureInfo.InvariantCulture) - 1;
            return new Corner { v = v, n = n };
        }

        class PartBuild
        {
            public string Name;
            public readonly List<Corner> Faces = new();
        }

        struct Corner
        {
            public int v;
            public int n;
        }
    }
}
