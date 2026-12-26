using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using ZirveyeDogru.Core;
using ZirveyeDogru.Environment;
using ZirveyeDogru.Road;

/// <summary>
/// Standalone world dressing, terrain sculpting, safety-barrier collider wiring,
/// landmark architecture, and URP performance optimizer for "Zirveye Dogru".
/// Called from BuildGameScene.BuildAll().
/// </summary>
public static class WorldUpgradeBuilder
{
    private const string RpAssetPath = "Assets/Settings/PC_RPAsset.asset";
    private const string RendererAssetPath = "Assets/Settings/PC_Renderer.asset";
    private const string MatDir = "Assets/Materials";
    private const string BarrierPhysPath = "Assets/Materials/PHYS_BarrierSlide.physicMaterial";

    // =========================================================================
    // 1. URP GRAPHICS PIPELINE (SSAO, SSR, VOLUMETRIC FOG, SHADOWS, INSTANCING)
    // =========================================================================

    public static void OptimizeUrpForSmoothFps()
    {
        // PC_Renderer: keep Forward (0) and enable SSAO, SSR, and Global Volumetric Fog
        var rendererData = AssetDatabase.LoadAssetAtPath<ScriptableRendererData>(RendererAssetPath);
        if (rendererData != null)
        {
            var soRenderer = new SerializedObject(rendererData);
            SetIntProperty(soRenderer, "m_RenderingMode", 0);
            soRenderer.ApplyModifiedPropertiesWithoutUndo();

            EnsureRendererFeature<ScreenSpaceAmbientOcclusion>(rendererData, ssao =>
            {
                ssao.SetActive(true);
                var soFeat = new SerializedObject(ssao);
                SetBoolOrIntProperty(soFeat, "m_Active", true);
                var settings = soFeat.FindProperty("m_Settings");
                if (settings != null)
                {
                    SetBoolOrIntProperty(settings.FindPropertyRelative("Downsample"), true);
                    SetBoolOrIntProperty(settings.FindPropertyRelative("AfterOpaque"), false);
                    var inten = settings.FindPropertyRelative("Intensity");
                    if (inten != null) inten.floatValue = 0.55f;
                    var dirStr = settings.FindPropertyRelative("DirectLightingStrength");
                    if (dirStr != null) dirStr.floatValue = 0.25f;
                    var rad = settings.FindPropertyRelative("Radius");
                    if (rad != null) rad.floatValue = 0.42f;
                    var samp = settings.FindPropertyRelative("Samples");
                    if (samp != null) samp.intValue = 1;
                }
                soFeat.ApplyModifiedPropertiesWithoutUndo();
            });

            EnsureRendererFeature<ScreenSpaceReflectionRendererFeature>(rendererData, ssr =>
            {
                ssr.afterOpaque = true;
                ssr.SetActive(true);
                var soFeat = new SerializedObject(ssr);
                SetBoolOrIntProperty(soFeat, "m_Active", true);
                SetBoolOrIntProperty(soFeat, "afterOpaque", true);
                soFeat.ApplyModifiedPropertiesWithoutUndo();
            });

            EnsureRendererFeature<GlobalVolumetricFogFeature>(rendererData, fog =>
            {
                fog.fogShader = Shader.Find("Hidden/ZirveyeDogru/GlobalVolumetricFog");
                fog.enabledInGame = true;
                fog.globalIntensity = 0.72f;
                fog.SetActive(true);
                var soFeat = new SerializedObject(fog);
                SetBoolOrIntProperty(soFeat, "m_Active", true);
                SetBoolOrIntProperty(soFeat, "enabledInGame", true);
                SetFloatProperty(soFeat, "globalIntensity", 0.72f);
                var shProp = soFeat.FindProperty("fogShader");
                if (shProp != null) shProp.objectReferenceValue = fog.fogShader;
                soFeat.ApplyModifiedPropertiesWithoutUndo();
            });

            SyncRendererFeatureMap(rendererData);
            rendererData.SetDirty();
            EditorUtility.SetDirty(rendererData);
        }
        else
        {
            Debug.LogWarning($"[WorldUpgradeBuilder] Missing renderer asset at {RendererAssetPath}");
        }

        // PC_RPAsset: enable depth/opaque textures, probe blending/box projection, 3 shadow cascades
        var rpAsset = AssetDatabase.LoadAssetAtPath<ScriptableObject>(RpAssetPath);
        if (rpAsset != null)
        {
            var soRp = new SerializedObject(rpAsset);
            SetIntProperty(soRp, "m_HDRColorBufferPrecision", 1); // 64-bit RGBA16F prevents R11G11B10 NaN/cyan artifacts with SSR+Fog
            SetBoolOrIntProperty(soRp, "m_RequireDepthTexture", true);
            SetBoolOrIntProperty(soRp, "m_RequireOpaqueTexture", true);
            SetBoolOrIntProperty(soRp, "m_ReflectionProbeBlending", true);
            SetBoolOrIntProperty(soRp, "m_ReflectionProbeBoxProjection", true);
            SetIntProperty(soRp, "m_MainLightShadowmapResolution", 2048);
            SetIntProperty(soRp, "m_ShadowCascadeCount", 3);
            SetFloatProperty(soRp, "m_ShadowDistance", 110f);
            SetIntProperty(soRp, "m_SoftShadowQuality", 2);
            SetIntProperty(soRp, "m_AdditionalLightsShadowmapResolution", 512);
            SetBoolOrIntProperty(soRp, "m_AdditionalLightShadowsSupported", false);
            SetBoolOrIntProperty(soRp, "m_EnableLODCrossFade", false);
            SetBoolOrIntProperty(soRp, "m_SupportDataDrivenLensFlare", false);
            SetBoolOrIntProperty(soRp, "m_SupportScreenSpaceLensFlare", false);
            SetIntProperty(soRp, "m_PrefilterScreenSpaceOcclusion", 0);
            SetIntProperty(soRp, "m_PrefilterScreenSpaceReflection", 0);
            soRp.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(rpAsset);
        }
        else
        {
            Debug.LogWarning($"[WorldUpgradeBuilder] Missing RP asset at {RpAssetPath}");
        }

        // Enable GPU instancing on every material in Assets/Materials/
        string[] matGuids = AssetDatabase.FindAssets("t:Material", new[] { MatDir });
        int instancedCount = 0;
        for (int i = 0; i < matGuids.Length; i++)
        {
            string p = AssetDatabase.GUIDToAssetPath(matGuids[i]);
            var mat = AssetDatabase.LoadAssetAtPath<Material>(p);
            if (mat == null) continue;
            if (!mat.enableInstancing)
            {
                mat.enableInstancing = true;
                EditorUtility.SetDirty(mat);
            }
            instancedCount++;
        }

        AssetDatabase.SaveAssets();
        Debug.Log($"[WorldUpgradeBuilder] URP configured (Forward, SSAO, SSR, VolumetricFog, 3 cascades/110m) | Instancing on {instancedCount} materials.");
    }

    public static void BuildReflectionProbesAndGI(CourseSpline course, Transform lightingRoot)
    {
        if (course == null || lightingRoot == null) return;
        RemoveChildIfExists(lightingRoot, "ReflectionProbes");

        var root = new GameObject("ReflectionProbes").transform;
        root.SetParent(lightingRoot, false);

        Vector3 midBridge = GetZoneMidpoint(course, RouteZone.Kopru, course.SampleAtDistance(course.TotalLength * 0.30f).position);
        Vector3 midTunnel = GetZoneMidpoint(course, RouteZone.Tunel, course.SampleAtDistance(course.TotalLength * 0.45f).position);
        Vector3 midHairpin = GetZoneMidpoint(course, RouteZone.VirajliDag, course.SampleAtDistance(course.TotalLength * 0.72f).position);

        var probeDefs = new[]
        {
            ("Probe_CityHighway", course.SampleAtDistance(120f).position + Vector3.up * 6f, new Vector3(180f, 48f, 240f), 1.05f),
            ("Probe_ValleyBridge", midBridge + Vector3.up * 8f, new Vector3(160f, 70f, 260f), 1.05f),
            ("Probe_TunnelInterior", midTunnel + Vector3.up * 3.5f, new Vector3(40f, 16f, 220f), 0.85f),
            ("Probe_SnowHairpin", midHairpin + Vector3.up * 7f, new Vector3(220f, 65f, 220f), 1.08f),
            ("Probe_SummitPlateau", course.SummitPosition + Vector3.up * 8f, new Vector3(150f, 55f, 150f), 1.10f),
        };

        for (int i = 0; i < probeDefs.Length; i++)
        {
            var (name, pos, size, intensity) = probeDefs[i];
            var go = new GameObject(name);
            go.transform.SetParent(root, false);
            go.transform.position = pos;

            var probe = go.AddComponent<ReflectionProbe>();
            probe.mode = ReflectionProbeMode.Realtime;
            probe.refreshMode = ReflectionProbeRefreshMode.OnAwake;
            probe.timeSlicingMode = ReflectionProbeTimeSlicingMode.AllFacesAtOnce;
            probe.resolution = 128;
            probe.hdr = true;
            probe.boxProjection = true;
            probe.size = size;
            probe.blendDistance = 12f;
            probe.intensity = intensity;
            probe.farClipPlane = 450f;
            probe.shadowDistance = 60f;
        }

        RenderSettings.defaultReflectionMode = DefaultReflectionMode.Skybox;
        RenderSettings.defaultReflectionResolution = 128;
        RenderSettings.reflectionIntensity = 1.0f;
        DynamicGI.UpdateEnvironment();
    }

