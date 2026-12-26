Shader "ZirveyeDogru/SnowSurface"
{
    Properties
    {
        _SnowColor("Snow Color", Color) = (0.91, 0.94, 0.98, 1)
        _RockColor("Rock Color", Color) = (0.20, 0.23, 0.27, 1)
        _ValleyColor("Valley Grass Color", Color) = (0.26, 0.42, 0.21, 1)
        _FoothillColor("Foothill Color", Color) = (0.42, 0.39, 0.28, 1)
        _SnowStartHeight("Snow Start Height", Float) = -500.0
        _SnowFullHeight("Snow Full Height", Float) = -400.0
        [MainTexture] _BaseMap("Base Map", 2D) = "white" {}
        [Normal] _BumpMap("Normal Map", 2D) = "bump" {}
        _BumpScale("Normal Scale", Range(0.0, 2.0)) = 0.65
        _SlopeThreshold("Slope Threshold", Range(0.0, 1.0)) = 0.58
        _SlopeBlend("Slope Blend", Range(0.01, 0.5)) = 0.16
        _SparkleStrength("Sparkle Strength", Range(0.0, 1.35)) = 0.65
        _SparkleScale("Sparkle Scale", Float) = 18.0
        _Smoothness("Rock Smoothness", Range(0.0, 1.0)) = 0.22
        _SnowRoughness("Snow Roughness", Range(0.05, 1.0)) = 0.72
        _MicroBumpScale("Micro Bump Scale", Float) = 0.45
        _MicroBumpStrength("Micro Bump Strength", Range(0.0, 0.5)) = 0.12
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Geometry"
            "RenderType" = "Opaque"
            "RenderPipeline" = "UniversalPipeline"
            "UniversalMaterialType" = "Lit"
        }
        LOD 250

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        TEXTURE2D(_BaseMap);
        SAMPLER(sampler_BaseMap);
        TEXTURE2D(_BumpMap);
        SAMPLER(sampler_BumpMap);

        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4 _SnowColor;
            half4 _RockColor;
            half4 _ValleyColor;
            half4 _FoothillColor;
            float _SnowStartHeight;
            float _SnowFullHeight;
            half _BumpScale;
            half _SlopeThreshold;
            half _SlopeBlend;
            half _SparkleStrength;
            float _SparkleScale;
            half _Smoothness;
            half _SnowRoughness;
            float _MicroBumpScale;
            half _MicroBumpStrength;
        CBUFFER_END
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            Cull Back
            ZWrite On

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex SnowVert
            #pragma fragment SnowFrag

            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_instancing
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float4 tangentOS : TANGENT;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                half3 normalWS : TEXCOORD2;
                half4 tangentWS : TEXCOORD3;
                half3 macroAndFog : TEXCOORD4; // xy: low/mid biome breakup, z: fogFactor
                #if defined(_MAIN_LIGHT_SHADOWS_SCREEN)
                    float4 screenPos : TEXCOORD5;
                #endif
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            half CheapHash21(float2 cell)
            {
                float2 p = frac(cell * float2(0.1031, 0.1030));
                p += dot(p, p.yx + 33.33);
                return (half)frac((p.x + p.y) * p.x);
            }

            Varyings SnowVert(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                VertexPositionInputs posInputs = GetVertexPositionInputs(input.positionOS.xyz);
                VertexNormalInputs normInputs = GetVertexNormalInputs(input.normalOS, input.tangentOS);

                output.positionCS = posInputs.positionCS;
                output.positionWS = posInputs.positionWS;
                output.normalWS = normInputs.normalWS;
                real sign = input.tangentOS.w * GetOddNegativeScale();
                output.tangentWS = half4(normInputs.tangentWS, sign);
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);

                // Smooth macro biome breakup evaluated per-vertex (zero fragment ALU).
                float wx = posInputs.positionWS.x;
                float wz = posInputs.positionWS.z;
                float macroA = sin(wx * 0.023 + wz * 0.017);
                float macroB = sin(wx * -0.011 + wz * 0.029 + 1.7);
                float macroC = sin(wx * 0.057 + wz * -0.043 + 0.9);
                output.macroAndFog = half3(
                    (half)(macroA * 0.55 + macroB * 0.45),
                    (half)(macroB * 0.50 + macroC * 0.50),
                    ComputeFogFactor(posInputs.positionCS.z)
                );

                #if defined(_MAIN_LIGHT_SHADOWS_SCREEN)
                    output.screenPos = posInputs.positionNDC;
                #endif
                return output;
            }

            half4 SnowFrag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                float3 posWS = input.positionWS;
                half macroLow = input.macroAndFog.x;
                half macroMid = input.macroAndFog.y;

                // Single clean normal map fetch + world-space TBN.
                half3 geoNormalWS = normalize(input.normalWS);
                half3 bitangentWS = input.tangentWS.w * cross(geoNormalWS, input.tangentWS.xyz);
                half3x3 tbn = half3x3(input.tangentWS.xyz, bitangentWS, geoNormalWS);
                half3 mapNormalTS = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, input.uv), _BumpScale);
                half3 normalWS = normalize(TransformTangentToWorld(mapNormalTS, tbn));

                // Single base texture fetch used softly across biomes for grain.
                half3 baseTex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv).rgb;
                half texLuma = dot(baseTex, half3(0.299, 0.587, 0.114));

                // Fast organic slope & altitude masks (zero ValueNoise lattice lookups).
                float fineWarp = sin(posWS.x * 0.13 + posWS.z * 0.11);
                half slopeNoise = (half)(fineWarp * 0.032 + macroMid * 0.030);
                half slopeMask = smoothstep(_SlopeThreshold - _SlopeBlend, _SlopeThreshold + _SlopeBlend, geoNormalWS.y + slopeNoise);
                half cliffMask = 1.0 - slopeMask;

                float altWarped = posWS.y + macroLow * 9.0 + fineWarp * 3.2;
                float snowFullSafe = max(_SnowFullHeight, _SnowStartHeight + 0.01);
                half snowAltMask = (half)smoothstep(_SnowStartHeight, snowFullSafe, altWarped);
                half snowMask = slopeMask * snowAltMask;

                // ------------------------------------------------------------
                // 1) Valley floor (Y < 28m): lush emerald + golden-olive meadow
                // ------------------------------------------------------------
                half meadowPatch = saturate(macroMid * 0.5 + 0.5 + (half)(sin(posWS.x * 0.085 - posWS.z * 0.072) * 0.22));
                half3 deepEmerald = _ValleyColor.rgb * half3(0.72, 0.92, 0.78);
                half3 goldenOlive = _ValleyColor.rgb * half3(1.32, 1.16, 0.74);
                half3 valleyAlbedo = lerp(deepEmerald, goldenOlive, meadowPatch) * lerp(0.84, 1.14, texLuma);

                // ------------------------------------------------------------
                // 2) Foothills (28-65m): pine moss-olive + warm ochre gravel bands
                // ------------------------------------------------------------
                half gravelBand = (half)(sin(posWS.y * 0.62 + macroLow * 2.5 + fineWarp * 0.85) * 0.5 + 0.5);
                half gravelMask = smoothstep(0.38, 0.78, gravelBand * 0.65 + (macroMid * 0.5 + 0.5) * 0.35);
                half3 pineMoss = lerp(_ValleyColor.rgb * half3(0.66, 0.74, 0.52), _FoothillColor.rgb * half3(0.76, 0.84, 0.58), 0.45);
                half3 ochreGravel = _FoothillColor.rgb * half3(1.28, 1.05, 0.78);
                half3 foothillAlbedo = lerp(pineMoss, ochreGravel, gravelMask) * lerp(0.82, 1.16, texLuma);

                half valleyToFoothill = (half)smoothstep(20.0, 34.0, altWarped);
                half foothillToAlpineRock = (half)smoothstep(52.0, 68.0, altWarped);
                half3 groundBiomeAlbedo = lerp(valleyAlbedo, foothillAlbedo, valleyToFoothill);
                half grassWeight = (1.0 - foothillToAlpineRock) * slopeMask;

                // ------------------------------------------------------------
                // 3) Steep cliffs: organic alpine granite & slate (no zebra stripes)
                // ------------------------------------------------------------
                float obA = posWS.x * 0.043 + posWS.z * 0.031 + posWS.y * 0.068 + macroLow * 1.9;
                float obB = posWS.x * -0.029 + posWS.z * 0.052 + posWS.y * 0.095 + macroMid * 2.1;
                float obC = posWS.x * 0.115 - posWS.z * 0.094 + posWS.y * 0.052;
                float sMajor, cMajor;
                sincos(obA, sMajor, cMajor);
                float sFine, cFine;
                sincos(obB, sFine, cFine);

                half bandMajor = (half)(sMajor * 0.5 + 0.5);
                half bandFine = (half)(sFine * 0.5 + 0.5);
                half crackDiag = (half)(sin(obC) * 0.5 + 0.5);
                half crevice = smoothstep(0.18, 0.74, bandMajor * 0.54 + bandFine * 0.46);
                half fissure = lerp(0.84, 1.0, smoothstep(0.08, 0.36, crackDiag));

                half3 slateCrevice = _RockColor.rgb * half3(0.68, 0.72, 0.80);
                half3 graniteMid = _RockColor.rgb * half3(0.96, 0.97, 1.01);
                half3 ochreRock = _RockColor.rgb * half3(1.18, 1.09, 0.96);
                half rockWarmMask = saturate(bandMajor * 0.50 + bandFine * 0.50) * saturate(0.55 + macroMid * 0.45);
                half3 rockBase = lerp(slateCrevice, graniteMid, crevice);
                rockBase = lerp(rockBase, ochreRock, smoothstep(0.42, 0.88, rockWarmMask) * 0.45);
                rockBase *= fissure * lerp(0.86, 1.06, saturate(geoNormalWS.y * 1.45));
                half3 rockAlbedo = rockBase * lerp(0.86, 1.12, texLuma);

                // Subtle snow dusting clinging to high horizontal granite shelves.
                half ledgeDust = smoothstep(_SlopeThreshold - 0.18, _SlopeThreshold - 0.01, geoNormalWS.y)
                    * snowAltMask
                    * smoothstep(0.44, 0.84, bandMajor)
                    * 0.55;
                rockAlbedo = lerp(rockAlbedo, _SnowColor.rgb * half3(0.90, 0.94, 0.99), ledgeDust);

                half rockCreviceAO = lerp(0.78, 1.02, crevice * fissure);
                half rockAO = lerp(1.0, rockCreviceAO, cliffMask);

                // ------------------------------------------------------------
                // 4) High slopes & summit: wind-sculpted alpine snow (sastrugi)
                // ------------------------------------------------------------
                float windCoord = posWS.x * 0.17 + posWS.z * 0.11 + macroLow * 2.2;
                float windFine = posWS.x * 0.43 + posWS.z * 0.27 + sin(posWS.x * 0.09 - posWS.z * 0.08) * 1.1;
                float sWindA, cWindA;
                sincos(windCoord, sWindA, cWindA);
                float sWindB, cWindB;
                sincos(windFine, sWindB, cWindB);

                half drift = (half)(sWindA * 0.55 + sWindB * 0.45);
                half3 snowTint = lerp(half3(0.89, 0.93, 0.99), half3(1.03, 1.02, 1.00), saturate(drift * 0.5 + 0.5));
                half3 snowAlbedo = _SnowColor.rgb * snowTint * lerp(half3(1.0, 1.0, 1.0), baseTex, 0.18);

                // Combine single analytical normal relief for strata ledges (cliffs) & wind drifts (snow).
                half strataSlope = (half)(cMajor * 0.20 + cFine * 0.11) * cliffMask;
                half driftSlope = (half)(cWindA * 0.10 + cWindB * 0.07) * snowMask;
                normalWS = normalize(normalWS + half3(driftSlope * 0.85, strataSlope, driftSlope * 0.55));

                half3 groundAlbedo = lerp(groundBiomeAlbedo, rockAlbedo, foothillToAlpineRock);
                groundAlbedo = lerp(rockAlbedo, groundAlbedo, slopeMask);
                half3 albedo = lerp(groundAlbedo, snowAlbedo, snowMask);

                // ------------------------------------------------------------
                // Lean Forward-compatible main directional light + shadows
                // ------------------------------------------------------------
                half snowSmoothness = saturate(1.0 - _SnowRoughness);
                half rockSmoothness = _Smoothness * lerp(0.45, 1.15, rockWarmMask);
                half groundSmoothness = lerp(rockSmoothness, 0.10, grassWeight);
                half smoothness = lerp(groundSmoothness, snowSmoothness, snowMask);
                half3 viewDirWS = GetWorldSpaceNormalizeViewDir(posWS);

                #if defined(_MAIN_LIGHT_SHADOWS_SCREEN)
                    float4 shadowCoord = input.screenPos;
                #else
                    float4 shadowCoord = TransformWorldToShadowCoord(posWS, false);
                #endif

                Light mainLight = GetMainLight(shadowCoord, true, false);
                #if defined(_MAIN_LIGHT_SHADOWS) || defined(_MAIN_LIGHT_SHADOWS_CASCADE)
                    half shadowFade = GetMainLightShadowFade(posWS);
                    mainLight.shadowAttenuation = lerp(mainLight.shadowAttenuation, half(1.0), shadowFade);
                #endif

                half atten = mainLight.distanceAttenuation * mainLight.shadowAttenuation;
                half ndotlRaw = dot(normalWS, mainLight.direction);
                half ndotl = saturate(ndotlRaw);
                half wrappedSnow = saturate((ndotlRaw + 0.20) * (1.0 / 1.20));
                half diffuseTerm = lerp(ndotl, wrappedSnow, snowMask);
                half3 diffuse = albedo * mainLight.color * (diffuseTerm * atten * lerp(0.75, 1.0, rockAO));

                half3 halfDir = SafeNormalize(mainLight.direction + viewDirWS);
                half ndh = saturate(dot(normalWS, halfDir));
                half specPower = exp2(2.0 + smoothness * 6.0);
                half specStrength = lerp(0.14 * lerp(1.0, 0.25, grassWeight), 0.05, snowMask);
                half spec = pow(max(ndh, half(1e-4)), specPower) * specStrength * ndotl;
                half3 specular = mainLight.color * (spec * atten);

                // Lightweight distance-faded micro-glint (cleanly zero past 40m).
                float3 toCam = _WorldSpaceCameraPos - posWS;
                float distSq = dot(toCam, toCam);
                if (distSq < 1600.0 && snowMask > 0.05 && ndotlRaw > 0.0 && mainLight.shadowAttenuation > 0.05)
                {
                    half distFade = (half)(1.0 - smoothstep(256.0, 1600.0, distSq));
                    float2 glintCell = floor(posWS.xz * (_SparkleScale * 0.35) + posWS.y * 0.7);
                    half glintGate = smoothstep(0.84, 0.995, CheapHash21(glintCell));
                    half ndh2 = ndh * ndh;
                    half ndh4 = ndh2 * ndh2;
                    half ndh8 = ndh4 * ndh4;
                    half ndh16 = ndh8 * ndh8;
                    half glint = ndh16 * glintGate * _SparkleStrength * distFade * snowMask * mainLight.shadowAttenuation;
                    specular += mainLight.color * min(glint, half(1.15));
                }

                // Cool alpine hemisphere ambient + delicate #7E9EC4 sky-blue tint on shadowed snow.
                half3 sh = SampleSH(normalWS);
                half shLum = max(dot(sh, half3(0.2126, 0.7152, 0.0722)), half(0.08));
                half hemi = saturate(normalWS.y * 0.5 + 0.5);
                half3 alpineSkyFill = lerp(half3(0.68, 0.72, 0.78), half3(0.82, 1.02, 1.32), hemi) * shLum;
                half3 ambientBase = lerp(sh, alpineSkyFill, half(0.38));

                half snowLit = saturate(smoothstep(-0.08, 0.35, ndotlRaw) * mainLight.shadowAttenuation);
                half3 snowShadowTint = lerp(half3(0.46, 0.71, 1.10), half3(1.0, 1.0, 1.0), snowLit);
                half rockShade = lerp(0.84, 1.0, mainLight.shadowAttenuation);
                half3 envTint = lerp(half3(rockShade * 0.90, rockShade * 0.95, rockShade * 1.06), snowShadowTint, snowMask);
                half3 ambient = ambientBase * albedo * rockAO * envTint;

                // Subtle grazing sky rim on snow so sunlit crests stay crisp.
                half oneMinusNdv = 1.0 - saturate(dot(normalWS, viewDirWS));
                half fresnel2 = oneMinusNdv * oneMinusNdv;
                half fresnelSnow = fresnel2 * fresnel2 * 0.10 * snowMask * (0.45 + 0.55 * hemi);

                half3 color = diffuse + specular + ambient + alpineSkyFill * fresnelSnow;
                color = MixFog(color, input.macroAndFog.z);
                return half4(color, 1.0);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }

            Cull Back
            ZWrite On
            ZTest LEqual
            ColorMask 0

            HLSLPROGRAM
            #pragma target 2.0
            #pragma vertex SnowShadowVert
            #pragma fragment SnowShadowFrag
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings SnowShadowVert(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                float3 normalWS = TransformObjectToWorldNormal(input.normalOS);

                #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                    float3 lightDirWS = normalize(_LightPosition - positionWS);
                #else
                    float3 lightDirWS = _LightDirection;
                #endif

                float4 positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDirWS));
                output.positionCS = ApplyShadowClamping(positionCS);
                return output;
            }

            half4 SnowShadowFrag(Varyings input) : SV_Target
            {
                return 0;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }

            Cull Back
            ZWrite On
            ColorMask R

            HLSLPROGRAM
            #pragma target 2.0
            #pragma vertex SnowDepthVert
            #pragma fragment SnowDepthFrag
            #pragma multi_compile_instancing

            struct Attributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings SnowDepthVert(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                return output;
            }

            half SnowDepthFrag(Varyings input) : SV_Target
            {
                return input.positionCS.z;
            }
            ENDHLSL
        }
    }

    FallBack Off
}
