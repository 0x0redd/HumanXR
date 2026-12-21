using System.IO;
using UnityEditor;
using UnityEngine;

namespace HumanXR.Editor
{
    /// <summary>
    /// Renders the skinned BodyParts3D anatomy in a synthetic pose to PNGs, to check rigging and skinning
    /// without a headset (menu: HumanXR/Debug/Render Anatomy Preview). Output: Temp/HumanXR_AnatomyPreview_*.png
    /// </summary>
    public static class AnatomyPreview
    {
        const string Dir = "Assets/HumanXR/Art/Anatomy";

        [MenuItem("HumanXR/Debug/Render Anatomy Preview", priority = 50)]
        public static void RenderMenu()
        {
            var files = Render();
            if (files != null) EditorUtility.RevealInFinder(files[0]);
        }

        public static string[] Render(int size = 900)
        {
            var go = new GameObject("AnatomyPreview") { hideFlags = HideFlags.HideAndDontSave };
            var camGo = new GameObject("PreviewCam") { hideFlags = HideFlags.HideAndDontSave };
            var lightGo = new GameObject("PreviewLight") { hideFlags = HideFlags.HideAndDontSave };
            var rt = new RenderTexture(size, size, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            try
            {
                go.SetActive(false);
                var body = go.AddComponent<SkinnedAnatomyBody>();
                var so = new SerializedObject(body);
                so.FindProperty("rigJson").objectReferenceValue = AssetDatabase.LoadAssetAtPath<TextAsset>(Dir + "/anatomy_rig.json");
                so.FindProperty("skeletonData").objectReferenceValue = AssetDatabase.LoadAssetAtPath<TextAsset>(Dir + "/anatomy_skeleton.bytes");
                so.FindProperty("muscleData").objectReferenceValue = AssetDatabase.LoadAssetAtPath<TextAsset>(Dir + "/anatomy_muscles.bytes");
                so.FindProperty("organData").objectReferenceValue = AssetDatabase.LoadAssetAtPath<TextAsset>(Dir + "/anatomy_organs.bytes");
                so.FindProperty("nervousData").objectReferenceValue = AssetDatabase.LoadAssetAtPath<TextAsset>(Dir + "/anatomy_nervous.bytes");
                so.FindProperty("skinData").objectReferenceValue = AssetDatabase.LoadAssetAtPath<TextAsset>(Dir + "/anatomy_skin.bytes");
                so.FindProperty("shader").objectReferenceValue = Shader.Find("HumanXR/AnatomySkinned");
                so.ApplyModifiedPropertiesWithoutUndo();
                go.SetActive(true);
                body.Load();
                if (!body.IsLoaded) { Debug.LogError("[HumanXR] preview: " + body.LoadError); return null; }
                foreach (Transform t in go.GetComponentsInChildren<Transform>(true)) t.gameObject.hideFlags = HideFlags.HideAndDontSave;

                var profile = new BodyProfile();
                var pose = SyntheticPose(0.0);
                body.UpdatePose(pose, profile);

                var light = lightGo.AddComponent<Light>();
                light.type = LightType.Directional;
                lightGo.transform.rotation = Quaternion.Euler(40, 150, 0);
                var cam = camGo.AddComponent<Camera>();
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.16f, 0.17f, 0.2f, 1);
                cam.fieldOfView = 40; cam.nearClipPlane = 0.05f;
                cam.targetTexture = rt;

                var outputs = new System.Collections.Generic.List<string>();
                (string name, float sk, float mu, float org, float skin)[] modes =
                {
                    ("skeleton", 0.95f, 0f, 0f, 0f), ("muscles", 0.2f, 0.85f, 0f, 0f), ("combined", 0.75f, 0.3f, 0.65f, 0f),
                };
                foreach (var (name, sk, mu, org, skin) in modes)
                {
                    foreach (var l in body.Layers)
                    {
                        float a = l.Data.Layer switch
                        {
                            AnatomyLayer.Skeleton => sk, AnatomyLayer.Muscles => mu, AnatomyLayer.Organs => org,
                            AnatomyLayer.Nervous => org * 0.8f, AnatomyLayer.Skin => skin, _ => 0
                        };
                        body.SetLayerAlpha(l, a);
                    }
                    foreach (var (view, pos) in new[] { ("front", new Vector3(0.0f, 1.0f, 3.6f)), ("side", new Vector3(3.2f, 1.1f, 1.6f)) })
                    {
                        camGo.transform.position = pos;
                        camGo.transform.LookAt(new Vector3(0, 0.95f, 0.05f));
                        cam.Render();
                        var prev = RenderTexture.active;
                        RenderTexture.active = rt;
                        var tex = new Texture2D(size, size, TextureFormat.RGB24, false);
                        tex.ReadPixels(new Rect(0, 0, size, size), 0, 0);
                        tex.Apply();
                        RenderTexture.active = prev;
                        string file = Path.GetFullPath($"Temp/HumanXR_AnatomyPreview_{name}_{view}.png");
                        File.WriteAllBytes(file, tex.EncodeToPNG());
                        Object.DestroyImmediate(tex);
                        outputs.Add(file);
                    }
                }
                Debug.Log("[HumanXR] Anatomy preview written: " + string.Join(", ", outputs));
                return outputs.ToArray();
            }
            finally
            {
                Object.DestroyImmediate(go);
                Object.DestroyImmediate(camGo);
                Object.DestroyImmediate(lightGo);
                rt.Release(); Object.DestroyImmediate(rt);
            }
        }