    private static Vector3 GetZoneMidpoint(CourseSpline course, RouteZone zone, Vector3 fallback)
    {
        var list = course.Samples.Where(s => s.zone == zone).ToList();
        if (list.Count == 0) return fallback;
        return list[list.Count / 2].position;
    }

    private static T EnsureRendererFeature<T>(ScriptableRendererData rendererData, Action<T> configure) where T : ScriptableRendererFeature
    {
        T feat = null;
        for (int i = 0; i < rendererData.rendererFeatures.Count; i++)
        {
            if (rendererData.rendererFeatures[i] is T existing)
            {
                feat = existing;
                break;
            }
        }
        if (feat == null)
        {
            feat = ScriptableObject.CreateInstance<T>();
            feat.name = typeof(T).Name;
            AssetDatabase.AddObjectToAsset(feat, rendererData);
            rendererData.rendererFeatures.Add(feat);
        }
        configure?.Invoke(feat);
        feat.Create();
        EditorUtility.SetDirty(feat);
        return feat;
    }

    private static void SyncRendererFeatureMap(ScriptableRendererData rendererData)
    {
        var so = new SerializedObject(rendererData);
        var featsProp = so.FindProperty("m_RendererFeatures");
        var mapProp = so.FindProperty("m_RendererFeatureMap");
        if (featsProp == null || mapProp == null) return;

        mapProp.arraySize = featsProp.arraySize;
        for (int i = 0; i < featsProp.arraySize; i++)
        {
            var obj = featsProp.GetArrayElementAtIndex(i).objectReferenceValue;
            long localId = 0;
            if (obj != null)
                AssetDatabase.TryGetGUIDAndLocalFileIdentifier(obj, out _, out localId);
            mapProp.GetArrayElementAtIndex(i).longValue = localId;
        }
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    // =========================================================================
    // 2. HIGH-DETAIL SCULPTED 140x140 ALPINE TERRAIN + RIVER GORGE + HERO PEAK
    // =========================================================================

    public static GameObject BuildHighDetailTerrain(CourseSpline course, Material terrainMat, Transform parent)
    {
        RemoveChildIfExists(parent, "Terrain_World");
        RemoveChildIfExists(parent, "AlpineRiver");
        RemoveChildIfExists(parent, "SafetyCatchFloor");

        var samples = course.Samples;
        int sCount = samples.Count;

        // Flatten spline arrays for fast cache-friendly distance checks
        var sPos = new Vector3[sCount];
        var sWidth = new float[sCount];
        var sZone = new RouteZone[sCount];

        float minX = float.MaxValue, maxX = float.MinValue;
        float minZ = float.MaxValue, maxZ = float.MinValue;
        float minKopruZ = float.MaxValue, maxKopruZ = float.MinValue;
        float kopruCenterX = 720f;
        float kopruSumX = 0f;
        int kopruCount = 0;

        for (int i = 0; i < sCount; i++)
        {
            var sp = samples[i].position;
            sPos[i] = sp;
            sWidth[i] = samples[i].width;
            sZone[i] = samples[i].zone;

            if (sp.x < minX) minX = sp.x;
            if (sp.x > maxX) maxX = sp.x;
            if (sp.z < minZ) minZ = sp.z;
            if (sp.z > maxZ) maxZ = sp.z;

            if (samples[i].zone == RouteZone.Kopru)
            {
                kopruSumX += sp.x;
                kopruCount++;
                if (sp.z < minKopruZ) minKopruZ = sp.z;
                if (sp.z > maxKopruZ) maxKopruZ = sp.z;
            }
        }
        if (kopruCount > 0) kopruCenterX = kopruSumX / kopruCount;

        const float pad = 280f;
        minX -= pad; maxX += pad;
        minZ -= pad; maxZ += pad;

        const int nx = 140;
        const int nz = 140;
        int stride = nx + 1;
        int vertCount = (nx + 1) * (nz + 1);

        var heights = new float[vertCount];
        var nearestDist = new float[vertCount];
        var nearestRoadY = new float[vertCount];
        var nearestHalfW = new float[vertCount];
        var nearestZone = new RouteZone[vertCount];
        var worldX = new float[vertCount];
        var worldZ = new float[vertCount];

        Vector3 summitPos = course.SummitPosition;

        // Hero mountain peaks framed straight ahead down the starting highway skyline (+Z from X=0, Z=0..225)
        // All safely >400m from any road segment while clearly visible within the 950m camera far clip plane.
        var heroPeaks = new[]
        {
            // (centerX, centerZ, radius, sharpness)
            new Vector4(-18f, 755f, 270f, 1.45f),   // Primary hero snow-capped vista peak
            new Vector4(-185f, 680f, 210f, 1.55f),  // West flanking spire
            new Vector4(210f, 785f, 225f, 1.50f),   // East flanking ridge peak
            new Vector4(1080f, 1710f, 260f, 1.40f), // Summit backdrop peak W
            new Vector4(1505f, 1625f, 270f, 1.35f), // Summit backdrop peak E
            new Vector4(1340f, 1750f, 230f, 1.45f), // Summit rear massif
            new Vector4(690f, 1140f, 210f, 1.55f),  // Hairpin valley western peak
        };
        var heroPeakHeights = new[] { 245f, 175f, 182f, 240f, 260f, 215f, 155f };

        for (int iz = 0; iz <= nz; iz++)
        {
            float tz = iz / (float)nz;
            float wz = Mathf.Lerp(minZ, maxZ, tz);

            for (int ix = 0; ix <= nx; ix++)
            {
                float tx = ix / (float)nx;
                float wx = Mathf.Lerp(minX, maxX, tx);
                int idx = iz * stride + ix;
                worldX[idx] = wx;
                worldZ[idx] = wz;

                // Coarse spline scan (stride 3) + local refinement (+-3)
                int bestIdx = 0;
                float bestD2 = float.MaxValue;
                for (int s = 0; s < sCount; s += 3)
                {
                    float dx = wx - sPos[s].x;
                    float dz = wz - sPos[s].z;
                    float d2 = dx * dx + dz * dz;
                    if (d2 < bestD2)
                    {
                        bestD2 = d2;
                        bestIdx = s;
                    }
                }
                int rStart = Mathf.Max(0, bestIdx - 3);
                int rEnd = Mathf.Min(sCount - 1, bestIdx + 3);
                for (int s = rStart; s <= rEnd; s++)
                {
                    float dx = wx - sPos[s].x;
                    float dz = wz - sPos[s].z;
                    float d2 = dx * dx + dz * dz;
                    if (d2 < bestD2)
                    {
                        bestD2 = d2;
                        bestIdx = s;
                    }
                }

                float dist = Mathf.Sqrt(bestD2);
                float roadY = sPos[bestIdx].y;
                float hw = sWidth[bestIdx] * 0.5f;
                RouteZone zone = sZone[bestIdx];

                nearestDist[idx] = dist;
                nearestRoadY[idx] = roadY;
                nearestHalfW[idx] = hw;
                nearestZone[idx] = zone;

                float ridgeNoise = SampleAlpineFbm(wx, wz);
                float detailNoise = (Mathf.PerlinNoise(wx * 0.019f + 41f, wz * 0.019f + 17f) - 0.5f) * 14f;

                float h;
                if (zone == RouteZone.Otoban || zone == RouteZone.Sehir)
                {
                    // Wide flat valley corridor right beside highway/city, easing gently into low foothills
                    float padFlat = hw + 14f;
                    float blend = Smooth01(Mathf.InverseLerp(padFlat, padFlat + 85f, dist));
                    float foothill = (ridgeNoise * 26f + detailNoise * 0.5f) * 0.55f;
                    h = Mathf.Lerp(roadY - 0.65f, roadY - 2.0f + foothill, blend);
                }
                else if (zone == RouteZone.Kopru)
                {
                    // Dramatic carved gorge under bridge
                    float gorgeBlend = 1f - Smooth01(Mathf.InverseLerp(45f, 125f, dist));
                    float bankBlend = Smooth01(Mathf.InverseLerp(30f, 105f, dist));
                    float floorY = Mathf.Min(roadY - 26f, -12.5f);
                    float rimY = roadY + 12f + ridgeNoise * 38f + detailNoise;
                    h = Mathf.Lerp(rimY, floorY, gorgeBlend * (1f - bankBlend * 0.45f));
                }
                else if (zone == RouteZone.Tunel)
                {
                    // Keep tunnel bore strictly clear inside hw + 11f, flank sharply with rocky mountain shoulders
                    float innerClear = hw + 11f;
                    float shoulderBlend = Smooth01(Mathf.InverseLerp(innerClear, innerClear + 46f, dist));
                    float shoulderH = roadY + 16f + ridgeNoise * 44f + detailNoise;
                    h = Mathf.Lerp(roadY - 1.35f, shoulderH, shoulderBlend);
                }
                else if (zone == RouteZone.Zirve)
                {
                    // Flat summit plateau apron dropping into scenic alpine vistas
                    float summitDist = Vector2.Distance(new Vector2(wx, wz), new Vector2(summitPos.x, summitPos.z));
                    float plateauBlend = Smooth01(Mathf.InverseLerp(36f, 92f, summitDist));
                    float outerSlope = summitPos.y - 12f + ridgeNoise * 32f + detailNoise;
                    h = Mathf.Lerp(summitPos.y - 0.85f, outerSlope, plateauBlend);
                }
                else
                {
                    // DagEtegi & VirajliDag: smooth multi-ridge alpine slopes without harsh vertical grey cliffs at road edge
                    float roadPad = hw + 4.4f;
                    float flareWidth = zone == RouteZone.VirajliDag ? 68f : 62f;
                    float blend = Smooth01(Mathf.InverseLerp(roadPad, roadPad + flareWidth, dist));
                    float drop = zone == RouteZone.VirajliDag ? -1.4f : -0.85f;
                    float slopeH = roadY - 4.5f + ridgeNoise * 56f + detailNoise;
                    h = Mathf.Lerp(roadY + drop, slopeH, blend);
                }

                // Carve continuous winding river canyon North-South beneath Kopru
                float riverX = RiverCenterX(wz, kopruCenterX);
                float riverLat = Mathf.Abs(wx - riverX);
                float riverZMask = Smooth01(Mathf.InverseLerp(70f, 185f, wz))
                                 * (1f - Smooth01(Mathf.InverseLerp(565f, 695f, wz)));
                if (riverZMask > 0.001f && riverLat < 120f)
                {
                    float cutMask = (1f - Smooth01(Mathf.InverseLerp(26f, 118f, riverLat))) * riverZMask;
                    float riverBedY = -12.5f + (riverLat > 26f ? Smooth01((riverLat - 26f) / 92f) * 4.5f : 0f);
                    // Only carve down when far from non-bridge city roads
                    float safeFromLowRoad = (zone == RouteZone.Kopru) ? 1f : Smooth01(Mathf.InverseLerp(hw + 14f, hw + 46f, dist));
                    h = Mathf.Lerp(h, Mathf.Min(h, riverBedY), cutMask * safeFromLowRoad);
                }

                // Outer scenic alpine rim bowl
                float rimFactor = Smooth01(Mathf.InverseLerp(85f, 250f, dist));
                h += rimFactor * rimFactor * (26f + ridgeNoise * 68f);

                // Sculpt dramatic hero snow-capped vista peaks (smoothly masked away from any road)
                float peakMask = Smooth01(Mathf.InverseLerp(hw + 32f, hw + 135f, dist));
                if (peakMask > 0.001f)
                {
                    float peakAdd = 0f;
                    for (int p = 0; p < heroPeaks.Length; p++)
                    {
                        var pk = heroPeaks[p];
                        float dx = wx - pk.x;
                        float dz = wz - pk.y;
                        float d = Mathf.Sqrt(dx * dx + dz * dz);
                        if (d < pk.z)
                        {
                            float t = 1f - d / pk.z;
                            float facet = 0.78f + 0.34f * SampleAlpineFbm(wx * 1.6f + p * 37f, wz * 1.6f + p * 19f);
                            float contrib = Mathf.Pow(t, pk.w) * heroPeakHeights[p] * facet;
                            if (contrib > peakAdd) peakAdd = contrib;
                        }
                    }
                    h += peakAdd * peakMask;
                }

                heights[idx] = h;
            }
        }

        // Two gentle smoothing passes on off-road slopes so mountain ridges look sculpted & natural
        var tempH = new float[vertCount];
        for (int pass = 0; pass < 2; pass++)
        {
            Array.Copy(heights, tempH, vertCount);
            for (int iz = 1; iz < nz; iz++)
            {
                for (int ix = 1; ix < nx; ix++)
                {
                    int idx = iz * stride + ix;
                    if (nearestDist[idx] < nearestHalfW[idx] + 9f) continue;

                    float avg = (tempH[idx] * 2f
                               + tempH[idx - 1] + tempH[idx + 1]
                               + tempH[idx - stride] + tempH[idx + stride]) / 6f;
                    float smoothWeight = nearestDist[idx] < nearestHalfW[idx] + 35f ? 0.55f : 0.35f;
                    heights[idx] = Mathf.Lerp(tempH[idx], avg, smoothWeight);
                }
            }
        }

        // Final mathematical road/bridge/tunnel clearance guarantee: ZERO terrain ever touches asphalt!
        for (int i = 0; i < vertCount; i++)
        {
            float d = nearestDist[i];
            float hw = nearestHalfW[i];
            RouteZone z = nearestZone[i];
            float rY = nearestRoadY[i];

            if (z == RouteZone.Kopru && d < hw + 18f)
            {
                heights[i] = Mathf.Min(heights[i], rY - 22f);
            }
            else if (z == RouteZone.Tunel && d < hw + 10.5f)
            {
                heights[i] = Mathf.Min(heights[i], rY - 1.30f);
            }
            else if (d < hw + 4.2f)
            {
                heights[i] = Mathf.Min(heights[i], rY - 0.65f);
            }
            else if (d < hw + 11f)
            {
                float cap = Mathf.Lerp(rY - 0.65f, rY + 2.8f, Smooth01((d - (hw + 4.2f)) / 6.8f));
                heights[i] = Mathf.Min(heights[i], cap);
            }

            // Summit plaza apron safety clamp
            float sDist = Vector2.Distance(new Vector2(worldX[i], worldZ[i]), new Vector2(summitPos.x, summitPos.z));
            if (sDist < 34f)
            {
                heights[i] = Mathf.Min(heights[i], summitPos.y - 0.72f);
            }
        }

        var verts = new Vector3[vertCount];
        var uvs = new Vector2[vertCount];
        for (int i = 0; i < vertCount; i++)
        {
            verts[i] = new Vector3(worldX[i], heights[i], worldZ[i]);
            uvs[i] = new Vector2(worldX[i] * 0.025f, worldZ[i] * 0.025f);
        }

        var tris = new int[nx * nz * 6];
        int tIdx = 0;
        for (int iz = 0; iz < nz; iz++)
        {
            for (int ix = 0; ix < nx; ix++)
            {
                int i0 = iz * stride + ix;
                int i1 = i0 + 1;
                int i2 = i0 + stride;
                int i3 = i2 + 1;
                tris[tIdx++] = i0; tris[tIdx++] = i2; tris[tIdx++] = i1;
                tris[tIdx++] = i1; tris[tIdx++] = i2; tris[tIdx++] = i3;
            }
        }

        var mesh = new Mesh { name = "SM_Terrain_Alpine_140x140", indexFormat = IndexFormat.UInt32 };
        mesh.SetVertices(verts);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateTangents();
        mesh.RecalculateBounds();

        var go = new GameObject("Terrain_World");
        go.transform.SetParent(parent, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = terrainMat;
        mr.shadowCastingMode = ShadowCastingMode.Off; // Save shadowmap texels & GPU cost
        mr.receiveShadows = true;
        go.AddComponent<MeshCollider>().sharedMesh = mesh;
        GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic);

        // Shimmering alpine river ribbon flowing right beneath the Kopru bridge gorge
        BuildAlpineRiverRibbon(parent, kopruCenterX);

        // Huge invisible safety catch floor far below the world
        var catchGo = new GameObject("SafetyCatchFloor");
        catchGo.transform.SetParent(parent, false);
        float midX = (minX + maxX) * 0.5f;
        float midZ = (minZ + maxZ) * 0.5f;
        catchGo.transform.position = new Vector3(midX, -32f, midZ);
        var box = catchGo.AddComponent<BoxCollider>();
        box.size = new Vector3((maxX - minX) + 500f, 4f, (maxZ - minZ) + 500f);

        return go;
    }

    private static float RiverCenterX(float wz, float kopruCenterX)
    {
        return kopruCenterX + Mathf.Sin(wz * 0.011f) * 34f + Mathf.Cos(wz * 0.0055f) * 16f;
    }

    private static void BuildAlpineRiverRibbon(Transform parent, float kopruCenterX)
    {
        const int segs = 44;
        const float zStart = 110f;
        const float zEnd = 640f;
        const float halfWidth = 36f;
        const float waterY = -5.5f;

        var verts = new Vector3[(segs + 1) * 2];
        var uvs = new Vector2[verts.Length];
        var tris = new int[segs * 6];

        for (int i = 0; i <= segs; i++)
        {
            float tz = i / (float)segs;
            float wz = Mathf.Lerp(zStart, zEnd, tz);
            float cx = RiverCenterX(wz, kopruCenterX);

            verts[i * 2] = new Vector3(cx - halfWidth, waterY, wz);
            verts[i * 2 + 1] = new Vector3(cx + halfWidth, waterY, wz);
            uvs[i * 2] = new Vector2(0f, tz * 10f);
            uvs[i * 2 + 1] = new Vector2(1f, tz * 10f);
        }

        int ti = 0;
        for (int i = 0; i < segs; i++)
        {
            int a = i * 2;
            int b = a + 1;
            int c = a + 2;
            int d = a + 3;
            tris[ti++] = a; tris[ti++] = c; tris[ti++] = b;
            tris[ti++] = b; tris[ti++] = c; tris[ti++] = d;
        }

        var mesh = new Mesh { name = "SM_AlpineRiver_Ribbon" };
        mesh.SetVertices(verts);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();

        var waterMat = GetOrCreateLitMaterial(
            "MAT_Nehir_Su",
            new Color(0.08f, 0.34f, 0.44f, 1f),
            metallic: 0.24f,
            smoothness: 0.91f,
            bumpTexPath: "Assets/Textures/TEX_Kar_Normal.png",
            bumpScale: 0.20f,
            texScale: new Vector2(4f, 12f)
        );

        var riverGo = new GameObject("AlpineRiver");
        riverGo.transform.SetParent(parent, false);
        riverGo.AddComponent<MeshFilter>().sharedMesh = mesh;
        var mr = riverGo.AddComponent<MeshRenderer>();
        mr.sharedMaterial = waterMat;
        mr.shadowCastingMode = ShadowCastingMode.Off;
        mr.receiveShadows = true;
    }

    // =========================================================================
    // 3. INVISIBLE LOW-FRICTION SAFETY BARRIER COLLIDERS
    // =========================================================================

    public static void BuildSafetyBarrierColliders(CourseMeshResult roadResult, Transform roadRoot)
    {
        if (roadResult == null || roadRoot == null) return;

        var physMat = GetOrCreateBarrierPhysMaterial();

        // Also apply low-friction slide material to visible guardrail MeshColliders
        foreach (var childName in new[] { "Course_Guardrail_L", "Course_Guardrail_R" })
        {
            var g = roadRoot.Find(childName);
            if (g != null && g.TryGetComponent<MeshCollider>(out var gmc))
            {
                gmc.sharedMaterial = physMat;
            }
        }

        var wallBindings = new[]
        {
            ("SafetyWall_Left", "safetyWallLeft"),
            ("SafetyWall_Right", "safetyWallRight"),
            ("SafetyWall_StartCap", "startCapWall"),
        };

        int attached = 0;
        for (int i = 0; i < wallBindings.Length; i++)
        {
            var (goName, memberName) = wallBindings[i];
            RemoveChildIfExists(roadRoot, goName);

            var mesh = TryGetMember<Mesh>(roadResult, memberName);
            if (mesh == null || mesh.vertexCount == 0)
            {
                Debug.LogWarning($"[WorldUpgradeBuilder] CourseMeshResult.{memberName} is null or empty — skipped {goName}.");
                continue;
            }

            var go = new GameObject(goName);
            go.transform.SetParent(roadRoot, false);
            var mc = go.AddComponent<MeshCollider>();
            mc.sharedMesh = mesh;
            mc.convex = false;
            mc.sharedMaterial = physMat;
            GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic);
            attached++;
        }

        Debug.Log($"[WorldUpgradeBuilder] Safety barrier colliders attached: {attached}/3 using {BarrierPhysPath}");
    }

