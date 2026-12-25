using System.Linq;
using UnityEditor;
using UnityEngine;

namespace HumanXR.Editor
{
    /// <summary>
    /// Import settings for the anatomy hands exported by Tools~/blender_build_hands.py
    /// (Assets/HumanXR/Art/Hands/AnatomyHand_L/R.fbx): generic rig, readable meshes (AnatomyHands reads
    /// the structure index from UV2), no materials (made at runtime), and one looping clip per Blender
    /// action, named after the action (Open, Fist, Pinch, Point, Wave).
    /// </summary>
    public class HandModelImport : AssetPostprocessor
    {
        const string Folder = "Assets/HumanXR/Art/Hands/";

        bool IsHand => assetPath.StartsWith(Folder) && assetPath.EndsWith(".fbx");

        void OnPreprocessModel()
        {
            if (!IsHand) return;
            var mi = (ModelImporter)assetImporter;
            mi.globalScale = 1f;
            mi.useFileScale = true;
            mi.bakeAxisConversion = true;
            mi.importCameras = false;
            mi.importLights = false;
            mi.importVisibility = false;
            mi.isReadable = true;
            mi.meshCompression = ModelImporterMeshCompression.Off;
            mi.optimizeMeshPolygons = true;
            mi.optimizeMeshVertices = true;
            mi.weldVertices = true;
            mi.importNormals = ModelImporterNormals.Import;
            mi.importTangents = ModelImporterTangents.None;
            mi.importBlendShapes = false;
            mi.materialImportMode = ModelImporterMaterialImportMode.None;
            mi.animationType = ModelImporterAnimationType.Generic;
            mi.avatarSetup = ModelImporterAvatarSetup.NoAvatar;
            mi.optimizeGameObjects = false;
            mi.skinWeights = ModelImporterSkinWeights.Standard;
            mi.importAnimation = true;
            mi.resampleCurves = false;
            mi.animationCompression = ModelImporterAnimationCompression.Off;
        }

        void OnPreprocessAnimation()
        {
            if (!IsHand) return;
            var mi = (ModelImporter)assetImporter;
            var takes = mi.importedTakeInfos;
            if (takes == null || takes.Length == 0) return;
            mi.clipAnimations = takes.Select(t => new ModelImporterClipAnimation
            {
                name = t.name.Contains("|") ? t.name.Substring(t.name.LastIndexOf('|') + 1) : t.name,
                takeName = t.name,
                firstFrame = t.startTime * t.sampleRate,
                lastFrame = t.stopTime * t.sampleRate,
                loopTime = true,
            }).ToArray();
        }
    }
}
