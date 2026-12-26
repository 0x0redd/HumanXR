using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.XR.OpenXR;
using UnityEditor.XR.OpenXR.Features;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features;

// androidTargetDevices is deprecated, but the Magic Leap 2 validation rules still require "All Devices".
#pragma warning disable CS0618

namespace HumanXR.Editor
{
    /// <summary>
    /// Switches the project between the two headsets it supports. Both are Android + OpenXR, so one
    /// project serves both; what differs is the CPU (ARM64 vs x86-64), the OpenXR features (Meta vs
    /// Magic Leap), a few player settings and the scene that is built.
    ///
    /// Each switch first saves the current target's settings to ProjectSettings/HumanXRTargets.json and
    /// then restores the other target's saved settings (or defaults the first time), so changes you make
    /// by hand for one headset are kept when you come back to it.
    /// </summary>
    public static class HumanXRTargets
    {
        public enum Target { MetaQuest, MagicLeap2 }

        const string StatePath = "ProjectSettings/HumanXRTargets.json";
        const string MagicLeapFeatureSet = "com.magicleap.openxr.featuregroup";
        const string QuestMenu = "HumanXR/Target/Meta Quest 3 or 3S";
        const string MagicLeapMenu = "HumanXR/Target/Magic Leap 2";

        static readonly string[] DefaultQuestFeatures =
        {
            "com.unity.openxr.feature.input.oculustouch",
            "com.meta.openxr.feature.metaxr",
            "com.meta.openxr.feature.subsampledLayout",
            "com.meta.openxr.feature.input.oculustouch.proximity",
            "com.meta.openxr.feature.foveation",
            "com.meta.openxr.feature.spacewarp",
            "com.unity.openxr.feature.input.handtracking",          // XR Hands: joints for the anatomy hands
            "com.unity.openxr.feature.input.metahandtrackingaim",   // Meta pinch / aim on top of it
        };

        static readonly string[] DefaultMagicLeapFeatures =
        {
            "com.magicleap.openxr.feature.ml2",                           // Magic Leap 2 Support
            "com.magicleap.openxr.feature.input.ml2controllerprofile",    // controller input
            "com.magicleap.openxr.feature.reference_spaces",              // floor-level origin (XR_EXT_local_floor)
            "com.magicleap.openxr.feature.rendering_extensions",          // ML2 rendering (blend mode, focus distance)
        };

        [Serializable]
        class TargetSettings
        {
            public string target;
            public List<string> enabledFeatures = new();
            public List<string> enabledFeatureSets;
            public bool metaPromptDeclined;
            public int architectures;
            public bool defaultGraphicsApis;
            public List<int> graphicsApis = new();
            public int minSdk;
            public List<int> textureFormats = new();
            public int targetDevices;
            public string scene;
        }

        [Serializable]
        class State
        {
            public string current;
            public List<TargetSettings> targets = new();
        }

        public static Target Current =>
            PlayerSettings.Android.targetArchitectures.HasFlag(AndroidArchitecture.X86_64) &&
            !PlayerSettings.Android.targetArchitectures.HasFlag(AndroidArchitecture.ARM64)
                ? Target.MagicLeap2 : Target.MetaQuest;

        [MenuItem(QuestMenu, priority = 40)]
        static void SwitchToQuestMenu() => SwitchTo(Target.MetaQuest, true);

        [MenuItem(MagicLeapMenu, priority = 41)]
        static void SwitchToMagicLeapMenu() => SwitchTo(Target.MagicLeap2, true);

        [MenuItem(QuestMenu, true)]
        static bool ValidateQuest() { Menu.SetChecked(QuestMenu, Current == Target.MetaQuest); return true; }

        [MenuItem(MagicLeapMenu, true)]
        static bool ValidateMagicLeap() { Menu.SetChecked(MagicLeapMenu, Current == Target.MagicLeap2); return true; }

        /// <summary>Switches every setting that differs between the headsets. Returns a summary.</summary>
        public static string SwitchTo(Target target, bool interactive)
        {
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
                EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.Android, BuildTarget.Android);

            var state = Load();
            var from = Current;
            Store(state, Capture(from));

            var saved = state.targets.FirstOrDefault(t => t.target == target.ToString());
            var settings = saved ?? Defaults(target);
            if (target == Target.MagicLeap2 && !File.Exists(settings.scene ?? ""))
                Debug.LogWarning($"[HumanXR] {settings.scene} doesn't exist yet: run HumanXR > Magic Leap 2 > Create Anatomy MR Scene (ML2).");
            Apply(target, settings);
            state.current = target.ToString();
            Save(state);
            AssetDatabase.SaveAssets();