    private static PhysicsMaterial GetOrCreateBarrierPhysMaterial()
    {
        var pm = AssetDatabase.LoadAssetAtPath<PhysicsMaterial>(BarrierPhysPath);
        if (pm == null)
        {
            pm = new PhysicsMaterial("PHYS_BarrierSlide");
            AssetDatabase.CreateAsset(pm, BarrierPhysPath);
        }
        pm.dynamicFriction = 0.04f;
        pm.staticFriction = 0.04f;
        pm.bounciness = 0.02f;
        pm.frictionCombine = PhysicsMaterialCombine.Minimum;
        pm.bounceCombine = PhysicsMaterialCombine.Minimum;
        EditorUtility.SetDirty(pm);
        AssetDatabase.SaveAssets();
        return pm;
    }

    // =========================================================================
    // 4. LANDMARK UPGRADES (Bridge Towers, Chevrons, Chalet, Groves, Rocks, Tunnel)
    // =========================================================================

    public static void BuildLandmarkUpgrades(
        CourseSpline course,
        CourseMeshResult roadResult,
        Transform envRoot,
        Transform roadRoot,
        Dictionary<string, Material> mats)
    {
        RemoveChildIfExists(roadRoot, "LandmarkUpgrades_Road");
        RemoveChildIfExists(envRoot, "LandmarkUpgrades_Env");

        var roadUp = new GameObject("LandmarkUpgrades_Road").transform;
        roadUp.SetParent(roadRoot, false);
        var envUp = new GameObject("LandmarkUpgrades_Env").transform;
        envUp.SetParent(envRoot, false);

        var steelMat = GetMat(mats, "steel", Color.gray, 0.8f, 0.55f);
        var concreteMat = GetMat(mats, "concrete", new Color(0.56f, 0.57f, 0.58f), 0f, 0.25f);
        var accentMat = GetMat(mats, "accent", new Color(0.95f, 0.42f, 0.14f), 0.1f, 0.55f);
        var rockMat = GetMat(mats, "rock", new Color(0.32f, 0.34f, 0.37f), 0f, 0.16f);
        var snowMat = GetMat(mats, "snow", new Color(0.92f, 0.94f, 0.97f), 0f, 0.22f);
        var roofMat = GetMat(mats, "binaRoof", new Color(0.20f, 0.22f, 0.26f), 0.12f, 0.24f);

        var cableMat = GetOrCreateLitMaterial(
            "MAT_Kopru_Kablo",
            new Color(0.84f, 0.90f, 0.96f),
            metallic: 0.65f,
            smoothness: 0.72f,
            emission: new Color(0.60f, 0.78f, 0.98f) * 1.15f
        );
        var chevronBackMat = GetOrCreateLitMaterial("MAT_Chevron_Zemin", new Color(0.08f, 0.085f, 0.095f), 0.1f, 0.35f);
        var chevronArrowMat = GetOrCreateLitMaterial(
            "MAT_Chevron_Ok",
            new Color(1.0f, 0.52f, 0.08f),
            0f,
            0.6f,
            emission: new Color(1.0f, 0.48f, 0.06f) * 2.2f
        );
        var chaletWoodMat = GetOrCreateLitMaterial(
            "MAT_Ahsap_Cale",
            new Color(0.46f, 0.26f, 0.13f),
            0f,
            0.22f,
            bumpTexPath: "Assets/Textures/TEX_Kabuk_Normal.png",
            bumpScale: 0.55f,
            texScale: new Vector2(3f, 2f)
        );
        var chaletGlowMat = GetOrCreateLitMaterial(
            "MAT_Cale_Pencere",
            new Color(1.0f, 0.80f, 0.42f),
            0f,
            0.65f,
            emission: new Color(1.0f, 0.68f, 0.25f) * 2.6f
        );

        BuildBridgeCableTowers(course, roadUp, steelMat, concreteMat, accentMat, cableMat);
        BuildHairpinChevronSigns(course, roadResult, roadUp, steelMat, chevronBackMat, chevronArrowMat);
        BuildTunnelPortals(course, roadUp, concreteMat, rockMat, chevronBackMat, chevronArrowMat);
        BuildSummitSkiChalet(course, envUp, rockMat, chaletWoodMat, roofMat, snowMat, chaletGlowMat, accentMat, steelMat);
        BuildCityCurbBollards(course, roadUp, concreteMat, accentMat, chevronArrowMat);
        Physics.SyncTransforms();
        BuildExtraAlpineForestGroves(course, envUp, mats);
        BuildSlopeRockClusters(course, envUp, mats);

        AssetDatabase.SaveAssets();
        Debug.Log("[WorldUpgradeBuilder] Landmark upgrades built cleanly (bridge towers, chevrons, tunnel portals, summit chalet, curbs, groves, rocks).");
    }

