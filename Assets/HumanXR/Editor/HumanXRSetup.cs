using System.IO;
using System.Linq;
using Unity.InferenceEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
#if HUMANXR_META
using Meta.XR;
#endif
#if HUMANXR_MAGICLEAP
using Unity.XR.CoreUtils;
using UnityEngine.InputSystem;
using InputTrackedPoseDriver = UnityEngine.InputSystem.XR.TrackedPoseDriver;
#endif

namespace HumanXR.Editor
{
    /// <summary>One-click project configuration and scene generation (menu: HumanXR/...).</summary>
    public static class HumanXRSetup
    {
        const string Root = "Assets/HumanXR";
        const string MatDir = Root + "/Art/Materials";
        public const string ScenePath = Root + "/Scenes/AnatomyMR.unity";
        public const string MagicLeapScenePath = Root + "/Scenes/AnatomyMR_ML2.unity";
        const string ModelDir = Root + "/ML/Models";
        const string AnatomyDir = Root + "/Art/Anatomy";
        const string HandsDir = Root + "/Art/Hands";

        // ------------------------------------------------------------------ project
#if HUMANXR_META
        [MenuItem("HumanXR/1. Configure Project for Quest (camera access + passthrough)", priority = 1)]
        public static void ConfigureProjectMenu() => ConfigureProject(true);

        public static void ConfigureProject(bool interactive)
        {
            var cfg = OVRProjectConfig.CachedProjectConfig;
            cfg.insightPassthroughSupport = OVRProjectConfig.FeatureSupport.Required;
            cfg.isPassthroughCameraAccessEnabled = true;
            OVRProjectConfig.CommitProjectConfig(cfg);

            PlayerSettings.productName = "HumanXR Anatomy";
            PlayerSettings.SetScriptingBackend(UnityEditor.Build.NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
            PlayerSettings.SetArchitecture(UnityEditor.Build.NamedBuildTarget.Android, (int)AndroidArchitecture.ARM64);
            PlayerSettings.colorSpace = ColorSpace.Linear;
            AssetDatabase.SaveAssets();
            Debug.Log("[HumanXR] Project configured: passthrough required, Passthrough Camera Access enabled, IL2CPP/ARM64, linear colour.");

            if (interactive) EditorUtility.DisplayDialog("HumanXR",
                "Passthrough (required) and Passthrough Camera Access are enabled in the Meta project config.\n\n" +
                "Next:\n1. File > Build Profiles: switch to Android.\n" +
                "2. Meta > Tools > Project Setup Tool: click 'Fix All' (OpenXR + Meta Quest feature, URP settings, etc.).\n" +
                "3. HumanXR > 2. Create Anatomy MR Scene.", "OK");
        }

        // ------------------------------------------------------------------ scene
        [MenuItem("HumanXR/2. Create Anatomy MR Scene", priority = 2)]
        public static void CreateSceneMenu() => CreateScene(true);

        public static void CreateScene(bool interactive)
        {
            if (interactive && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            Directory.CreateDirectory(Path.GetDirectoryName(ScenePath)!);
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            AddLighting();

            // --- Meta camera rig with passthrough ------------------------------------------
            var rigPrefab = AssetDatabase.FindAssets("OVRCameraRig t:Prefab")
                .Select(AssetDatabase.GUIDToAssetPath).FirstOrDefault(p => p.EndsWith("/OVRCameraRig.prefab"));
            if (rigPrefab == null) { Debug.LogError("[HumanXR] OVRCameraRig prefab not found."); if (interactive) EditorUtility.DisplayDialog("HumanXR", "OVRCameraRig prefab not found. Is com.meta.xr.sdk.core installed?", "OK"); return; }
            var rig = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(rigPrefab));
            var ovrManager = rig.GetComponent<OVRManager>();
            var so = new SerializedObject(ovrManager);
            SetBool(so, "isInsightPassthroughEnabled", true);
            SetBool(so, "requestPassthroughCameraAccessPermissionOnStartup", true);
            SetBool(so, "requestScenePermissionOnStartup", true);
            SetBool(so, "_enableDynamicResolution", true);
            var origin = so.FindProperty("_trackingOriginType");
            if (origin != null) origin.intValue = (int)OVRManager.TrackingOrigin.FloorLevel;
            so.ApplyModifiedPropertiesWithoutUndo();
            rig.AddComponent<OVRPassthroughLayer>(); // underlay by default

            Transform centerEye = FindDeep(rig.transform, "CenterEyeAnchor");
            Transform rightController = FindDeep(rig.transform, "RightControllerAnchor") ?? FindDeep(rig.transform, "RightHandAnchor");
            var cam = centerEye.GetComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0, 0, 0, 0);
            cam.nearClipPlane = 0.05f;
            centerEye.tag = "MainCamera";

            // --- HumanXR pipeline ---------------------------------------------------------------
            var root = new GameObject("HumanXR");
            var app = root.AddComponent<HumanXRApp>();
            var platform = root.AddComponent<QuestPlatform>();

            var pcaGo = Child(root, "PCA Camera (Quest)");
            var pca = pcaGo.AddComponent<PassthroughCameraAccess>();
            pca.RequestedResolution = new Vector2Int(1280, 960);
            var pcaSource = pcaGo.AddComponent<PcaFrameSource>();
            Assign(pcaSource, "cameraAccess", pca);

            var model = BuildPipeline(root, app, platform, pcaSource, centerEye, rightController);
            AddAnatomyHands(app, centerEye.parent, centerEye);
            SaveSceneAsTarget(scene, ScenePath, HumanXRTargets.Target.MetaQuest);

            Debug.Log($"[HumanXR] Scene created at {ScenePath}. Pose model: {(model != null ? AssetDatabase.GetAssetPath(model) : "NONE - export one into " + ModelDir)}");
            if (model == null && interactive)
                EditorUtility.DisplayDialog("HumanXR", $"Scene created, but no pose model was found.\n\nRun Tools~/export_pose_model.py (see README) to create an ONNX model in {ModelDir}, then assign it to 'Pose Estimator > Model Asset' (or re-run this menu).", "OK");
        }
#endif

#if HUMANXR_MAGICLEAP
        // ------------------------------------------------------------------ Magic Leap 2 scene
        [MenuItem("HumanXR/Magic Leap 2/Create Anatomy MR Scene (ML2)", priority = 20)]
        public static void CreateMagicLeapSceneMenu() => CreateMagicLeapScene(true);