            string summary = Describe(target);
            Debug.Log("[HumanXR] Switched to " + summary);
            if (interactive)
            {
                var issues = ValidationIssues();
                EditorUtility.DisplayDialog("HumanXR", "Switched to " + summary +
                    (issues.Count == 0 ? "\n\nOpenXR project validation: no errors." : "\n\nOpenXR project validation errors:\n- " + string.Join("\n- ", issues)) +
                    (from != target && target == Target.MagicLeap2 ? "\n\nTextures reimport with DXT compression the first time; this can take a few minutes." : ""), "OK");
            }
            return summary;
        }

        [MenuItem("HumanXR/Build/Current Target (Development APK)", priority = 60)]
        // Builds right away: a delayCall only runs on an Editor update, which does not happen while
        // Unity is in the background, so a queued build could wait indefinitely.
        static void BuildCurrentTargetMenu() => BuildCurrentTarget(true);

        /// <summary>
        /// Builds a development APK for the current target into Builds/HumanXR_&lt;target&gt;.apk and writes a
        /// one-line summary plus any errors to Builds/last_build.txt.
        /// </summary>
        public static BuildResult BuildCurrentTarget(bool development)
        {
            var target = Current;
            var issues = ValidationIssues();
            Directory.CreateDirectory("Builds");
            string apk = $"Builds/HumanXR_{(target == Target.MagicLeap2 ? "ML2" : "Quest")}.apk";
            var opts = new BuildPlayerOptions
            {
                scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray(),
                locationPathName = apk,
                target = BuildTarget.Android,
                options = development ? BuildOptions.Development : BuildOptions.None,
            };
            var report = BuildPipeline.BuildPlayer(opts);
            var s = report.summary;
            var errors = report.steps.SelectMany(st => st.messages)
                .Where(m => m.type is LogType.Error or LogType.Exception).Select(m => m.content).Distinct().Take(30).ToList();
            File.WriteAllText("Builds/last_build.txt",
                $"{target} | {s.result} | {apk} | {s.totalSize / (1024 * 1024)} MB | {s.totalTime:hh\\:mm\\:ss} | errors {s.totalErrors} warnings {s.totalWarnings}\n" +
                (issues.Count > 0 ? "OpenXR validation: " + string.Join("; ", issues) + "\n" : "") +
                string.Join("\n---\n", errors));
            Debug.Log($"[HumanXR] Build {s.result}: {apk} ({s.totalSize / (1024 * 1024)} MB)");
            return s.result;
        }

        /// <summary>OpenXR validation errors for Android (the rules each enabled feature defines).</summary>
        public static List<string> ValidationIssues()
        {
            var rules = new List<OpenXRFeature.ValidationRule>();
            OpenXRProjectValidation.GetCurrentValidationIssues(rules, BuildTargetGroup.Android);
            return rules.Where(r => r.error).Select(r => r.message).Distinct().ToList();
        }

        public static string Describe(Target target)
        {
            var enabled = Features().Where(f => f.feature.enabled).Select(f => f.name);
            return $"{(target == Target.MagicLeap2 ? "Magic Leap 2" : "Meta Quest")}: {PlayerSettings.Android.targetArchitectures}, " +
                   $"{string.Join("+", PlayerSettings.GetGraphicsAPIs(BuildTarget.Android))}, min SDK {(int)PlayerSettings.Android.minSdkVersion}, " +
                   $"textures {string.Join("/", PlayerSettings.Android.textureCompressionFormats)}, " +
                   $"scene {string.Join(", ", EditorBuildSettings.scenes.Select(s => Path.GetFileNameWithoutExtension(s.path)))}\n" +
                   $"OpenXR features: {string.Join(", ", enabled)}";
        }