    private static void BuildBridgeCableTowers(
        CourseSpline course,
        Transform parent,
        Material steelMat,
        Material concreteMat,
        Material accentMat,
        Material cableMat)
    {
        var bridgeRoot = new GameObject("BridgeCableTowers").transform;
        bridgeRoot.SetParent(parent, false);

        var bridgeSamples = course.Samples.Where(s => s.zone == RouteZone.Kopru).ToList();
        if (bridgeSamples.Count < 4) return;

        float dStart = bridgeSamples[0].distance;
        float dEnd = bridgeSamples[bridgeSamples.Count - 1].distance;

        // Underside longitudinal steel girders along bridge span
        for (float d = dStart; d < dEnd - 10f; d += 12f)
        {
            var s0 = course.SampleAtDistance(d);
            var s1 = course.SampleAtDistance(Mathf.Min(d + 12f, dEnd));
            float hw = s0.width * 0.5f;
            foreach (float side in new[] { -1f, 1f })
            {
                Vector3 a = s0.position + s0.right * (side * (hw - 0.8f)) - Vector3.up * 1.9f;
                Vector3 b = s1.position + s1.right * (side * (hw - 0.8f)) - Vector3.up * 1.9f;
                CreateBeam(bridgeRoot, "BridgeGirder", a, b, 0.72f, steelMat, false);
            }
        }

        // Two iconic A-frame cable-stayed pylons at 28% and 72% across the bridge
        foreach (float frac in new[] { 0.28f, 0.72f })
        {
            float dPylon = Mathf.Lerp(dStart, dEnd, frac);
            var s = course.SampleAtDistance(dPylon);
            var flatFwd = Vector3.ProjectOnPlane(s.forward, Vector3.up).normalized;
            var flatRight = Vector3.Cross(Vector3.up, flatFwd).normalized;
            float hw = s.width * 0.5f;

            var pylonGo = new GameObject($"BridgePylon_{Mathf.RoundToInt(frac * 100)}");
            pylonGo.transform.SetParent(bridgeRoot, false);

            float legBaseY = s.position.y - 26f;
            float deckY = s.position.y;
            float apexY = deckY + 25.5f;

            Vector3 footL = s.position - flatRight * (hw + 2.8f); footL.y = legBaseY;
            Vector3 footR = s.position + flatRight * (hw + 2.8f); footR.y = legBaseY;
            Vector3 deckL = s.position - flatRight * (hw + 2.4f); deckL.y = deckY + 0.5f;
            Vector3 deckR = s.position + flatRight * (hw + 2.4f); deckR.y = deckY + 0.5f;
            Vector3 apexL = s.position - flatRight * 2.1f; apexL.y = apexY;
            Vector3 apexR = s.position + flatRight * 2.1f; apexR.y = apexY;

            // Concrete canyon footings + A-frame steel legs (outside roadway!)
            CreateBeam(pylonGo.transform, "PierL", footL, deckL, 1.85f, concreteMat, false);
            CreateBeam(pylonGo.transform, "PierR", footR, deckR, 1.85f, concreteMat, false);
            CreateBeam(pylonGo.transform, "LegL", deckL, apexL, 1.15f, steelMat, true);
            CreateBeam(pylonGo.transform, "LegR", deckR, apexR, 1.15f, steelMat, true);

            // Overhead portal beams (>= 9.5m clearance for chase camera!)
            Vector3 crossLowL = Vector3.Lerp(deckL, apexL, 0.38f);
            Vector3 crossLowR = Vector3.Lerp(deckR, apexR, 0.38f);
            Vector3 crossTopL = Vector3.Lerp(deckL, apexL, 0.88f);
            Vector3 crossTopR = Vector3.Lerp(deckR, apexR, 0.88f);
            CreateBeam(pylonGo.transform, "CrossLow", crossLowL, crossLowR, 0.90f, steelMat, false);
            CreateBeam(pylonGo.transform, "CrossTop", crossTopL, crossTopR, 1.05f, steelMat, false);

            // Glowing orange aviation beacon at top
            var beacon = GameObject.CreatePrimitive(PrimitiveType.Cube);
            beacon.name = "PylonBeacon";
            beacon.transform.SetParent(pylonGo.transform, false);
            beacon.transform.position = (apexL + apexR) * 0.5f + Vector3.up * 0.65f;
            beacon.transform.rotation = Quaternion.LookRotation(flatFwd, Vector3.up);
            beacon.transform.localScale = new Vector3(4.2f, 0.35f, 0.65f);
            UnityEngine.Object.DestroyImmediate(beacon.GetComponent<Collider>());
            var bmr = beacon.GetComponent<MeshRenderer>();
            bmr.sharedMaterial = accentMat;
            bmr.shadowCastingMode = ShadowCastingMode.Off;

            // Fan of 6 taut stay cables on each side (fore + aft)
            float[] offsets = { -42f, -29f, -16f, 16f, 29f, 42f };
            for (int c = 0; c < offsets.Length; c++)
            {
                float dAnchor = Mathf.Clamp(dPylon + offsets[c], dStart + 4f, dEnd - 4f);
                var sa = course.SampleAtDistance(dAnchor);
                float ahw = sa.width * 0.5f;
                float hFrac = Mathf.Lerp(0.62f, 0.95f, Mathf.Abs(offsets[c]) / 42f);

                foreach (float side in new[] { -1f, 1f })
                {
                    Vector3 towerPt = Vector3.Lerp(side < 0 ? deckL : deckR, side < 0 ? apexL : apexR, hFrac);
                    Vector3 deckPt = sa.position + sa.right * (side * (ahw + 1.35f)) + Vector3.up * 0.9f;
                    CreateBeam(pylonGo.transform, "StayCable", towerPt, deckPt, 0.14f, cableMat, false);
                }
            }
        }
    }

