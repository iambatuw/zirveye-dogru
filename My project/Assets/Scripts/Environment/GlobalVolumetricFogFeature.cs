using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;
using UnityEngine.Rendering.Universal;

namespace ZirveyeDogru.Environment
{
    [SupportedOnRenderer(typeof(UniversalRendererData))]
    [DisallowMultipleRendererFeature("Global Volumetric Fog")]
    public sealed class GlobalVolumetricFogFeature : ScriptableRendererFeature
    {
        public Shader fogShader;
        public bool enabledInGame = true;
        [Range(0f, 1f)] public float globalIntensity = 1.0f;

        private Material _fogMaterial;
        private VolumetricFogPass _pass;

        public override void Create()
        {
            if (fogShader == null)
                fogShader = Shader.Find("Hidden/ZirveyeDogru/GlobalVolumetricFog");

            if (_fogMaterial == null && fogShader != null)
                _fogMaterial = CoreUtils.CreateEngineMaterial(fogShader);

            if (_pass == null)
                _pass = new VolumetricFogPass { renderPassEvent = RenderPassEvent.BeforeRenderingPostProcessing };
        }

        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
        {
            if (!enabledInGame || globalIntensity <= 0.001f || _fogMaterial == null)
                return;

            var camData = renderingData.cameraData;
            if (camData.camera.orthographic || camData.renderType == CameraRenderType.Overlay || camData.cameraType == CameraType.Reflection)
                return;

            _pass.ConfigureInput(ScriptableRenderPassInput.Depth);
            _pass.Setup(_fogMaterial, globalIntensity);
            renderer.EnqueuePass(_pass);
        }

        protected override void Dispose(bool disposing)
        {
            CoreUtils.Destroy(_fogMaterial);
            _fogMaterial = null;
            _pass = null;
        }

        private sealed class VolumetricFogPass : ScriptableRenderPass
        {
            private static readonly int FogColorId = Shader.PropertyToID("_FogColor");
            private static readonly int SunScatterColorId = Shader.PropertyToID("_SunScatterColor");
            private static readonly int SunDirId = Shader.PropertyToID("_SunDir");
            private static readonly int FogDensityId = Shader.PropertyToID("_FogDensity");
            private static readonly int FogBaseHeightId = Shader.PropertyToID("_FogBaseHeight");
            private static readonly int FogHeightFalloffId = Shader.PropertyToID("_FogHeightFalloff");
            private static readonly int FogStartDistanceId = Shader.PropertyToID("_FogStartDistance");
            private static readonly int ScatterStrengthId = Shader.PropertyToID("_ScatterStrength");
            private static readonly int IntensityId = Shader.PropertyToID("_Intensity");

            private Material _material;
            private float _intensity;

            public void Setup(Material material, float intensity)
            {
                _material = material;
                _intensity = intensity;
            }

            public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
            {
                if (_material == null)
                    return;

                var resourceData = frameData.Get<UniversalResourceData>();
                if (resourceData.isActiveTargetBackBuffer)
                    return;

                var activeColor = resourceData.activeColorTexture;
                if (!activeColor.IsValid())
                    return;

                // Push live atmosphere values from RenderSettings so Day/Night and Weather steer volumetric fog.
                _material.SetColor(FogColorId, RenderSettings.fogColor);
                float baseDens = Mathf.Max(0.00028f, RenderSettings.fogDensity * 0.76f);
                _material.SetFloat(FogDensityId, baseDens);

                Light sun = RenderSettings.sun;
                if (sun != null && sun.enabled && sun.intensity > 0.01f)
                {
                    Vector3 sunToSky = -sun.transform.forward;
                    _material.SetVector(SunDirId, new Vector4(sunToSky.x, sunToSky.y, sunToSky.z, 0f));
                    _material.SetColor(SunScatterColorId, sun.color);
                    float sunVis = Mathf.Clamp01((sunToSky.y + 0.08f) / 0.35f);
                    _material.SetFloat(ScatterStrengthId, Mathf.Lerp(0.04f, 0.44f, sunVis));
                }
                else
                {
                    _material.SetVector(SunDirId, new Vector4(0.35f, 0.72f, 0.59f, 0f));
                    _material.SetColor(SunScatterColorId, new Color(0.45f, 0.58f, 0.85f));
                    _material.SetFloat(ScatterStrengthId, 0.0f);
                }

                // Pool mist lower in the valley gorge and lift higher when snow weather raises fog density.
                float snowBoost = Mathf.InverseLerp(0.0010f, 0.0040f, RenderSettings.fogDensity);
                _material.SetFloat(FogBaseHeightId, Mathf.Lerp(18f, 155f, snowBoost));
                _material.SetFloat(FogHeightFalloffId, Mathf.Lerp(0.015f, 0.006f, snowBoost));
                _material.SetFloat(FogStartDistanceId, Mathf.Lerp(34f, 16f, snowBoost));
                _material.SetFloat(IntensityId, _intensity);

                var desc = activeColor.GetDescriptor(renderGraph);
                desc.depthBufferBits = 0;
                desc.msaaSamples = MSAASamples.None;
                desc.clearBuffer = false;
                desc.name = "_ZirveVolumetricFogTarget";
                var dest = renderGraph.CreateTexture(desc);

                var blitParams = new RenderGraphUtils.BlitMaterialParameters(activeColor, dest, _material, 0);
                renderGraph.AddBlitPass(blitParams, "GlobalVolumetricFog");
                resourceData.cameraColor = dest;
            }
        }
    }
}
