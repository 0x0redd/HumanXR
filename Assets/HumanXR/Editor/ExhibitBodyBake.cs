using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace HumanXR.Editor
{
    /// <summary>
    /// Bakes the Quest-simplified BodyParts3D meshes (3d/bodyparts3d_quest, made by
    /// Tools~/decimate_bodyparts3d_quest.py) into mesh assets and a prefab, and lays the body on the
    /// exhibit bed. The runtime OBJ loader reads files from the project folder, which does not exist in
    /// a device build; the baked prefab ships inside the APK.
    /// </summary>
    public static class ExhibitBodyBake
    {
        const string SourceDir = "3d/bodyparts3d_quest";
        const string BakedDir = "Assets/HumanXR/Art/BodyParts3D/Baked";
        const string PrefabPath = BakedDir + "/BodyParts3D_Body.prefab";
        const string HighlightPath = BakedDir + "/BodyParts3D_Highlight.mat";
        const string ModestyPath = BakedDir + "/BodyParts3D_ModestyBlur.mat";
        const string CatalogPath = "Assets/HumanXR/Art/BodyParts3D/anatomy-catalog.json";
        const string ScenePath = "Assets/HumanXR/Scenes/BodyParts3D.unity";

        static readonly string[] Systems =
        {
            "skeletal", "muscular", "cardiac", "sensory", "arterial", "venous", "nervous",
            "respiratory", "digestive", "urinary", "lymphatic", "endocrine", "reproductive",
            "integumentary", "connective"
        };

        [MenuItem("HumanXR/Exhibit/Bake BodyParts3D Body For Quest", priority = 20)]
        static void BakeMenu() => Bake(true);

        [MenuItem("HumanXR/Exhibit/Lay Body On Bed", priority = 21)]
        static void PlaceMenu()
        {
            var exhibit = Object.FindFirstObjectByType<BodyPartsExhibit>();
            if (exhibit == null) { Debug.LogError("[HumanXR] Open the BodyParts3D scene first."); return; }
            PlaceOnBed(AnatomyRoot(exhibit));
            EditorSceneManager.MarkSceneDirty(exhibit.gameObject.scene);
        }

        [MenuItem("HumanXR/Exhibit/Add Genital Blur", priority = 22)]
        static void ModestyMenu()
        {
            var scene = EditorSceneManager.GetActiveScene();
            if (scene.path != ScenePath)
            {
                if (scene.isDirty) { Fail("Save the open scene first, then run Add Genital Blur again."); return; }
                scene = EditorSceneManager.OpenScene(ScenePath);
            }
            var exhibit = Object.FindFirstObjectByType<BodyPartsExhibit>();
            if (exhibit == null) { Fail("No BodyPartsExhibit in " + ScenePath); return; }
            AssignModesty(exhibit);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log("[HumanXR] Genital blur material assigned to the exhibit and the scene saved.");
        }

        static void AssignModesty(BodyPartsExhibit exhibit)
        {
            var so = new SerializedObject(exhibit);
            var prop = so.FindProperty("modestyMaterial");
            if (prop != null) prop.objectReferenceValue = SaveModestyMaterial();
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>URP Unlit, transparent, both sides, drawn after the see-through skin.</summary>
        static Material SaveModestyMaterial()
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(ModestyPath);
            bool create = mat == null;
            if (create) mat = new Material(Shader.Find("Universal Render Pipeline/Unlit")) { name = "BodyParts3D Modesty Blur" };
            mat.SetFloat("_Surface", 1f);
            mat.SetFloat("_Blend", 0f);
            mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            mat.SetFloat("_ZWrite", 0f);
            mat.SetFloat("_Cull", 0f);
            mat.SetOverrideTag("RenderType", "Transparent");
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.DisableKeyword("_ALPHATEST_ON");
            mat.SetColor("_BaseColor", Color.white);
            mat.renderQueue = 3100;
            if (create) AssetDatabase.CreateAsset(mat, ModestyPath);
            EditorUtility.SetDirty(mat);
            AssetDatabase.SaveAssets();
            return mat;
        }

        /// <summary>Builds the assets and prefab, puts the prefab in the exhibit scene on the bed, saves the scene.</summary>
        public static string Bake(bool saveScene)
        {
            if (!Directory.Exists(SourceDir))
                return Fail($"{SourceDir} is missing: run Tools~/decimate_bodyparts3d_quest.py first.");
            var catalogAsset = AssetDatabase.LoadAssetAtPath<TextAsset>(CatalogPath);
            var catalog = BodyPartsCatalog.Load(catalogAsset);
            if (catalog == null) return Fail("Couldn't read " + CatalogPath);

            Directory.CreateDirectory(BakedDir);
            var root = new GameObject("BodyParts3D Body");
            int parts = 0, tris = 0;
            try
            {
                foreach (var system in Systems)
                {
                    string src = Path.Combine(SourceDir, system + ".obj");
                    if (!File.Exists(src)) { Debug.LogWarning("[HumanXR] Missing " + src); continue; }
                    var group = new GameObject(system);
                    group.transform.SetParent(root.transform, false);

                    var sys = catalog.FindSystem(system);
                    var material = SaveMaterial(system, sys);
                    var meshes = ReadMeshes(src);
                    string meshAssetPath = $"{BakedDir}/{system}_meshes.asset";
                    AssetDatabase.DeleteAsset(meshAssetPath);
                    var holder = ScriptableObject.CreateInstance<BakedMeshSet>();
                    holder.name = system;
                    AssetDatabase.CreateAsset(holder, meshAssetPath);
                    foreach (var mesh in meshes)
                    {
                        AssetDatabase.AddObjectToAsset(mesh, holder);
                        var go = new GameObject(mesh.name);
                        go.transform.SetParent(group.transform, false);
                        go.AddComponent<MeshFilter>().sharedMesh = mesh;
                        var renderer = go.AddComponent<MeshRenderer>();
                        renderer.sharedMaterial = material;
                        renderer.shadowCastingMode = ShadowCastingMode.Off;
                        renderer.receiveShadows = false;
                        renderer.lightProbeUsage = LightProbeUsage.Off;
                        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
                        go.AddComponent<MeshCollider>().sharedMesh = mesh;
                        var record = catalog.FindByObjectName(mesh.name);
                        var marker = go.AddComponent<BodyPartMarker>();
                        marker.PartId = record != null ? record.id : mesh.name;
                        marker.PartName = record != null ? record.name : mesh.name;
                        marker.ConceptId = record != null ? record.conceptId : "";
                        marker.SystemId = system;
                        GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic);
                        parts++;
                        tris += mesh.triangles.Length / 3;
                    }
                }
                AssetDatabase.SaveAssets();
                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
            SaveHighlightMaterial();

            // Collision meshes are cooked at build time instead of at scene load on the headset.
            PlayerSettings.bakeCollisionMeshes = true;

            var scene = EditorSceneManager.GetActiveScene();
            if (scene.path != ScenePath)
            {
                if (scene.isDirty) return Fail("Save the open scene first, then run the bake again.");
                scene = EditorSceneManager.OpenScene(ScenePath);
            }
            var exhibit = Object.FindFirstObjectByType<BodyPartsExhibit>();
            if (exhibit == null) return Fail("No BodyPartsExhibit in " + ScenePath);
            var anatomyRoot = AnatomyRoot(exhibit);
            for (int i = anatomyRoot.childCount - 1; i >= 0; i--)
                Object.DestroyImmediate(anatomyRoot.GetChild(i).gameObject);
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath), anatomyRoot);
            instance.transform.localPosition = Vector3.zero;
            instance.transform.localRotation = Quaternion.identity;
            instance.transform.localScale = Vector3.one;

            var so = new SerializedObject(exhibit);
            var hl = so.FindProperty("highlightMaterial");
            if (hl != null) hl.objectReferenceValue = AssetDatabase.LoadAssetAtPath<Material>(HighlightPath);
            so.ApplyModifiedPropertiesWithoutUndo();
            AssignModesty(exhibit);

            string placed = PlaceOnBed(anatomyRoot);
            EditorSceneManager.MarkSceneDirty(scene);
            if (saveScene) EditorSceneManager.SaveScene(scene);
            string msg = $"[HumanXR] Baked {parts} BodyParts3D parts, {tris:N0} triangles. {placed}";
            Debug.Log(msg);
            return msg;
        }

        static Transform AnatomyRoot(BodyPartsExhibit exhibit)
        {
            var so = new SerializedObject(exhibit);
            var t = so.FindProperty("anatomyRoot").objectReferenceValue as Transform;
            return t != null ? t : exhibit.transform;
        }

        // ---------- meshes ----------

        static List<Mesh> ReadMeshes(string path)
        {
            var meshes = new List<Mesh>();
            var verts = new List<Vector3>();
            var tris = new List<int>();
            string name = null;
            int baseIndex = 1;

            void Flush()
            {
                if (name == null || tris.Count == 0) return;
                var mesh = new Mesh { name = name };
                if (verts.Count > 65535) mesh.indexFormat = IndexFormat.UInt32;
                mesh.SetVertices(verts);
                mesh.SetTriangles(tris, 0);
                mesh.RecalculateNormals();
                mesh.RecalculateBounds();
                mesh.Optimize();
                meshes.Add(mesh);
            }

            foreach (var line in File.ReadLines(path))
            {
                if (line.StartsWith("o "))
                {
                    Flush();
                    baseIndex += verts.Count;
                    verts.Clear();
                    tris.Clear();
                    name = line.Substring(2).Trim();
                }
                else if (line.StartsWith("v "))
                {
                    var p = line.Split(' ');
                    // Source: body's right at -X. Unity (left-handed) needs it at +X: mirror X.
                    verts.Add(new Vector3(-F(p[1]), F(p[2]), F(p[3])));
                }
                else if (line.StartsWith("f "))
                {
                    var p = line.Split(' ');
                    int a = int.Parse(p[1]) - baseIndex, b = int.Parse(p[2]) - baseIndex, c = int.Parse(p[3]) - baseIndex;
                    // Mirroring flips the winding: swap two corners to keep the faces pointing out.
                    tris.Add(a); tris.Add(c); tris.Add(b);
                }
            }
            Flush();
            return meshes;
        }

        static float F(string s) => float.Parse(s, CultureInfo.InvariantCulture);

        // ---------- materials ----------

        static Material SaveMaterial(string system, BodyPartSystem sys)
        {
            string path = $"{BakedDir}/BodyParts3D_{system}.mat";
            var color = sys != null && ColorUtility.TryParseHtmlString(sys.colorHex, out var c) ? c : new Color(0.8f, 0.75f, 0.7f);
            if (system == "integumentary") color.a = 0.28f;
            var mat = ObjAnatomyLoader.MakeMaterial(system, color);
            mat.SetFloat("_Smoothness", 0.35f);
            mat.enableInstancing = false;
            var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing != null) { existing.CopyPropertiesFromMaterial(mat); existing.shader = mat.shader; EditorUtility.SetDirty(existing); return existing; }
            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }

        static void SaveHighlightMaterial()
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(HighlightPath);
            bool create = mat == null;
            if (create) mat = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "BodyParts3D Highlight" };
            var glow = new Color(0.30f, 0.95f, 0.85f);
            mat.SetColor("_BaseColor", glow);
            mat.SetFloat("_Smoothness", 0.5f);
            mat.EnableKeyword("_EMISSION");
            mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            mat.SetColor("_EmissionColor", glow * 0.9f);
            if (create) AssetDatabase.CreateAsset(mat, HighlightPath);
            EditorUtility.SetDirty(mat);
            AssetDatabase.SaveAssets();
        }

        // ---------- placement ----------

        /// <summary>
        /// Lays the body on its back on the object named "Bed": head at the pillow end (the end whose
        /// surface is higher), back on the mattress, centred across the bed, head raised 2.5 degrees.
        /// </summary>
        public static string PlaceOnBed(Transform anatomyRoot)
        {
            var bed = GameObject.Find("Bed");
            if (bed == null) return "No object named Bed: body left where it was.";

            // Body size in its own frame (feet at Y=0, facing +Z).
            var local = LocalBounds(anatomyRoot);
            float height = local.max.y, back = local.min.z;

            var temp = new List<GameObject>();
            try
            {
                var bounds = new Bounds(bed.transform.position, Vector3.zero);
                foreach (var r in bed.GetComponentsInChildren<Renderer>())
                {
                    bounds.Encapsulate(r.bounds);
                    var mf = r.GetComponent<MeshFilter>();
                    if (mf == null || mf.sharedMesh == null) continue;
                    var go = new GameObject("BedProbe") { hideFlags = HideFlags.HideAndDontSave };
                    go.transform.SetPositionAndRotation(r.transform.position, r.transform.rotation);
                    go.transform.localScale = r.transform.lossyScale;
                    go.AddComponent<MeshCollider>().sharedMesh = mf.sharedMesh;
                    temp.Add(go);
                }
                Physics.SyncTransforms();

                Vector3 axis = bounds.size.x >= bounds.size.z ? Vector3.right : Vector3.forward;
                Vector3 across = Vector3.Cross(Vector3.up, axis);
                float halfLen = Vector3.Scale(bounds.extents, axis).magnitude;
                var samples = new List<(float t, float y)>();
                for (float t = -halfLen; t <= halfLen; t += 0.05f)
                {
                    var origin = bounds.center + axis * t + Vector3.up * (bounds.extents.y + 1f);
                    float best = float.NegativeInfinity;
                    foreach (var go in temp)
                        if (go.GetComponent<MeshCollider>().Raycast(new Ray(origin, Vector3.down), out var hit, 5f))
                            best = Mathf.Max(best, hit.point.y);
                    if (!float.IsNegativeInfinity(best)) samples.Add((t, best));
                }
                if (samples.Count < 10) return "Couldn't find the bed surface: body left where it was.";

                float tMin = samples.First().t, tMax = samples.Last().t, span = tMax - tMin;
                float EndMean(bool high) => samples.Where(s => high ? s.t > tMax - span * 0.25f : s.t < tMin + span * 0.25f).Average(s => s.y);
                bool headAtMax = EndMean(true) >= EndMean(false);
                Vector3 headward = headAtMax ? axis : -axis;
                float mattress = Median(samples.Where(s => Mathf.Abs(s.t - (tMin + tMax) * 0.5f) < span * 0.3f).Select(s => s.y));
                float headEndT = headAtMax ? tMax : tMin;

                const float tilt = 2.5f * Mathf.Deg2Rad;
                Vector3 dirY = (headward * Mathf.Cos(tilt) + Vector3.up * Mathf.Sin(tilt)).normalized; // body up -> towards the head end
                Vector3 dirZ = (Vector3.up * Mathf.Cos(tilt) - headward * Mathf.Sin(tilt)).normalized; // body front -> the ceiling
                var rotation = Quaternion.LookRotation(dirZ, dirY);

                Vector3 headTop = bounds.center + axis * headEndT - headward * 0.28f;
                Vector3 origin0 = headTop - dirY * height;
                // Centre across the bed.
                origin0 += across * Vector3.Dot(bounds.center - origin0, across);
                // Rest the back at the hips (0.53 of the height) on the mattress.
                Vector3 hipBack = origin0 + dirY * (height * 0.53f) + dirZ * back;
                origin0.y += mattress + 0.005f - hipBack.y;

                anatomyRoot.SetPositionAndRotation(origin0, rotation);
                anatomyRoot.localScale = Vector3.one;
                return $"Body on bed: head towards {(headAtMax ? "+" : "-")}{(axis == Vector3.right ? "X" : "Z")}, mattress {mattress:F2} m, root {origin0}.";
            }
            finally
            {
                foreach (var go in temp) Object.DestroyImmediate(go);
            }
        }

        static Bounds LocalBounds(Transform root)
        {
            var filters = root.GetComponentsInChildren<MeshFilter>(true);
            if (filters.Length == 0) return new Bounds(new Vector3(0, 0.86f, 0), new Vector3(0.65f, 1.72f, 0.25f));
            bool first = true;
            var b = new Bounds();
            foreach (var f in filters)
            {
                if (f.sharedMesh == null) continue;
                var mb = f.sharedMesh.bounds; // parts sit at the root origin with identity transforms
                if (first) { b = mb; first = false; } else b.Encapsulate(mb);
            }
            return b;
        }

        static float Median(IEnumerable<float> values)
        {
            var v = values.OrderBy(x => x).ToArray();
            return v.Length == 0 ? 0f : v[v.Length / 2];
        }

        static string Fail(string message)
        {
            Debug.LogError("[HumanXR] Body bake: " + message);
            return "FAILED: " + message;
        }
    }
}