    private static void BuildHairpinChevronSigns(
        CourseSpline course,
        CourseMeshResult roadResult,
        Transform parent,
        Material steelMat,
        Material backMat,
        Material arrowMat)
    {
        var signRoot = new GameObject("HairpinChevrons").transform;
        signRoot.SetParent(parent, false);

        var anchors = ExtractChevronAnchors(roadResult);
        if (anchors.Count == 0)
        {
            // Clean automatic fallback along high-curvature mountain turns
            float lastD = -100f;
            var samples = course.Samples;
            for (int i = 2; i < samples.Count - 2; i++)
            {
                var s = samples[i];
                if (s.zone != RouteZone.VirajliDag && s.zone != RouteZone.DagEtegi) continue;
                if (s.curvature < 0.022f || s.distance - lastD < 11.5f) continue;

                // Determine outer edge of curve using cross product of prev->next flat tangents
                Vector3 prevF = Vector3.ProjectOnPlane(samples[i - 2].forward, Vector3.up).normalized;
                Vector3 nextF = Vector3.ProjectOnPlane(samples[i + 2].forward, Vector3.up).normalized;
                float turnSign = Mathf.Sign(Vector3.Cross(prevF, nextF).y); // + = turning right, outer = left (-1)
                float outerSide = turnSign >= 0f ? -1f : 1f;
                Vector3 pos = s.position + s.right * (outerSide * (s.width * 0.5f + 1.55f));
                Quaternion rot = Quaternion.LookRotation(-s.forward, Vector3.up);
                anchors.Add((pos, rot, outerSide));
                lastD = s.distance;
            }
        }

        for (int i = 0; i < anchors.Count; i++)
        {
            var (pos, rot, outerSide) = anchors[i];
            var holder = new GameObject($"Chevron_{i}").transform;
            holder.SetParent(signRoot, false);
            holder.position = pos;
            holder.rotation = rot;

            // Steel post
            var post = GameObject.CreatePrimitive(PrimitiveType.Cube);
            post.name = "Post";
            post.transform.SetParent(holder, false);
            post.transform.localPosition = new Vector3(0f, 0.95f, 0f);
            post.transform.localScale = new Vector3(0.10f, 1.9f, 0.10f);
            UnityEngine.Object.DestroyImmediate(post.GetComponent<Collider>());
            var pmr = post.GetComponent<MeshRenderer>();
            pmr.sharedMaterial = steelMat;
            pmr.shadowCastingMode = ShadowCastingMode.Off;

            // High-contrast matte black board
            var board = GameObject.CreatePrimitive(PrimitiveType.Cube);
            board.name = "Board";
            board.transform.SetParent(holder, false);
            board.transform.localPosition = new Vector3(0f, 1.65f, 0f);
            board.transform.localScale = new Vector3(1.55f, 0.72f, 0.08f);
            UnityEngine.Object.DestroyImmediate(board.GetComponent<Collider>());
            var bmr = board.GetComponent<MeshRenderer>();
            bmr.sharedMaterial = backMat;
            bmr.shadowCastingMode = ShadowCastingMode.Off;

            // Three crisp glowing amber-orange chevrons pointing into the turn
            float dir = outerSide < 0f ? 1f : -1f; // If outer is left, curve turns right (+X)
            for (int c = -1; c <= 1; c++)
            {
                float cx = c * 0.42f;
                var topLeg = GameObject.CreatePrimitive(PrimitiveType.Cube);
                topLeg.name = "ArrowTop";
                topLeg.transform.SetParent(holder, false);
                topLeg.transform.localPosition = new Vector3(cx, 1.79f, 0.055f);
                topLeg.transform.localRotation = Quaternion.Euler(0f, 0f, -dir * 42f);
                topLeg.transform.localScale = new Vector3(0.36f, 0.11f, 0.03f);
                UnityEngine.Object.DestroyImmediate(topLeg.GetComponent<Collider>());
                var tmr = topLeg.GetComponent<MeshRenderer>();
                tmr.sharedMaterial = arrowMat;
                tmr.shadowCastingMode = ShadowCastingMode.Off;

                var botLeg = GameObject.CreatePrimitive(PrimitiveType.Cube);
                botLeg.name = "ArrowBot";
                botLeg.transform.SetParent(holder, false);
                botLeg.transform.localPosition = new Vector3(cx, 1.51f, 0.055f);
                botLeg.transform.localRotation = Quaternion.Euler(0f, 0f, dir * 42f);
                botLeg.transform.localScale = new Vector3(0.36f, 0.11f, 0.03f);
                UnityEngine.Object.DestroyImmediate(botLeg.GetComponent<Collider>());
                var barmr = botLeg.GetComponent<MeshRenderer>();
                barmr.sharedMaterial = arrowMat;
                barmr.shadowCastingMode = ShadowCastingMode.Off;
            }
        }
    }