        // ------------------------------------------------------------------ capture / apply
        static TargetSettings Capture(Target target) => new()
        {
            target = target.ToString(),
            enabledFeatures = Features().Where(f => f.feature.enabled).Select(f => f.id).ToList(),
            enabledFeatureSets = OpenXRFeatureSetManager.FeatureSetsForBuildTarget(BuildTargetGroup.Android)
                .Where(fs => fs.isEnabled).Select(fs => fs.featureSetId).ToList(),
            metaPromptDeclined = MetaPromptDeclined,
            architectures = (int)PlayerSettings.Android.targetArchitectures,
            defaultGraphicsApis = PlayerSettings.GetUseDefaultGraphicsAPIs(BuildTarget.Android),
            graphicsApis = PlayerSettings.GetGraphicsAPIs(BuildTarget.Android).Select(g => (int)g).ToList(),
            minSdk = (int)PlayerSettings.Android.minSdkVersion,
            textureFormats = PlayerSettings.Android.textureCompressionFormats.Select(f => (int)f).ToList(),
            targetDevices = (int)PlayerSettings.Android.androidTargetDevices,
            scene = EditorBuildSettings.scenes.FirstOrDefault(s => s.enabled)?.path ?? SceneFor(target),
        };

        static TargetSettings Defaults(Target target) => target == Target.MagicLeap2
            ? new TargetSettings
            {
                target = target.ToString(),
                enabledFeatures = DefaultMagicLeapFeatures.ToList(),
                enabledFeatureSets = new() { MagicLeapFeatureSet },
                metaPromptDeclined = true,
                architectures = (int)AndroidArchitecture.X86_64,
                defaultGraphicsApis = false,
                graphicsApis = new() { (int)GraphicsDeviceType.Vulkan },
                minSdk = 29, // Magic Leap 2 runs Android 10
                textureFormats = new() { (int)TextureCompressionFormat.DXTC },
                targetDevices = (int)AndroidTargetDevices.AllDevices,
                scene = HumanXRSetup.MagicLeapScenePath,
            }
            : new TargetSettings
            {
                target = target.ToString(),
                enabledFeatures = DefaultQuestFeatures.ToList(),
                architectures = (int)AndroidArchitecture.ARM64,
                defaultGraphicsApis = false,
                graphicsApis = new() { (int)GraphicsDeviceType.Vulkan, (int)GraphicsDeviceType.OpenGLES3 },
                minSdk = 32,
                textureFormats = new() { (int)TextureCompressionFormat.ASTC },
                targetDevices = (int)AndroidTargetDevices.AllDevices,
                scene = HumanXRSetup.ScenePath,
            };

        static string SceneFor(Target target) => target == Target.MagicLeap2 ? HumanXRSetup.MagicLeapScenePath : HumanXRSetup.ScenePath;