        /// <summary>
        /// Same pipeline as the Quest scene, on a plain XR Origin (floor-level tracking) driven by OpenXR:
        /// head and Magic Leap 2 controller poses through Input System TrackedPoseDrivers, the RGB camera
        /// through MLCamera. Magic Leap 2 is see-through, so there is no passthrough layer: black renders as clear.
        /// </summary>
        public static void CreateMagicLeapScene(bool interactive)
        {
            if (interactive && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            Directory.CreateDirectory(Path.GetDirectoryName(MagicLeapScenePath)!);
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            AddLighting();

            var originGo = new GameObject("XR Origin (Magic Leap 2)");
            var offsetGo = Child(originGo, "Camera Offset");
            var camGo = Child(offsetGo, "Main Camera");
            camGo.tag = "MainCamera";
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0, 0, 0, 0);
            cam.nearClipPlane = 0.05f;
            camGo.AddComponent<AudioListener>();
            var head = camGo.AddComponent<InputTrackedPoseDriver>();
            head.positionInput = PoseAction("Head Position", "<XRHMD>/centerEyePosition", "Vector3");
            head.rotationInput = PoseAction("Head Rotation", "<XRHMD>/centerEyeRotation", "Quaternion");
            head.trackingStateInput = PoseAction("Head Tracking State", "<XRHMD>/trackingState", "Integer");

            var controllerGo = Child(offsetGo, "Controller (Magic Leap 2)");
            var ctl = controllerGo.AddComponent<InputTrackedPoseDriver>();
            ctl.positionInput = PoseAction("Controller Position", "<MagicLeapController>/pointerPosition", "Vector3");
            ctl.rotationInput = PoseAction("Controller Rotation", "<MagicLeapController>/pointerRotation", "Quaternion");
            ctl.trackingStateInput = PoseAction("Controller Tracking State", "<MagicLeapController>/trackingState", "Integer");

            var origin = originGo.AddComponent<XROrigin>();
            origin.Camera = cam;
            origin.CameraFloorOffsetObject = offsetGo;
            origin.RequestedTrackingOriginMode = XROrigin.TrackingOriginMode.Floor;

            var root = new GameObject("HumanXR");
            var app = root.AddComponent<HumanXRApp>();
            var platform = root.AddComponent<MagicLeapPlatform>();
            var camSourceGo = Child(root, "RGB Camera (Magic Leap 2)");
            var mlSource = camSourceGo.AddComponent<MagicLeapFrameSource>();
            Assign(mlSource, "viewer", cam.transform);

            var model = BuildPipeline(root, app, platform, mlSource, cam.transform, controllerGo.transform);
            SaveSceneAsTarget(scene, MagicLeapScenePath, HumanXRTargets.Target.MagicLeap2);

            Debug.Log($"[HumanXR] Magic Leap 2 scene created at {MagicLeapScenePath}. Pose model: {(model != null ? AssetDatabase.GetAssetPath(model) : "NONE")}");
            if (interactive) EditorUtility.DisplayDialog("HumanXR", "Magic Leap 2 scene created.\n\nSwitch the project with HumanXR > Target > Magic Leap 2 before building.", "OK");
        }