    private static void BuildTunnelPortals(
        CourseSpline course,
        Transform parent,
        Material concreteMat,
        Material rockMat,
        Material backMat,
        Material amberMat)
    {
        var tunnelSamples = course.Samples.Where(s => s.zone == RouteZone.Tunel).ToList();
        if (tunnelSamples.Count < 2) return;

        var portalRoot = new GameObject("TunnelPortals").transform;
        portalRoot.SetParent(parent, false);

        var ends = new[]
        {
            ("Portal_Entry", tunnelSamples[0], -1f),
            ("Portal_Exit", tunnelSamples[tunnelSamples.Count - 1], 1f),
        };

        foreach (var (name, s, outwardSign) in ends)
        {
            var pGo = new GameObject(name).transform;
            pGo.SetParent(portalRoot, false);
            var flatFwd = Vector3.ProjectOnPlane(s.forward, Vector3.up).normalized;
            pGo.position = s.position;
            pGo.rotation = Quaternion.LookRotation(flatFwd * outwardSign, Vector3.up);

            float hw = s.width * 0.5f + 1.85f;

            // Overhead headwall collar (sits well above 6.8m bore roof -> zero clearance block!)
            CreateDecorBox(pGo, "HeadwallLintel", new Vector3(0f, 9.2f, 0f), new Vector3(hw * 2f + 14f, 4.8f, 3.2f), concreteMat, false);
            CreateDecorBox(pGo, "AmberHeaderStrip", new Vector3(0f, 7.1f, 1.66f), new Vector3(hw * 2f + 0.6f, 0.38f, 0.16f), amberMat, false);

            // Swept concrete wing walls + amber entrance beacons on both flanks
            foreach (float side in new[] { -1f, 1f })
            {
                var cheek = CreateDecorBox(pGo, "CheekPillar", new Vector3(side * (hw + 1.35f), 4.2f, 0.6f), new Vector3(2.8f, 8.8f, 3.6f), concreteMat, false);
                cheek.transform.localRotation = Quaternion.identity;

                var wing = CreateDecorBox(pGo, "WingWall", new Vector3(side * (hw + 5.6f), 3.4f, 3.4f), new Vector3(7.5f, 7.2f, 2.2f), concreteMat, false);
                wing.transform.localRotation = Quaternion.Euler(0f, -side * 24f, 0f);

                // Hazard chevron stripe backing + glowing amber guide beacons
                CreateDecorBox(pGo, "PortalStripeBase", new Vector3(side * (hw + 0.9f), 2.4f, 2.45f), new Vector3(0.65f, 4.4f, 0.12f), backMat, false);
                for (int b = 0; b < 3; b++)
                {
                    CreateDecorBox(pGo, "PortalBeacon", new Vector3(side * (hw + 0.9f), 1.0f + b * 1.35f, 2.54f), new Vector3(0.56f, 0.42f, 0.14f), amberMat, false);
                }

                // Mountain brow boulders resting strictly above y = 10.6f (never entering tunnel bore!)
                var brow = CreateDecorBox(pGo, "MountainBrow", new Vector3(side * (hw + 3.2f), 12.2f, -2.5f), new Vector3(9.5f, 4.5f, 8.5f), rockMat, false);
                brow.transform.localRotation = Quaternion.Euler(6f, side * 18f, side * 11f);
            }
            // Center mountain crown above tunnel portal
            CreateDecorBox(pGo, "MountainCrown", new Vector3(0f, 13.0f, -3.2f), new Vector3(hw * 2f + 4f, 4.2f, 9.2f), rockMat, false);

            // Soft warm portal light for clear threshold visibility
            var lgo = new GameObject("PortalLight");
            lgo.transform.SetParent(pGo, false);
            lgo.transform.localPosition = new Vector3(0f, 6.2f, 3.8f);
            var l = lgo.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = new Color(1.0f, 0.72f, 0.30f);
            l.intensity = 18f;
            l.range = 22f;
            l.shadows = LightShadows.None;
        }
    }

    private static void BuildSummitSkiChalet(
        CourseSpline course,
        Transform parent,
        Material rockMat,
        Material woodMat,
        Material roofMat,
        Material snowMat,
        Material glowWinMat,
        Material accentMat,
        Material steelMat)
    {
        var chalet = new GameObject("Summit_AlpineChalet").transform;
        chalet.SetParent(parent, false);

        Vector3 sPos = course.SummitPosition;
        Quaternion sRot = course.SummitRotation;
        Vector3 sFwd = sRot * Vector3.forward;
        Vector3 sRight = sRot * Vector3.right;

        // Place clearly outside driving plaza center, looking back onto the Victory Arch & plaza
        Vector3 basePos = sPos + sRight * 26.5f + sFwd * 9.5f;
        chalet.position = basePos;
        chalet.rotation = Quaternion.LookRotation(-sRight, Vector3.up);

        // Granite stone plinth foundation
        CreateDecorBox(chalet, "Foundation", new Vector3(0f, 0.4f, 0f), new Vector3(13.8f, 2.8f, 10.6f), rockMat, true);

        // Raised timber lookout deck facing plaza
        CreateDecorBox(chalet, "LookoutDeck", new Vector3(0f, 1.55f, 6.2f), new Vector3(14.2f, 0.36f, 4.0f), woodMat, false);
        CreateDecorBox(chalet, "DeckRailFront", new Vector3(0f, 2.45f, 8.05f), new Vector3(14.2f, 0.16f, 0.16f), woodMat, false);
        for (int i = -3; i <= 3; i++)
        {
            CreateDecorBox(chalet, "DeckPost", new Vector3(i * 2.2f, 2.0f, 8.05f), new Vector3(0.18f, 1.0f, 0.18f), woodMat, false);
        }

        // Main timber lodge body + upper gable tier
        CreateDecorBox(chalet, "MainCabin", new Vector3(0f, 4.1f, 0f), new Vector3(12.2f, 4.8f, 9.2f), woodMat, true);
        CreateDecorBox(chalet, "UpperTrim", new Vector3(0f, 6.45f, 0f), new Vector3(12.6f, 0.32f, 9.6f), accentMat, false);

        // Steep pitched alpine roof + snow blanket cap
        var roofL = CreateDecorBox(chalet, "RoofL", new Vector3(-3.65f, 8.25f, 0f), new Vector3(8.5f, 0.42f, 11.4f), roofMat, false);
        roofL.transform.localRotation = Quaternion.Euler(0f, 0f, 28f);
        var roofR = CreateDecorBox(chalet, "RoofR", new Vector3(3.65f, 8.25f, 0f), new Vector3(8.5f, 0.42f, 11.4f), roofMat, false);
        roofR.transform.localRotation = Quaternion.Euler(0f, 0f, -28f);

        var snowL = CreateDecorBox(chalet, "RoofSnowL", new Vector3(-3.55f, 8.62f, 0f), new Vector3(8.3f, 0.45f, 11.2f), snowMat, false);
        snowL.transform.localRotation = Quaternion.Euler(0f, 0f, 28f);
        var snowR = CreateDecorBox(chalet, "RoofSnowR", new Vector3(3.55f, 8.62f, 0f), new Vector3(8.3f, 0.45f, 11.2f), snowMat, false);
        snowR.transform.localRotation = Quaternion.Euler(0f, 0f, -28f);

        // Cozy stone chimney
        CreateDecorBox(chalet, "Chimney", new Vector3(3.4f, 9.4f, -2.2f), new Vector3(1.45f, 4.2f, 1.45f), rockMat, false);
        CreateDecorBox(chalet, "ChimneyCap", new Vector3(3.4f, 11.6f, -2.2f), new Vector3(1.85f, 0.28f, 1.85f), roofMat, false);

        // Glowing panoramic amber windows facing the plaza & sides
        CreateDecorBox(chalet, "WinFrontL", new Vector3(-3.4f, 4.1f, 4.66f), new Vector3(3.2f, 2.3f, 0.14f), glowWinMat, false);
        CreateDecorBox(chalet, "WinFrontR", new Vector3(3.4f, 4.1f, 4.66f), new Vector3(3.2f, 2.3f, 0.14f), glowWinMat, false);
        CreateDecorBox(chalet, "WinFrontTop", new Vector3(0f, 7.3f, 4.66f), new Vector3(3.8f, 1.5f, 0.14f), glowWinMat, false);
        CreateDecorBox(chalet, "WinDoor", new Vector3(0f, 3.2f, 4.66f), new Vector3(1.7f, 2.6f, 0.16f), glowWinMat, false);
        CreateDecorBox(chalet, "WinSideL", new Vector3(-6.16f, 4.1f, 0f), new Vector3(0.14f, 2.0f, 4.2f), glowWinMat, false);
        CreateDecorBox(chalet, "WinSideR", new Vector3(6.16f, 4.1f, 0f), new Vector3(0.14f, 2.0f, 4.2f), glowWinMat, false);

        // Warm lodge porch point light
        var lgo = new GameObject("ChaletPorchLight");
        lgo.transform.SetParent(chalet, false);
        lgo.transform.localPosition = new Vector3(0f, 4.8f, 7.2f);
        var pl = lgo.AddComponent<Light>();
        pl.type = LightType.Point;
        pl.color = new Color(1.0f, 0.74f, 0.36f);
        pl.intensity = 18f;
        pl.range = 28f;
        pl.shadows = LightShadows.None;

        // Flanking waving orange pennant flagpoles near the Victory Arch plaza edges
        foreach (float side in new[] { -1f, 1f })
        {
            var fp = new GameObject(side < 0 ? "Flagpole_L" : "Flagpole_R").transform;
            fp.SetParent(chalet, false);
            fp.position = sPos + sRight * (side * 19.5f) - sFwd * 3.5f;
            fp.rotation = sRot;

            CreateDecorBox(fp, "Pole", new Vector3(0f, 4.8f, 0f), new Vector3(0.18f, 9.6f, 0.18f), steelMat, false);
            var pennant = CreateDecorBox(fp, "Pennant", new Vector3(1.4f, 8.6f, 0.1f), new Vector3(2.8f, 1.05f, 0.08f), accentMat, false);
            pennant.transform.localRotation = Quaternion.Euler(0f, 14f, -3f);
            CreateDecorBox(fp, "Finial", new Vector3(0f, 9.7f, 0f), new Vector3(0.38f, 0.38f, 0.38f), glowWinMat, false);
        }
    }