        /// <summary>A person facing +Z: left arm raised sideways, right elbow flexed forward, left knee lifted.</summary>
        public static BodyPose3D SyntheticPose(double time)
        {
            var p = new BodyPose3D();
            void J(Kp k, float x, float y, float z) { p.Joints[(int)k] = new Vector3(x, y, z); p.Valid[(int)k] = true; p.Confidence[(int)k] = 0.9f; }
            // Person's left is -X when facing +Z (Unity is left-handed).
            J(Kp.Nose, 0f, 1.6f, 0.11f); J(Kp.LeftEye, -0.03f, 1.63f, 0.09f); J(Kp.RightEye, 0.03f, 1.63f, 0.09f);
            J(Kp.LeftEar, -0.075f, 1.6f, 0f); J(Kp.RightEar, 0.075f, 1.6f, 0f);
            J(Kp.LeftShoulder, -0.185f, 1.40f, 0f); J(Kp.RightShoulder, 0.185f, 1.40f, 0f);
            J(Kp.LeftElbow, -0.46f, 1.50f, 0f); J(Kp.LeftWrist, -0.71f, 1.62f, 0.02f);
            J(Kp.RightElbow, 0.22f, 1.12f, 0.02f); J(Kp.RightWrist, 0.24f, 1.22f, 0.26f);
            J(Kp.LeftHip, -0.13f, 0.90f, 0f); J(Kp.RightHip, 0.13f, 0.90f, 0f);
            J(Kp.LeftKnee, -0.14f, 0.65f, 0.35f); J(Kp.LeftAnkle, -0.14f, 0.27f, 0.30f);
            J(Kp.RightKnee, 0.12f, 0.48f, 0f); J(Kp.RightAnkle, 0.12f, 0.07f, -0.02f);
            p.ShoulderMid = (p[Kp.LeftShoulder] + p[Kp.RightShoulder]) * 0.5f;
            p.HipMid = (p[Kp.LeftHip] + p[Kp.RightHip]) * 0.5f;
            Vector3 right = (p[Kp.RightShoulder] - p[Kp.LeftShoulder]) + (p[Kp.RightHip] - p[Kp.LeftHip]);
            Vector3 up = p.ShoulderMid - p.HipMid;
            p.TorsoRotation = Quaternion.LookRotation(Vector3.Cross(right, up).normalized, up.normalized);
            p.Right = p.TorsoRotation * Vector3.right; p.Up = p.TorsoRotation * Vector3.up; p.Forward = p.TorsoRotation * Vector3.forward;
            p.Neck = p.ShoulderMid + p.Up * 0.07f;
            p.HeadCenter = (p[Kp.LeftEar] + p[Kp.RightEar]) * 0.5f;
            p.Depth = 2f; p.HasTorso = true; p.Time = time;
            return p;
        }
    }
}