        static InputActionProperty PoseAction(string name, string binding, string controlType) =>
            new(new InputAction(name, InputActionType.Value, binding, expectedControlType: controlType));
#endif

        // ------------------------------------------------------------------ shared pipeline
        static void AddLighting()
        {
            var light = new GameObject("Directional Light").AddComponent<Light>();
            light.type = LightType.Directional; light.intensity = 1.1f; light.shadows = LightShadows.None;
            light.transform.rotation = Quaternion.Euler(40, -30, 0);
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.55f, 0.55f, 0.6f);
        }

        /// <summary>
        /// Builds everything that is the same on every headset under <paramref name="root"/>: webcam source for
        /// Editor testing, pose estimator, stick figure, anatomy, debug panel, HUD and pointer line.
        /// </summary>
        static ModelAsset BuildPipeline(GameObject root, HumanXRApp app, XRPlatform platform, FrameSource deviceSource, Transform viewer, Transform pointer)
        {
            Directory.CreateDirectory(MatDir);
            Directory.CreateDirectory(ModelDir);
            var skeletonMat = LitTransparent("Anatomy_Skeleton", new Color(0.93f, 0.9f, 0.82f, 0.9f), 0.45f);
            var muscleMat = LitTransparent("Anatomy_Muscle", new Color(0.8f, 0.22f, 0.22f, 0.5f), 0.55f);
            var organMat = LitTransparent("Anatomy_Organ", new Color(0.9f, 0.5f, 0.5f, 0.7f), 0.7f);
            var markerMat = UnlitMat("Debug_Marker", Color.green, transparent: true);
            var panelMat = UnlitMat("Debug_CameraPanel", Color.white, transparent: false);
            var pointerMat = UnlitMat("Pointer", new Color(1, 1, 1, 0.5f), transparent: true);

            var webGo = Child(root, "Webcam (Editor testing)");
            var webSource = webGo.AddComponent<WebcamFrameSource>();
            Assign(webSource, "cameraAnchor", viewer);

            var estGo = Child(root, "Pose Estimator");
            var est = estGo.AddComponent<PoseEstimator>();
            Assign(est, "source", deviceSource);
            Assign(est, "letterboxShader", Shader.Find("Hidden/HumanXR/Letterbox"));
            var model = FindPoseModel();
            if (model != null) Assign(est, "modelAsset", model);

            var stickGo = Child(root, "Stick Figure");
            var stick = stickGo.AddComponent<StickFigureRenderer>();
            Assign(stick, "material", markerMat);

            var anatomyGo = Child(root, "Anatomy");
            var body = anatomyGo.AddComponent<ProceduralAnatomyBody>();
            Assign(body, "skeletonMaterial", skeletonMat);
            Assign(body, "muscleMaterial", muscleMat);
            Assign(body, "organMaterial", organMat);
            var view = anatomyGo.AddComponent<AnatomyViewController>();
            Assign(view, "body", body);

            // Head-locked debug panel (upper right of view).
            var panelGo = new GameObject("Camera Debug Panel");
            panelGo.transform.SetParent(viewer, false);
            panelGo.transform.localPosition = new Vector3(0.28f, 0.12f, 0.75f);
            panelGo.transform.localRotation = Quaternion.Euler(0, 15, 0);
            var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Object.DestroyImmediate(quad.GetComponent<Collider>());
            quad.name = "Image"; quad.transform.SetParent(panelGo.transform, false);
            quad.GetComponent<Renderer>().sharedMaterial = panelMat;
            var panel = panelGo.AddComponent<CameraDebugPanel>();
            Assign(panel, "source", deviceSource);
            Assign(panel, "imageQuad", quad.GetComponent<Renderer>());
            Assign(panel, "markerMaterial", markerMat);

            var hudGo = Child(root, "Status HUD");
            var hud = hudGo.AddComponent<StatusHud>();
            Assign(hud, "viewer", viewer);

            var pointerGo = Child(root, "Pointer Line");
            var line = pointerGo.AddComponent<LineRenderer>();
            line.sharedMaterial = pointerMat; line.widthMultiplier = 0.004f; line.positionCount = 2; line.enabled = false;
            line.shadowCastingMode = ShadowCastingMode.Off;

            Assign(app, "platform", platform);
            Assign(app, "deviceSource", deviceSource);
            Assign(app, "editorSource", webSource);
            Assign(app, "poseEstimator", est);
            Assign(app, "stickFigure", stick);
            Assign(app, "anatomy", view);
            Assign(app, "debugPanel", panel);
            Assign(app, "hud", hud);
            Assign(app, "viewer", viewer);
            Assign(app, "pointer", pointer);
            Assign(app, "pointerLine", line);
            AddRiggedAnatomy(root, app);
            return model;
        }

