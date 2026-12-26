using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace HumanXR
{
    /// <summary>Raises anti-aliasing and keeps the exhibit render scale at native resolution.</summary>
    public static class ExhibitStability
    {
        public static void Apply()
        {
            QualitySettings.antiAliasing = 4;
            QualitySettings.vSyncCount = 0;
            var pipeline = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (pipeline != null)
            {
                pipeline.msaaSampleCount = 4;
                pipeline.renderScale = 1f;
            }
            foreach (var camera in Camera.allCameras)
            {
                if (camera == null) continue;
                camera.allowMSAA = true;
                var data = camera.GetComponent<UniversalAdditionalCameraData>();
                if (data != null && data.antialiasing == AntialiasingMode.TemporalAntiAliasing)
                    data.antialiasing = AntialiasingMode.None;
            }
        }
    }
}