        static void Apply(Target target, TargetSettings s)
        {
            // Feature groups first. A group that stays enabled forces its required features back on whenever
            // anything calls SetFeaturesFromEnabledFeatureSets (Meta's editor hook does, after every script reload),
            // so the other vendor's groups must be off, not just their features.
            foreach (var fs in OpenXRFeatureSetManager.FeatureSetsForBuildTarget(BuildTargetGroup.Android))
            {
                bool meta = IsMetaFeatureSet(fs.featureSetId), magicLeap = fs.featureSetId.Contains("magicleap");
                if (target == Target.MagicLeap2)
                    fs.isEnabled = !meta && (fs.featureSetId == MagicLeapFeatureSet || (s.enabledFeatureSets?.Contains(fs.featureSetId) ?? false));
                else
                    fs.isEnabled = !magicLeap && (s.enabledFeatureSets?.Contains(fs.featureSetId) ?? meta);
            }
            OpenXRFeatureSetManager.SetFeaturesFromEnabledFeatureSets(BuildTargetGroup.Android);

            // With the Meta group off, Meta's hook would ask to re-enable it after every reload; its
            // "declined" flag stops that while Magic Leap 2 is the target and is restored for Quest.
            MetaPromptDeclined = target == Target.MagicLeap2 || s.metaPromptDeclined;

            // Then the exact feature list. The other vendor's features are always off: their OpenXR
            // extensions don't exist on this headset (and Meta's need an ARM64-only native plugin).
            var wanted = new HashSet<string>(s.enabledFeatures);
            foreach (var (feature, id, company, _) in Features())
            {
                bool otherVendor = target == Target.MagicLeap2 ? IsMeta(id, company) : IsMagicLeap(company);
                feature.enabled = !otherVendor && wanted.Contains(id);
                EditorUtility.SetDirty(feature);
            }

            PlayerSettings.Android.targetArchitectures = (AndroidArchitecture)s.architectures;
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, s.defaultGraphicsApis);
            if (!s.defaultGraphicsApis && s.graphicsApis.Count > 0)
                PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, s.graphicsApis.Select(g => (GraphicsDeviceType)g).ToArray());
            PlayerSettings.Android.minSdkVersion = (AndroidSdkVersions)s.minSdk;
            if (s.textureFormats.Count > 0)
                PlayerSettings.Android.textureCompressionFormats = s.textureFormats.Select(f => (TextureCompressionFormat)f).ToArray();
            PlayerSettings.Android.androidTargetDevices = (AndroidTargetDevices)s.targetDevices;

            string scene = string.IsNullOrEmpty(s.scene) ? SceneFor(target) : s.scene;
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(scene, true) };
            EditorUtility.SetDirty(OpenXRSettings.GetSettingsForBuildTargetGroup(BuildTargetGroup.Android));
        }

        static bool IsMeta(string id, string company) =>
            company is "Meta" or "Oculus" || id.StartsWith("com.meta.") || id.StartsWith("com.oculus.") ||
            id == "com.unity.openxr.feature.metaquest" || id == "com.unity.openxr.feature.input.oculustouch";

        static bool IsMagicLeap(string company) => company == "Magic Leap";

        static bool IsMetaFeatureSet(string id)
        {
            id = id.ToLowerInvariant();
            return id.Contains("meta") || id.Contains("oculus");
        }

        static bool MetaPromptDeclined
        {
#if HUMANXR_META
            get => OVRProjectConfig.CachedProjectConfig != null && OVRProjectConfig.CachedProjectConfig.metaXrFeaturePromptDeclined;
            set
            {
                var config = OVRProjectConfig.CachedProjectConfig;
                if (config == null || config.metaXrFeaturePromptDeclined == value) return;
                config.metaXrFeaturePromptDeclined = value;
                OVRProjectConfig.CommitProjectConfig(config);
            }
#else
            get => false;
            set { }
#endif
        }

        static IEnumerable<(OpenXRFeature feature, string id, string company, string name)> Features()
        {
            var settings = OpenXRSettings.GetSettingsForBuildTargetGroup(BuildTargetGroup.Android);
            if (settings == null) yield break;
            foreach (var f in settings.GetFeatures())
            {
                var a = (OpenXRFeatureAttribute)Attribute.GetCustomAttribute(f.GetType(), typeof(OpenXRFeatureAttribute));
                if (a == null) continue;
                // Unity's Microsoft Hand Interaction profile (HoloLens) reuses XR Hands' feature id
                // "com.unity.openxr.feature.input.handtracking"; give it its own so they can't be confused.
                string id = f.GetType().Name.Contains("Microsoft") ? a.FeatureId + ".microsoft" : a.FeatureId;
                yield return (f, id, a.Company ?? "", a.UiName);
            }
        }

        // ------------------------------------------------------------------ persistence
        static State Load()
        {
            try { return File.Exists(StatePath) ? JsonUtility.FromJson<State>(File.ReadAllText(StatePath)) ?? new State() : new State(); }
            catch (Exception e) { Debug.LogWarning("[HumanXR] Couldn't read " + StatePath + ": " + e.Message); return new State(); }
        }

        /// <summary>The min SDK saved for a headset (its default if never switched away from).</summary>
        internal static int SavedMinSdk(Target target) =>
            Load().targets.Find(t => t.target == target.ToString())?.minSdk ?? Defaults(target).minSdk;

        static void Save(State state) => File.WriteAllText(StatePath, JsonUtility.ToJson(state, true));

        static void Store(State state, TargetSettings s)
        {
            state.targets.RemoveAll(t => t.target == s.target);
            state.targets.Add(s);
        }
    }

    /// <summary>
    /// The Magic Leap SDK's build preprocessor (callback order 0) forces min SDK 29 on every Android
    /// OpenXR build, Quest builds included. This runs after it and puts back the Quest's own min SDK.
    /// </summary>
    class QuestMinSdkPreprocessor : UnityEditor.Build.IPreprocessBuildWithReport
    {
        public int callbackOrder => 100;

        public void OnPreprocessBuild(UnityEditor.Build.Reporting.BuildReport report)
        {
            if (report.summary.platform != BuildTarget.Android || HumanXRTargets.Current != HumanXRTargets.Target.MetaQuest) return;
            var wanted = (AndroidSdkVersions)HumanXRTargets.SavedMinSdk(HumanXRTargets.Target.MetaQuest);
            if (PlayerSettings.Android.minSdkVersion == wanted) return;
            Debug.Log($"[HumanXR] Quest build: min SDK {(int)PlayerSettings.Android.minSdkVersion} -> {(int)wanted} (the Magic Leap SDK sets 29 for every Android build)");
            PlayerSettings.Android.minSdkVersion = wanted;
        }
    }
}
