Shader "Hidden/ZirveyeDogru/GlobalVolumetricFog"
{
    Properties
    {
        _FogColor("Fog Color", Color) = (0.68, 0.82, 0.96, 1)
        _SunScatterColor("Sun Scatter Color", Color) = (1.0, 0.86, 0.62, 1)
        _SunDir("Sun Direction", Vector) = (0.35, 0.72, 0.59, 0)
        _FogDensity("Fog Density", Float) = 0.00095
        _FogBaseHeight("Fog Base Height", Float) = 8.0
        _FogHeightFalloff("Fog Height Falloff", Float) = 0.014
        _FogStartDistance("Fog Start Distance", Float) = 24.0
        _FogMaxOpacity("Fog Max Opacity", Range(0.0, 0.95)) = 0.76
        _ScatterStrength("Scatter Strength", Range(0.0, 1.5)) = 0.42
        _ScatterAnisotropy("Scatter Anisotropy", Range(0.0, 0.92)) = 0.62
        _Intensity("Global Intensity", Range(0.0, 1.0)) = 1.0
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        LOD 100
        ZWrite Off
        ZTest Always
        Cull Off

        Pass
        {
            Name "GlobalVolumetricFogPass"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FogFrag
            #pragma target 3.0

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            half4 _FogColor;
            half4 _SunScatterColor;
            float4 _SunDir;
            float _FogDensity;
            float _FogBaseHeight;
            float _FogHeightFalloff;
            float _FogStartDistance;
            float _FogMaxOpacity;
            float _ScatterStrength;
            float _ScatterAnisotropy;
            float _Intensity;

            float ComputeHeightOpticalDepth(float3 camPos, float3 rayDir, float dist)
            {
                // Analytical integral of density * exp(-falloff * (y - baseHeight)) along the view ray.
                float k = max(0.0005, _FogHeightFalloff);
                float h0 = camPos.y - _FogBaseHeight;
                float effDist = max(0.0, dist - _FogStartDistance);
                if (effDist <= 0.0)
                    return 0.0;

                float startY = h0 + rayDir.y * _FogStartDistance;
                float dY = rayDir.y * effDist;
                float expStart = exp(-clamp(k * startY, -3.5, 16.0));
                float t = k * dY;
                float integral = abs(t) < 0.005
                    ? expStart * effDist * (1.0 - 0.5 * t)
                    : expStart * ((1.0 - exp(-clamp(t, -12.0, 16.0))) / k);
                return _FogDensity * max(0.0, integral);
            }

            half4 FogFrag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float2 uv = input.texcoord;
                half4 col = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv);
                float3 safeCol = all(isfinite(col.rgb)) ? clamp(col.rgb, 0.0, 24.0) : float3(0.0, 0.0, 0.0);
                if (_Intensity <= 0.001 || _FogDensity <= 0.00001)
                    return half4((half3)safeCol, 1.0);

                float rawDepth = SampleSceneDepth(uv);
                #if UNITY_REVERSED_Z
                    bool isSky = rawDepth <= 1e-5;
                #else
                    bool isSky = rawDepth >= 1.0 - 1e-5;
                #endif

                float3 posWS = ComputeWorldSpacePosition(uv, isSky ? 0.5 : rawDepth, UNITY_MATRIX_I_VP);
                float3 camPos = GetCameraPositionWS();
                float3 toPixel = posWS - camPos;
                float toLen = max(length(toPixel), 1e-4);
                float dist = isSky ? min(_ProjectionParams.z * 0.92, 900.0) : toLen;
                float3 rayDir = toPixel / toLen;

                float opticalDepth = ComputeHeightOpticalDepth(camPos, rayDir, dist);
                if (isSky)
                    opticalDepth *= 0.20 * (1.0 - smoothstep(0.0, 0.26, saturate(rayDir.y)));
                opticalDepth = isfinite(opticalDepth) ? clamp(opticalDepth, 0.0, 8.0) : 0.0;

                float fogFactor = saturate(1.0 - exp(-opticalDepth));
                fogFactor = min(fogFactor, min(_FogMaxOpacity, 0.62)) * _Intensity;

                // Cornette-Shanks inspired Mie forward scattering for sunlit volumetric shafts and valley glow.
                float sunLen = length(_SunDir.xyz);
                float3 sunDir = sunLen > 1e-4 ? (_SunDir.xyz / sunLen) : float3(0.35, 0.72, 0.59);
                float mu = saturate(dot(rayDir, sunDir));
                float g = clamp(_ScatterAnisotropy, 0.0, 0.90);
                float g2 = g * g;
                float phase = ((1.0 - g2) / pow(max(1.0 + g2 - 2.0 * g * mu, 0.05), 1.5)) * 0.16;
                float sunElevVis = smoothstep(-0.08, 0.22, sunDir.y);

                float3 fogColSafe = all(isfinite(_FogColor.rgb)) ? clamp(_FogColor.rgb, 0.0, 4.0) : float3(0.08, 0.14, 0.26);
                float3 sunColSafe = all(isfinite(_SunScatterColor.rgb)) ? clamp(_SunScatterColor.rgb, 0.0, 4.0) : float3(1.0, 0.86, 0.62);
                float3 scatter = sunColSafe * (phase * _ScatterStrength * sunElevVis * (0.25 + 0.75 * fogFactor));
                float3 fogTint = fogColSafe + scatter;

                float3 finalRgb = lerp(safeCol, fogTint, fogFactor);
                finalRgb = all(isfinite(finalRgb)) ? clamp(finalRgb, 0.0, 24.0) : safeCol;
                return half4((half3)finalRgb, 1.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