        /// <summary>Saves the scene; if its headset is the current target, it also becomes the build scene (each headset builds its own scene).</summary>
        static void SaveSceneAsTarget(UnityEngine.SceneManagement.Scene scene, string path, HumanXRTargets.Target target)
        {
            EditorSceneManager.SaveScene(scene, path);
            if (HumanXRTargets.Current == target) EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(path, true) };
        }

        [MenuItem("HumanXR/3. Add BodyParts3D Anatomy + Person Buttons To Open Scene", priority = 3)]
        public static void AddRiggedAnatomyMenu()
        {
            var app = Object.FindFirstObjectByType<HumanXRApp>();
            if (app == null) { EditorUtility.DisplayDialog("HumanXR", "Open the HumanXR scene first (HumanXR > 2. Create Anatomy MR Scene).", "OK"); return; }
            AddRiggedAnatomy(app.gameObject, app);
            EditorSceneManager.MarkSceneDirty(app.gameObject.scene);
            EditorSceneManager.SaveScene(app.gameObject.scene);
        }

        /// <summary>Adds (or refreshes) the skinned BodyParts3D anatomy and the per-person buttons under <paramref name="root"/>.</summary>
        public static bool AddRiggedAnatomy(GameObject root, HumanXRApp app)
        {
            var rig = AssetDatabase.LoadAssetAtPath<TextAsset>(AnatomyDir + "/anatomy_rig.json");
            if (rig == null)
            {
                Debug.LogWarning($"[HumanXR] {AnatomyDir}/anatomy_rig.json not found - run Tools~/build_anatomy_rig.py (see README). Using the procedural body.");
                return false;
            }
            foreach (var old in root.GetComponentsInChildren<SkinnedAnatomyBody>(true)) Object.DestroyImmediate(old.gameObject);
            foreach (var old in root.GetComponentsInChildren<PersonButtons>(true)) Object.DestroyImmediate(old.gameObject);

            var go = Child(root, "Anatomy (BodyParts3D)");
            var body = go.AddComponent<SkinnedAnatomyBody>();
            Assign(body, "rigJson", rig);
            Assign(body, "skeletonData", AssetDatabase.LoadAssetAtPath<TextAsset>(AnatomyDir + "/anatomy_skeleton.bytes"));
            Assign(body, "muscleData", AssetDatabase.LoadAssetAtPath<TextAsset>(AnatomyDir + "/anatomy_muscles.bytes"));
            Assign(body, "organData", AssetDatabase.LoadAssetAtPath<TextAsset>(AnatomyDir + "/anatomy_organs.bytes"));
            Assign(body, "nervousData", AssetDatabase.LoadAssetAtPath<TextAsset>(AnatomyDir + "/anatomy_nervous.bytes"));
            Assign(body, "skinData", AssetDatabase.LoadAssetAtPath<TextAsset>(AnatomyDir + "/anatomy_skin.bytes"));
            Assign(body, "shader", Shader.Find("HumanXR/AnatomySkinned"));
            var view = go.AddComponent<RiggedAnatomyView>();
            Assign(view, "body", body);

            var buttonMat = UnlitMat("PersonButton", Color.white, transparent: true);
            var buttons = Child(root, "Person Buttons").AddComponent<PersonButtons>();
            Assign(buttons, "material", buttonMat);

            Assign(app, "riggedAnatomy", view);
            Assign(app, "personButtons", buttons);
            Debug.Log("[HumanXR] Added BodyParts3D anatomy (skinned) and person buttons.");
            return true;
        }

        [MenuItem("HumanXR/4. Add Anatomy Hands (hand tracking) To Open Scene", priority = 4)]
        public static void AddAnatomyHandsMenu()
        {
            var app = Object.FindFirstObjectByType<HumanXRApp>();
            var viewer = Camera.main != null ? Camera.main.transform : null;
            if (app == null || viewer == null) { EditorUtility.DisplayDialog("HumanXR", "Open the HumanXR scene first (it needs a HumanXRApp and a Main Camera).", "OK"); return; }
            if (AddAnatomyHands(app, viewer.parent, viewer))
            {
                EditorSceneManager.MarkSceneDirty(app.gameObject.scene);
                EditorSceneManager.SaveScene(app.gameObject.scene);
            }
        }

        /// <summary>
        /// Adds (or refreshes) the anatomy hands under the tracking space, so hand joint poses (given in
        /// tracking space) land on the user's real hands. Models from Tools~/blender_build_hands.py.
        /// </summary>
        public static bool AddAnatomyHands(HumanXRApp app, Transform trackingSpace, Transform viewer)
        {
            var left = AssetDatabase.LoadAssetAtPath<GameObject>(HandsDir + "/AnatomyHand_L.fbx");
            var right = AssetDatabase.LoadAssetAtPath<GameObject>(HandsDir + "/AnatomyHand_R.fbx");
            var parts = AssetDatabase.LoadAssetAtPath<TextAsset>(HandsDir + "/AnatomyHands.json");
            if (left == null || right == null || parts == null)
            {
                Debug.LogWarning($"[HumanXR] Hand models not found in {HandsDir} - run Tools~/extract_hand_parts.py and Tools~/blender_build_hands.py (see README).");
                return false;
            }
            foreach (var old in Object.FindObjectsByType<AnatomyHands>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                Object.DestroyImmediate(old.gameObject);
            var go = new GameObject("Anatomy Hands");
            go.transform.SetParent(trackingSpace != null ? trackingSpace : app.transform, false);
            var hands = go.AddComponent<AnatomyHands>();
            Assign(hands, "leftModel", left);
            Assign(hands, "rightModel", right);
            Assign(hands, "partsJson", parts);
            Assign(hands, "shader", Shader.Find("HumanXR/AnatomySkinned"));
            Assign(hands, "trackingSpace", trackingSpace);
            Assign(hands, "viewer", viewer);
            AssignClips(hands, "leftClips", HandsDir + "/AnatomyHand_L.fbx");
            AssignClips(hands, "rightClips", HandsDir + "/AnatomyHand_R.fbx");
            Assign(app, "hands", hands);
            Debug.Log("[HumanXR] Added anatomy hands under " + (trackingSpace != null ? trackingSpace.name : app.name));
            return true;
        }

        static void AssignClips(Object target, string field, string fbx)
        {
            var clips = AssetDatabase.LoadAllAssetsAtPath(fbx).OfType<AnimationClip>()
                .Where(c => !c.name.StartsWith("__preview__")).OrderBy(c => c.name).ToArray();
            var so = new SerializedObject(target);
            var prop = so.FindProperty(field);
            prop.arraySize = clips.Length;
            for (int i = 0; i < clips.Length; i++) prop.GetArrayElementAtIndex(i).objectReferenceValue = clips[i];
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        [MenuItem("HumanXR/Assign Pose Model To Scene", priority = 5)]
        public static void AssignModel()
        {
            var est = Object.FindFirstObjectByType<PoseEstimator>();
            var model = FindPoseModel();
            if (est == null || model == null) { EditorUtility.DisplayDialog("HumanXR", "Need an open scene with a PoseEstimator and an .onnx model under " + ModelDir, "OK"); return; }
            Assign(est, "modelAsset", model);
            EditorSceneManager.MarkSceneDirty(est.gameObject.scene);
            Debug.Log("[HumanXR] Assigned " + AssetDatabase.GetAssetPath(model));
        }

        // ------------------------------------------------------------------ helpers
        static ModelAsset FindPoseModel() =>
            AssetDatabase.FindAssets("t:ModelAsset", new[] { Root })
                .Select(g => AssetDatabase.LoadAssetAtPath<ModelAsset>(AssetDatabase.GUIDToAssetPath(g)))
                .OrderByDescending(m => m.name.Contains("pose")).FirstOrDefault();

        static GameObject Child(GameObject parent, string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent.transform, false);
            return go;
        }

        static Transform FindDeep(Transform t, string name)
        {
            if (t.name == name) return t;
            foreach (Transform c in t) { var r = FindDeep(c, name); if (r != null) return r; }
            return null;
        }

        static void Assign(Object target, string field, Object value)
        {
            var so = new SerializedObject(target);
            var p = so.FindProperty(field);
            if (p == null) { Debug.LogError($"[HumanXR] Field '{field}' not found on {target.GetType().Name}"); return; }
            p.objectReferenceValue = value;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        static void SetBool(SerializedObject so, string field, bool v)
        {
            var p = so.FindProperty(field);
            if (p != null) p.boolValue = v; else Debug.LogWarning($"[HumanXR] OVRManager field '{field}' not found (SDK changed?) - set it in the inspector.");
        }

        static Material LitTransparent(string name, Color color, float smoothness)
        {
            var path = $"{MatDir}/{name}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) { m = new Material(Shader.Find("Universal Render Pipeline/Lit")); AssetDatabase.CreateAsset(m, path); }
            m.SetColor("_BaseColor", color);
            m.SetFloat("_Smoothness", smoothness);
            MakeTransparent(m);
            m.EnableKeyword("_EMISSION");
            m.SetColor("_EmissionColor", Color.black);
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            EditorUtility.SetDirty(m);
            return m;
        }

        static Material UnlitMat(string name, Color color, bool transparent)
        {
            var path = $"{MatDir}/{name}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) { m = new Material(Shader.Find("Universal Render Pipeline/Unlit")); AssetDatabase.CreateAsset(m, path); }
            m.SetColor("_BaseColor", color);
            if (transparent) MakeTransparent(m);
            EditorUtility.SetDirty(m);
            return m;
        }

        static void MakeTransparent(Material m)
        {
            m.SetFloat("_Surface", 1);
            m.SetFloat("_Blend", 0);
            m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            m.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
            m.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
            m.SetFloat("_ZWrite", 0);
            m.SetFloat("_AlphaClip", 0);
            m.SetOverrideTag("RenderType", "Transparent");
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = (int)RenderQueue.Transparent;
        }
    }
}
