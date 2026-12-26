Shader "ZirveyeDogru/FoliageWind"
{
    Properties
    {
        [MainTexture] _BaseMap("Base Map", 2D) = "white" {}
        [MainColor] _BaseColor("Base Color", Color) = (1, 1, 1, 1)
        _Cutoff("Alpha Cutoff", Range(0.0, 1.0)) = 0.42
        _Smoothness("Smoothness", Range(0.0, 1.0)) = 0.25
        _Translucency("Backlight Translucency", Range(0.0, 1.0)) = 0.35
        _TranslucencyColor("Translucency Tint", Color) = (0.78, 0.92, 0.42, 1)
        _WindSpeed("Wind Speed", Float) = 1.65
        _WindStrength("Wind Strength", Float) = 0.16
        _WindTurbulence("Wind Turbulence", Float) = 0.08
        _GustScale("Gust Scale", Float) = 0.14
    }

    SubShader
    {
        Tags
        {
            "Queue" = "AlphaTest"
            "RenderType" = "TransparentCutout"
            "RenderPipeline" = "UniversalPipeline"
            "UniversalMaterialType" = "Lit"
            "IgnoreProjector" = "True"
        }
        LOD 200

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        TEXTURE2D(_BaseMap);
        SAMPLER(sampler_BaseMap);

        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4 _BaseColor;
            half4 _TranslucencyColor;
            half _Cutoff;
            half _Smoothness;
            half _Translucency;
            float _WindSpeed;
            float _WindStrength;
            float _WindTurbulence;
            float _GustScale;
        CBUFFER_END

        float3 ApplyFoliageWindWS(float3 positionOS, float2 uv, half4 vertexColor)
        {
            float3 positionWS = TransformObjectToWorld(positionOS);

            // Firmly anchor trunk bases so geometry at or below y = 0.1 never drifts.
            if (positionOS.y <= 0.1)
                return positionWS;

            float heightMask = smoothstep(0.1, 2.8, positionOS.y);
            // Works for both default white vertex colors (1) and painted tip masks (0..1).
            float swayMask = heightMask * saturate(vertexColor.r);
            if (swayMask <= 0.0005)
                return positionWS;

            float flutterMask = swayMask * (0.35 + 0.65 * saturate(uv.y));
            float3 originWS = GetObjectToWorldMatrix()._m03_m13_m23;
            float time = _Time.y * _WindSpeed;

            // Pre-normalized wind vector (0.84, 0.54) avoids per-vertex normalize.
            const float2 windDir = float2(0.8412, 0.5408);
            float gustPhase = dot(originWS.xz, windDir) * _GustScale;

            // Multi-frequency organic breeze: rolling valley gust + branch sway + cross drift + canopy ripple.
            float gustWave = 0.62 + 0.34 * sin(time * 0.43 + gustPhase)
                                  + 0.12 * sin(time * 0.97 + gustPhase * 1.73);
            float swayPrimary = sin(time + gustPhase * 1.35 + positionOS.x * 0.32 + positionOS.y * 0.14) * _WindStrength * gustWave;
            float swayCross = cos(time * 0.71 + gustPhase * 2.05 + positionOS.z * 0.41) * _WindStrength * 0.40 * gustWave;
            float ripple = (sin(time * 2.85 + dot(positionWS.xz, float2(1.7, 2.3)) + positionOS.y * 1.4) * 0.65
                          + sin(time * 4.70 + dot(positionWS.xz, float2(-2.9, 1.4))) * 0.35) * _WindTurbulence;

            positionWS.x += swayPrimary * swayMask + ripple * flutterMask * windDir.x;
            positionWS.z += swayCross * swayMask + ripple * flutterMask * windDir.y;
            positionWS.y -= (abs(swayPrimary) * 0.08 + abs(swayCross) * 0.04) * swayMask;
            return positionWS;
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            Cull Off
            ZWrite On

            HLSLPROGRAM
            #pragma target 2.0
            #pragma vertex FoliageVert
            #pragma fragment FoliageFrag

            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile _ _LIGHT_FALLOFF_QUADRATIC
            #pragma multi_compile_instancing
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                half3 normalWS : TEXCOORD2;
                half4 skyFillAndFog : TEXCOORD3;
                half4 groundFillAndAO : TEXCOORD4;
                #if defined(_MAIN_LIGHT_SHADOWS_SCREEN)
                    float4 screenPos : TEXCOORD5;
                #endif
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings FoliageVert(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                float3 positionWS = ApplyFoliageWindWS(input.positionOS.xyz, input.uv, input.color);
                output.positionWS = positionWS;
                output.positionCS = TransformWorldToHClip(positionWS);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);

                // Evaluate sky/ground hemisphere SH once per vertex instead of 9-term SH per leaf fragment.
                half3 skyFill = SampleSH(half3(0.0h, 1.0h, 0.0h));
                half3 groundFill = SampleSH(half3(0.0h, -1.0h, 0.0h));
                half heightAO = (half)lerp(0.76, 1.08, saturate(input.positionOS.y * 0.22));
                half fogFactor = ComputeFogFactor(output.positionCS.z);

                output.skyFillAndFog = half4(skyFill, fogFactor);
                output.groundFillAndAO = half4(groundFill, heightAO);

                #if defined(_MAIN_LIGHT_SHADOWS_SCREEN)
                    output.screenPos = ComputeScreenPos(output.positionCS);
                #endif
                return output;
            }

            half3 EvaluateAdditionalLeafDiffuse(Light light, half3 albedo, half3 normalWS)
            {
                half ndotl = dot(normalWS, light.direction);
                half wrapped = saturate((ndotl + 0.40h) * 0.7143h);
                return albedo * light.color * (wrapped * (half)light.distanceAttenuation);
            }

            half4 FoliageFrag(Varyings input, bool isFrontFace : SV_IsFrontFace) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                half4 tex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv);
                half alpha = tex.a * _BaseColor.a;
                clip(alpha - _Cutoff);

                half3 albedo = tex.rgb * _BaseColor.rgb;
                half3 normalWS = normalize(isFrontFace ? input.normalWS : -input.normalWS);
                half3 viewDirWS = GetWorldSpaceNormalizeViewDir(input.positionWS);
                half heightAO = input.groundFillAndAO.w;

                #if defined(_MAIN_LIGHT_SHADOWS_SCREEN)
                    float4 shadowCoord = input.screenPos;
                #else
                    float4 shadowCoord = TransformWorldToShadowCoord(input.positionWS, false);
                #endif

                half4 shadowMask = unity_ProbesOcclusion;
                Light mainLight = GetMainLight(shadowCoord, input.positionWS, shadowMask, true, false);

                half atten = (half)(mainLight.distanceAttenuation * mainLight.shadowAttenuation);
                half ndotl = dot(normalWS, mainLight.direction);
                half wrapped = saturate((ndotl + 0.38h) * 0.7246h);
                half3 color = albedo * mainLight.color * (wrapped * atten);

                // Subtle leaf sheen guarded against zero-base pow NaNs.
                if (ndotl > 0.0h && _Smoothness > 0.01h)
                {
                    half3 halfDir = SafeNormalize(mainLight.direction + viewDirWS);
                    half nh = saturate(dot(normalWS, halfDir));
                    half specPow = exp2(2.0h + _Smoothness * 5.0h);
                    half spec = pow(max(nh, 0.0001h), specPow) * (_Smoothness * 0.22h) * ndotl;
                    color += mainLight.color * (spec * atten);
                }

                // Warm backlit leaf translucency using a fast polynomial curve (zero pow/NaN cost).
                half b = saturate(dot(viewDirWS, -mainLight.direction));
                half backCurve = b * b * (0.4h + 0.6h * b);
                half backMask = lerp(0.28h, 1.0h, (half)mainLight.shadowAttenuation) * (half)mainLight.distanceAttenuation;
                half rimOpenness = 0.55h + 0.45h * saturate(1.0h - abs(ndotl));
                color += albedo * _TranslucencyColor.rgb * mainLight.color * (backCurve * _Translucency * 1.15h * backMask * rimOpenness * heightAO);

                // Lean additional light loop supporting both Classic Forward and Forward+ cluster iteration.
                #if defined(_ADDITIONAL_LIGHTS)
                    uint lightCount = GetAdditionalLightsCount();
                    #if USE_CLUSTER_LIGHT_LOOP
                        InputData inputData = (InputData)0;
                        inputData.positionWS = input.positionWS;
                        inputData.normalizedScreenSpaceUV = saturate(GetNormalizedScreenSpaceUV(input.positionCS));

                        // Forward+ stores additional directional lights ahead of clustered punctual lights.
                        // Loop variable must be named lightIndex because CLUSTER_LIGHT_LOOP_SUBTRACTIVE_LIGHT_CHECK references it.
                        [loop] for (uint lightIndex = 0u; lightIndex < min(URP_FP_DIRECTIONAL_LIGHTS_COUNT, MAX_VISIBLE_LIGHTS); ++lightIndex)
                        {
                            CLUSTER_LIGHT_LOOP_SUBTRACTIVE_LIGHT_CHECK
                            Light addDir = GetAdditionalLight(lightIndex, input.positionWS);
                            color += EvaluateAdditionalLeafDiffuse(addDir, albedo, normalWS);
                        }
                    #endif
                    LIGHT_LOOP_BEGIN(lightCount)
                        Light addLight = GetAdditionalLight(lightIndex, input.positionWS);
                        color += EvaluateAdditionalLeafDiffuse(addLight, albedo, normalWS);
                    LIGHT_LOOP_END
                #endif

                // Soft sky/ground hemisphere fill modulated by vertical canopy AO.
                half hemiT = saturate(normalWS.y * 0.45h + 0.55h);
                half3 ambient = lerp(input.groundFillAndAO.rgb, input.skyFillAndFog.rgb, hemiT) * heightAO;
                color += ambient * albedo;

                color = MixFog(color, input.skyFillAndFog.w);
                return half4(color, 1.0h);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }

            Cull Off
            ZWrite On
            ZTest LEqual
            ColorMask 0

            HLSLPROGRAM
            #pragma target 2.0
            #pragma vertex FoliageShadowVert
            #pragma fragment FoliageShadowFrag
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings FoliageShadowVert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);

                float3 positionWS = ApplyFoliageWindWS(input.positionOS.xyz, input.uv, input.color);
                float3 normalWS = TransformObjectToWorldNormal(input.normalOS);

                #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                    float3 lightDirWS = normalize(_LightPosition - positionWS);
                #else
                    float3 lightDirWS = _LightDirection;
                #endif

                float4 positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDirWS));
                output.positionCS = ApplyShadowClamping(positionCS);
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                return output;
            }

            half4 FoliageShadowFrag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                half alpha = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv).a * _BaseColor.a;
                clip(alpha - _Cutoff);
                return 0;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }

            Cull Off
            ZWrite On
            ColorMask R

            HLSLPROGRAM
            #pragma target 2.0
            #pragma vertex FoliageDepthVert
            #pragma fragment FoliageDepthFrag
            #pragma multi_compile_instancing

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings FoliageDepthVert(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                float3 positionWS = ApplyFoliageWindWS(input.positionOS.xyz, input.uv, input.color);
                output.positionCS = TransformWorldToHClip(positionWS);
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                return output;
            }

            half FoliageDepthFrag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                half alpha = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv).a * _BaseColor.a;
                clip(alpha - _Cutoff);
                return input.positionCS.z;
            }
            ENDHLSL
        }
    }

    FallBack Off
}