    private static void BuildCityCurbBollards(
        CourseSpline course,
        Transform parent,
        Material concreteMat,
        Material accentMat,
        Material glowMat)
    {
        var curbRoot = new GameObject("CityCurbAccents").transform;
        curbRoot.SetParent(parent, false);

        for (float d = 24f; d < course.TotalLength; d += 18f)
        {
            var s = course.SampleAtDistance(d);
            if (s.zone != RouteZone.Sehir && s.zone != RouteZone.Otoban) continue;

            float hw = s.width * 0.5f;
            foreach (float side in new[] { -1f, 1f })
            {
                Vector3 pos = s.position + s.right * (side * (hw + 1.95f));
                var rot = Quaternion.LookRotation(Vector3.ProjectOnPlane(s.forward, Vector3.up).normalized, Vector3.up);

                // Clean low concrete curb accent block + subtle orange reflector cap (strictly outside driving lane!)
                var blk = CreateDecorBox(curbRoot, "CurbBlock", Vector3.zero, new Vector3(0.55f, 0.34f, 3.6f), concreteMat, false);
                blk.transform.SetPositionAndRotation(pos + Vector3.up * 0.14f, rot);

                if (s.zone == RouteZone.Sehir && Mathf.FloorToInt(d / 18f) % 2 == 0)
                {
                    var bol = CreateDecorBox(curbRoot, "Bollard", Vector3.zero, new Vector3(0.20f, 0.85f, 0.20f), accentMat, false);
                    bol.transform.SetPositionAndRotation(pos + Vector3.up * 0.48f, rot);
                    var cap = CreateDecorBox(curbRoot, "BollardGlow", Vector3.zero, new Vector3(0.22f, 0.14f, 0.22f), glowMat, false);
                    cap.transform.SetPositionAndRotation(pos + Vector3.up * 0.90f, rot);
                }
            }
        }
    }

