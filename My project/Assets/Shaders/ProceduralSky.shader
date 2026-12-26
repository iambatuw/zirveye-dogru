Shader "ZirveyeDogru/ProceduralSky"
{
    Properties
    {
        _SunDir("Sun Direction", Vector) = (0.35, 0.72, 0.59, 0)
        _ZenithColor("Zenith Color", Color) = (0.15, 0.38, 0.72, 1)
        _HorizonColor("Horizon Color", Color) = (0.70, 0.83, 0.94, 1)
        _GroundColor("Ground Color", Color) = (0.28, 0.33, 0.40, 1)
        _SunColor("Sun Color", Color) = (1.0, 0.95, 0.86, 1)
        _SunSize("Sun Size", Range(0.005, 0.2)) = 0.045
        _CloudCoverage("Cloud Coverage", Range(0.0, 1.0)) = 0.22
        _CloudColor("Cloud Color", Color) = (0.94, 0.96, 0.99, 1)
        _StarVisibility("Star Visibility", Range(0.0, 1.0)) = 0.0
        _TimeOffset("Time Offset", Float) = 0.0
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Background"
            "RenderType" = "Background"
            "PreviewType" = "Skybox"
            "RenderPipeline" = "UniversalPipeline"
        }

        Cull Off
        ZWrite Off

        Pass
        {
            HLSLPROGRAM
            #pragma target 2.0
            #pragma vertex SkyVert
            #pragma fragment SkyFrag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _SunDir;
                half4 _ZenithColor;
                half4 _HorizonColor;
                half4 _GroundColor;
                half4 _SunColor;
                half _SunSize;
                half _CloudCoverage;
                half4 _CloudColor;
                half _StarVisibility;
                float _TimeOffset;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 viewDirWS : TEXCOORD0;
            };

            float Hash21(float2 p)
            {
                p = frac(p * float2(127.1, 311.7));
                p += dot(p, p + 19.19);
                return frac(p.x * p.y);
            }

            float Noise2D(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                float2 u = f * f * (3.0 - 2.0 * f);
                float a = Hash21(i);
                float b = Hash21(i + float2(1.0, 0.0));
                float c = Hash21(i + float2(0.0, 1.0));
                float d = Hash21(i + float2(1.0, 1.0));
                return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
            }

            half3 EvaluateStars(float3 dir, half visibility)
            {
                if (visibility <= 0.001 || dir.y <= 0.015)
                    return 0;

                float2 skyUV = dir.xz / (dir.y + 0.34);
                float2 grid = skyUV * 128.0;
                float2 id = floor(grid);
                float2 local = frac(grid) - 0.5;

                float rnd = Hash21(id);
                if (rnd < 0.956)
                    return 0;

                float2 starOffset = (float2(Hash21(id + 3.1), Hash21(id + 7.7)) - 0.5) * 0.62;
                float dist = length(local - starOffset);

                // Two-tier deterministic brightness from the same cell hash: crisp faint field + bright hero stars.
                bool isBright = rnd > 0.990;
                float radius = isBright ? 0.14 : 0.095;
                float core = smoothstep(radius, 0.015, dist);
                core = core * core + (isBright ? smoothstep(0.24, 0.04, dist) * 0.28 : 0.0);

                float phase = frac(_TimeOffset * (0.18 + rnd * 0.42) + rnd * 17.3) * 6.2831853;
                float twinkle = 0.78 + 0.22 * sin(phase);
                float horizonFade = smoothstep(0.015, 0.26, dir.y);
                float brightness = isBright ? 1.65 : 0.85;

                half tintSeed = (half)Hash21(id + 13.7);
                half3 tint = lerp(half3(0.76, 0.88, 1.0), half3(1.0, 0.94, 0.82), tintSeed);
                return tint * (half)(core * twinkle * horizonFade * brightness) * visibility;
            }

            Varyings SkyVert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.viewDirWS = input.positionOS.xyz;
                return output;
            }

            half4 SkyFrag(Varyings input) : SV_Target
            {
                float3 dir = normalize(input.viewDirWS);
                float3 sunDir = normalize(_SunDir.xyz);

                half up = (half)saturate(dir.y);
                half sunY = (half)sunDir.y;
                // Keep view-sun cosine in float so tight disc smoothsteps never stair-step in fp16.
                float sunDotF = saturate(dot(dir, sunDir));
                half sunDot = (half)sunDotF;
                half starVis = saturate(_StarVisibility);
                half coverage = saturate(_CloudCoverage);
                half clearAmt = 1.0h - smoothstep(0.32h, 0.88h, coverage);

                half dayAmt = saturate(1.0h - starVis * 1.4h) * smoothstep(-0.12h, 0.24h, sunY);
                half sunsetAmt = (1.0h - smoothstep(0.02h, 0.46h, abs(sunY))) * smoothstep(-0.22h, -0.02h, sunY) * (1.0h - starVis * 0.65h);

                // Vivid Mediterranean/Alpine azure zenith and turquoise-white horizon haze in clear daylight,
                // bridged through cool slate-teal at sunset so gradients stay golden amber with zero purple/pink wash.
                half3 zenithCol = lerp(_ZenithColor.rgb, half3(0.015h, 0.165h, 0.60h), 0.58h * dayAmt * clearAmt);
                zenithCol = lerp(zenithCol, half3(0.028h, 0.125h, 0.245h), sunsetAmt * 0.72h);
                zenithCol = lerp(zenithCol, half3(0.005h, 0.011h, 0.026h), starVis * 0.62h);

                half3 horizonCol = lerp(_HorizonColor.rgb, half3(0.39h, 0.71h, 0.84h), 0.48h * dayAmt * clearAmt);
                horizonCol = lerp(horizonCol, half3(0.94h, 0.44h, 0.09h), sunsetAmt * 0.78h);
                horizonCol = lerp(horizonCol, half3(0.018h, 0.036h, 0.072h), starVis * 0.55h);

                half gradient = sqrt(up);
                half3 sky = lerp(horizonCol, zenithCol, gradient);

                // Crisp atmospheric horizon bands tailored to day, golden amber sunset, and slate-navy night.
                half tightHorizon = exp(-abs((half)dir.y) * 9.0h);
                half wideHorizon = exp(-abs((half)dir.y) * 5.6h);
                half sd2 = sunDot * sunDot;
                half sd4 = sd2 * sd2;

                sky += half3(0.50h, 0.82h, 0.90h) * (tightHorizon * 0.20h * dayAmt * clearAmt);
                sky += half3(0.76h, 0.35h, 0.07h) * (wideHorizon * (0.26h + 0.74h * sd2) * sunsetAmt * (0.45h + 0.55h * clearAmt));
                sky += half3(0.020h, 0.042h, 0.082h) * (wideHorizon * 0.38h * starVis);

                // Subtle glowing sun halo and crisp solar disc (computed in float to prevent fp16 banding).
                half sunVisible = smoothstep(-0.08h, 0.05h, sunY) * (1.0h - coverage * 0.68h);
                float sunHaloWideF = sunDotF * sunDotF;
                sunHaloWideF *= sunHaloWideF;
                sunHaloWideF = sunHaloWideF * sunHaloWideF * sunDotF * sunDotF;
                float sunHaloTightF = pow(max(sunDotF, 0.0001), 120.0);
                half3 haloTint = lerp(half3(1.0h, 0.58h, 0.18h), _SunColor.rgb, saturate(dayAmt + 0.25h));
                sky += haloTint * ((half)(sunHaloWideF * 0.20 + sunHaloTightF * 0.62) * sunVisible);

                float sunSizeF = (float)_SunSize;
                float cosOuter = cos(sunSizeF * 1.05);
                float cosInner = cos(sunSizeF * 0.62);
                half sunDisc = (half)smoothstep(cosOuter, cosInner, sunDotF);
                sky += _SunColor.rgb * (sunDisc * 1.55h * sunVisible);

                // Crisp moon disc with delicate cool halo at night (float angular math avoids fp16 faceting).
                if (starVis > 0.001h && dir.y > 0.0)
                {
                    float moonDotF = saturate(dot(dir, -sunDir));
                    float moonHaloF = pow(max(moonDotF, 0.0001), 32.0) * 0.16;
                    float moonDiscF = smoothstep(cos(0.027), cos(0.017), moonDotF);
                    half moonFade = starVis * smoothstep(0.0h, 0.12h, up) * (1.0h - coverage * 0.78h);
                    sky += half3(0.76h, 0.85h, 0.98h) * ((half)(moonDiscF * 1.05 + moonHaloF) * moonFade);
                    sky += EvaluateStars(dir, starVis * (1.0h - coverage * 0.55h));
                }

                // Fast soft layered cumulus cloud bands (2 cheap noise octaves, no loops or matrix muls).
                if (dir.y > 0.01 && coverage > 0.005h)
                {
                    float2 cloudUV = dir.xz / (dir.y + 0.19);
                    float2 bankUV = cloudUV * float2(0.78, 1.32) + float2(_TimeOffset * 0.009, _TimeOffset * 0.003);

                    float c0 = Noise2D(bankUV);
                    float c1 = Noise2D(bankUV * 2.27 + float2(11.3, 6.7) + float2(_TimeOffset * 0.004, -_TimeOffset * 0.002));
                    float n = c0 * 0.66 + c1 * 0.34;

                    float threshold = lerp(0.80, 0.22, coverage);
                    float horizonFade = smoothstep(0.01, 0.20, dir.y);
                    half density = (half)(smoothstep(threshold, threshold + 0.22, n) * horizonFade);

                    if (density > 0.001h)
                    {
                        half lightAmt = (half)saturate((c0 - 0.32) * 1.35 + c1 * 0.28);
                        half3 cloudShade = lerp(horizonCol, zenithCol, 0.32h) * lerp(0.82h, 0.64h, coverage);
                        cloudShade = lerp(cloudShade, half3(0.28h, 0.18h, 0.13h), sunsetAmt * 0.60h);
                        cloudShade = lerp(cloudShade, half3(0.025h, 0.042h, 0.075h), starVis * 0.72h);

                        half3 cloudTop = lerp(_CloudColor.rgb, half3(1.0h, 0.99h, 0.97h), 0.30h * dayAmt * clearAmt);
                        cloudTop = lerp(cloudTop, half3(1.0h, 0.68h, 0.34h), sunsetAmt * 0.72h);
                        cloudTop = lerp(cloudTop, half3(0.14h, 0.19h, 0.29h), starVis * 0.72h);

                        half3 litCloud = lerp(cloudShade, cloudTop, lerp(0.30h, 1.0h, lightAmt));
                        half silverRim = (1.0h - density * 0.85h) * sd4;
                        litCloud += haloTint * (silverRim * 0.32h * sunVisible);

                        half cloudAlpha = density * lerp(0.72h, 0.94h, coverage);
                        sky = lerp(sky, litCloud, cloudAlpha);
                    }
                }

                // Soft valley blend below the horizon so distant terrain meets atmosphere cleanly.
                half groundMask = smoothstep(0.015h, -0.09h, (half)dir.y);
                half3 groundCol = lerp(horizonCol * 0.72h, _GroundColor.rgb, smoothstep(0.0h, -0.22h, (half)dir.y));
                half3 finalColor = lerp(sky, groundCol, groundMask);
                return half4(finalColor, 1.0h);
            }
            ENDHLSL
        }
    }

    FallBack Off
}