    private static void BuildExtraAlpineForestGroves(CourseSpline course, Transform parent, Dictionary<string, Material> mats)
    {
        var groveRoot = new GameObject("AlpineForestGroves").transform;
        groveRoot.SetParent(parent, false);

        string pinePath = "Assets/Models/Trees/SM_Agac_Cam_01.fbx";
        string broadPath = "Assets/Models/Trees/SM_Agac_Yaprakli_01.fbx";
        string bushPath = "Assets/Models/Trees/SM_Agac_Cali_01.fbx";

        var pinePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(pinePath);
        var broadPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(broadPath);
        var bushPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(bushPath);
        if (pinePrefab == null && broadPrefab == null) return;

        var rng = new System.Random(7731);
        int placed = 0;
        const int maxTrees = 165;

        for (float d = 30f; d < course.TotalLength - 90f && placed < maxTrees; d += 34f)
        {
            var s = course.SampleAtDistance(d);
            if (s.zone == RouteZone.Kopru || s.zone == RouteZone.Tunel || s.zone == RouteZone.Zirve) continue;

            foreach (int side in new[] { -1, 1 })
            {
                int clusterSize = s.zone == RouteZone.DagEtegi ? 3 : 2;
                for (int k = 0; k < clusterSize && placed < maxTrees; k++)
                {
                    float lat = side * (s.width * 0.5f + 22f + (float)rng.NextDouble() * 58f);
                    float fwdOff = ((float)rng.NextDouble() - 0.5f) * 26f;
                    Vector3 candidate = s.position + s.right * lat + s.forward * fwdOff;

                    // Keep strictly away from every meter of road!
                    var check = course.ProjectWorldPoint(candidate);
                    float horizDist = Vector2.Distance(
                        new Vector2(candidate.x, candidate.z),
                        new Vector2(check.position.x, check.position.z));
                    if (horizDist < check.width * 0.5f + 13.5f) continue;

                    // Ground strictly onto Terrain_World so ZERO floating trees!
                    if (!TrySampleTerrainY(candidate, out float groundY)) continue;
                    if (groundY > 118f || groundY < -3f) continue; // Respect alpine snowline & river!

                    GameObject prefab;
                    if (s.zone == RouteZone.VirajliDag || groundY > 65f)
                        prefab = rng.NextDouble() < 0.78 ? pinePrefab : bushPrefab;
                    else if (s.zone == RouteZone.DagEtegi)
                        prefab = rng.NextDouble() < 0.65 ? pinePrefab : (rng.NextDouble() < 0.5 ? broadPrefab : bushPrefab);
                    else
                        prefab = rng.NextDouble() < 0.55 ? broadPrefab : (rng.NextDouble() < 0.6 ? pinePrefab : bushPrefab);

                    if (prefab == null) continue;

                    var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, groveRoot);
                    go.name = $"Grove_{prefab.name}_{placed}";
                    go.transform.position = new Vector3(candidate.x, groundY - 0.35f, candidate.z);
                    go.transform.rotation = Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f);
                    float sc = 1.0f + (float)rng.NextDouble() * 0.95f;
                    go.transform.localScale = Vector3.one * sc;

                    RemapPrefabMaterialsAndDisableShadows(go, mats, true);
                    placed++;
                }
            }
        }
    }

    private static void BuildSlopeRockClusters(CourseSpline course, Transform parent, Dictionary<string, Material> mats)
    {
        var rockRoot = new GameObject("SlopeRockClusters").transform;
        rockRoot.SetParent(parent, false);

        var rockPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Models/Mountain/SM_Dag_Kaya_01.fbx");
        if (rockPrefab == null) return;

        var rng = new System.Random(9042);
        int placed = 0;

        for (float d = 750f; d < course.TotalLength - 30f && placed < 75; d += 32f)
        {
            var s = course.SampleAtDistance(d);
            if (s.zone == RouteZone.Otoban || s.zone == RouteZone.Sehir || s.zone == RouteZone.Kopru || s.zone == RouteZone.Tunel || s.zone == RouteZone.Zirve) continue;

            float sc = 0.65f + (float)rng.NextDouble() * 0.65f;
            float maxRockRadius = sc * 9.5f;
            int side = placed % 2 == 0 ? 1 : -1;
            float lat = side * (s.width * 0.5f + maxRockRadius + 8.5f + (float)rng.NextDouble() * 18f);
            Vector3 candidate = s.position + s.right * lat;

            var check = course.ProjectWorldPoint(candidate);
            float horizDist = Vector2.Distance(
                new Vector2(candidate.x, candidate.z),
                new Vector2(check.position.x, check.position.z));
            if (horizDist < check.width * 0.5f + maxRockRadius + 6.5f) continue;

            if (!TrySampleTerrainY(candidate, out float groundY)) continue;
            if (groundY > s.position.y + 18f) continue;

            var go = (GameObject)PrefabUtility.InstantiatePrefab(rockPrefab, rockRoot);
            go.name = $"SlopeRock_{placed}";
            // Embed deeply into slope so zero floating or encroaching rocks appear on mountain hairpins
            go.transform.position = new Vector3(candidate.x, groundY - 2.6f * sc, candidate.z);
            go.transform.rotation = Quaternion.Euler(
                ((float)rng.NextDouble() - 0.5f) * 18f,
                (float)rng.NextDouble() * 360f,
                ((float)rng.NextDouble() - 0.5f) * 18f);
            go.transform.localScale = new Vector3(sc * 1.15f, sc * 0.9f, sc);

            RemapPrefabMaterialsAndDisableShadows(go, mats, true);
            placed++;
        }
    }

    // =========================================================================
    // HELPER UTILITIES
    // =========================================================================

    private static List<(Vector3 pos, Quaternion rot, float outerSide)> ExtractChevronAnchors(CourseMeshResult roadResult)
    {
        var list = new List<(Vector3, Quaternion, float)>();
        if (roadResult == null) return list;

        var raw = TryGetMember<IEnumerable>(roadResult, "hairpinChevronAnchors");
        if (raw == null) return list;

        foreach (var item in raw)
        {
            if (item == null) continue;
            var pos = TryGetStructOrClassMember<Vector3?>(item, "position");
            var rot = TryGetStructOrClassMember<Quaternion?>(item, "rotation");
            if (!pos.HasValue || !rot.HasValue) continue;

            float outer = TryGetStructOrClassMember<float?>(item, "outerSide")
                       ?? TryGetStructOrClassMember<float?>(item, "side")
                       ?? -1f;
            list.Add((pos.Value, rot.Value, outer));
        }
        return list;
    }

    private static bool TrySampleTerrainY(Vector3 worldPos, out float hitY)
    {
        var origin = new Vector3(worldPos.x, worldPos.y + 120f, worldPos.z);
        var hits = Physics.RaycastAll(origin, Vector3.down, 280f);
        float bestDist = float.MaxValue;
        hitY = 0f;
        bool found = false;

        for (int i = 0; i < hits.Length; i++)
        {
            var col = hits[i].collider;
            if (col == null) continue;
            if (col.name == "Terrain_World")
            {
                if (hits[i].distance < bestDist)
                {
                    bestDist = hits[i].distance;
                    hitY = hits[i].point.y;
                    found = true;
                }
            }
        }
        return found;
    }

    private static void RemapPrefabMaterialsAndDisableShadows(GameObject go, Dictionary<string, Material> mats, bool disableShadows)
    {
        foreach (var r in go.GetComponentsInChildren<MeshRenderer>(true))
        {
            if (disableShadows) r.shadowCastingMode = ShadowCastingMode.Off;
            if (mats == null) continue;

            var shared = r.sharedMaterials;
            bool dirty = false;
            for (int i = 0; i < shared.Length; i++)
            {
                if (shared[i] == null) continue;
                string mn = shared[i].name;
                Material target = null;
                if (mn.Contains("Kabuk") && mats.TryGetValue("bark", out var m1)) target = m1;
                else if (mn.Contains("Yaprak_Genis") && mats.TryGetValue("leafBroad", out var m2)) target = m2;
                else if (mn.Contains("Yaprak_Cam") && mats.TryGetValue("leafPine", out var m3)) target = m3;
                else if (mn.Contains("Yaprak_Cali") && mats.TryGetValue("leafBush", out var m4)) target = m4;
                else if (mn.Contains("Kaya_Granit") && mats.TryGetValue("rock", out var m5)) target = m5;
                else if (mn.Contains("Kar_Dagi") && mats.TryGetValue("snow", out var m6)) target = m6;

                if (target != null && shared[i] != target)
                {
                    shared[i] = target;
                    dirty = true;
                }
            }
            if (dirty) r.sharedMaterials = shared;
        }
    }

    private static GameObject CreateBeam(Transform parent, string name, Vector3 a, Vector3 b, float thickness, Material mat, bool castShadows)
    {
        var delta = b - a;
        float len = delta.magnitude;
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        go.transform.SetParent(parent, false);
        go.transform.position = (a + b) * 0.5f;
        go.transform.rotation = len > 0.001f ? Quaternion.LookRotation(delta / len, Vector3.up) : Quaternion.identity;
        go.transform.localScale = new Vector3(thickness, thickness, Mathf.Max(0.05f, len));
        UnityEngine.Object.DestroyImmediate(go.GetComponent<Collider>());
        var mr = go.GetComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
        mr.shadowCastingMode = castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
        return go;
    }

    private static GameObject CreateDecorBox(Transform parent, string name, Vector3 localPos, Vector3 localScale, Material mat, bool castShadows)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.transform.localScale = localScale;
        UnityEngine.Object.DestroyImmediate(go.GetComponent<Collider>());
        var mr = go.GetComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
        mr.shadowCastingMode = castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
        return go;
    }

    private static Material GetMat(Dictionary<string, Material> mats, string key, Color fallbackCol, float metallic, float smoothness)
    {
        if (mats != null && mats.TryGetValue(key, out var m) && m != null) return m;
        return GetOrCreateLitMaterial($"MAT_Fallback_{key}", fallbackCol, metallic, smoothness);
    }

    private static Material GetOrCreateLitMaterial(
        string name,
        Color baseColor,
        float metallic = 0f,
        float smoothness = 0.35f,
        Color? emission = null,
        string bumpTexPath = null,
        float bumpScale = 0.5f,
        Vector2? texScale = null)
    {
        string path = $"{MatDir}/{name}.mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        var shader = Shader.Find("Universal Render Pipeline/Lit");
        if (mat == null)
        {
            mat = new Material(shader);
            AssetDatabase.CreateAsset(mat, path);
        }
        else if (mat.shader != shader)
        {
            mat.shader = shader;
        }

        mat.SetColor("_BaseColor", baseColor);
        mat.SetFloat("_Metallic", metallic);
        mat.SetFloat("_Smoothness", smoothness);
        mat.enableInstancing = true;

        if (bumpTexPath != null)
        {
            var bump = AssetDatabase.LoadAssetAtPath<Texture2D>(bumpTexPath);
            if (bump != null)
            {
                mat.SetTexture("_BumpMap", bump);
                mat.SetFloat("_BumpScale", bumpScale);
                mat.EnableKeyword("_NORMALMAP");
                if (texScale.HasValue) mat.SetTextureScale("_BumpMap", texScale.Value);
            }
        }
        if (emission.HasValue)
        {
            mat.EnableKeyword("_EMISSION");
            mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeIndirectEmission;
            mat.SetColor("_EmissionColor", emission.Value);
        }

        EditorUtility.SetDirty(mat);
        return mat;
    }

    private static float SampleAlpineFbm(float wx, float wz)
    {
        // Inverted ridged noise produces dramatic, smooth alpine crests without boxy spikes
        float n1 = 1f - Mathf.Abs(Mathf.PerlinNoise(wx * 0.0042f + 11.3f, wz * 0.0042f + 27.1f) * 2f - 1f);
        float n2 = 1f - Mathf.Abs(Mathf.PerlinNoise(wx * 0.0095f + 53.7f, wz * 0.0095f + 8.9f) * 2f - 1f);
        float n3 = Mathf.PerlinNoise(wx * 0.018f + 91.2f, wz * 0.018f + 44.6f);
        return Mathf.Clamp01(n1 * n1 * 0.58f + n2 * n2 * 0.28f + n3 * 0.14f);
    }

    private static float Smooth01(float t)
    {
        t = Mathf.Clamp01(t);
        return t * t * (3f - 2f * t);
    }

    private static void RemoveChildIfExists(Transform parent, string name)
    {
        if (parent == null) return;
        var existing = parent.Find(name);
        if (existing != null) UnityEngine.Object.DestroyImmediate(existing.gameObject);
    }

    private static T TryGetMember<T>(object target, string name) where T : class
    {
        if (target == null) return null;
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var type = target.GetType();
        var fi = type.GetField(name, flags);
        if (fi != null && fi.GetValue(target) is T fVal) return fVal;
        var pi = type.GetProperty(name, flags);
        if (pi != null && pi.GetValue(target) is T pVal) return pVal;
        return null;
    }

    private static T TryGetStructOrClassMember<T>(object target, string name)
    {
        if (target == null) return default;
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var type = target.GetType();
        var fi = type.GetField(name, flags);
        if (fi != null)
        {
            object v = fi.GetValue(target);
            if (v is T tv) return tv;
        }
        var pi = type.GetProperty(name, flags);
        if (pi != null)
        {
            object v = pi.GetValue(target);
            if (v is T tv) return tv;
        }
        return default;
    }

    private static void SetIntProperty(SerializedObject so, string name, int value)
    {
        var p = so.FindProperty(name);
        if (p != null) p.intValue = value;
    }

    private static void SetFloatProperty(SerializedObject so, string name, float value)
    {
        var p = so.FindProperty(name);
        if (p != null) p.floatValue = value;
    }

    private static void SetBoolOrIntProperty(SerializedObject so, string name, bool value)
    {
        var p = so.FindProperty(name);
        SetBoolOrIntProperty(p, value);
    }

    private static void SetBoolOrIntProperty(SerializedProperty p, bool value)
    {
        if (p == null) return;
        if (p.propertyType == SerializedPropertyType.Boolean) p.boolValue = value;
        else p.intValue = value ? 1 : 0;
    }
}
