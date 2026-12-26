using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using ZirveyeDogru.Core;

namespace ZirveyeDogru.Road
{
    [Serializable]
    public struct BridgePillarDef
    {
        public Vector3 topPosition;
        public Quaternion rotation;
        public float height;
    }

    [Serializable]
    public struct TunnelLightDef
    {
        public Vector3 position;
        public Quaternion rotation;
    }

    [Serializable]
    public struct RoadsideAnchor
    {
        public Vector3 position;
        public Quaternion rotation;
        public RouteZone zone;
    }

    public class CourseMeshResult
    {
        public Mesh roadSurface;
        public Mesh highwayRoadSurface;
        public Mesh mountainRoadSurface;
        public Mesh shoulderLeft;
        public Mesh shoulderRight;
        public Mesh guardrailLeft;
        public Mesh guardrailRight;
        public Mesh safetyWallLeft;
        public Mesh safetyWallRight;
        public Mesh startCapWall;
        public Mesh apexCurbs;
        public Mesh bridgeUnderdeck;
        public Mesh tunnelShell;
        public Mesh summitPlaza;

        public readonly List<BridgePillarDef> bridgePillars = new List<BridgePillarDef>();
        public readonly List<TunnelLightDef> tunnelLights = new List<TunnelLightDef>();
        public readonly List<RoadsideAnchor> guardrailPosts = new List<RoadsideAnchor>();
        public readonly List<RoadsideAnchor> streetLightAnchors = new List<RoadsideAnchor>();
        public readonly List<RoadsideAnchor> hairpinChevronAnchors = new List<RoadsideAnchor>();
    }

    public static class CourseMeshBuilder
    {
        private const float StartExtensionLength = 5.2f;
        private const float StartCapInnerOffset = 4.0f;
        private const float StartCapThickness = 1.0f;

        private const float ShoulderCurbWidth = 0.28f;
        private const float ShoulderCurbHeight = 0.08f;
        private const float ShoulderVergeWidth = 1.65f;
        private const float ShoulderSkirtDrop = 1.65f;

        private const float GuardrailInnerOffset = 1.05f;
        private const float GuardrailThickness = 0.24f;
        private const float GuardrailBottom = 0.24f;
        private const float GuardrailTop = 0.86f;

        private const float SafetyWallInnerOffset = 1.22f;
        private const float SafetyWallThickness = 1.20f;
        private const float SafetyWallBottom = -2.15f;
        private const float SafetyWallTop = 2.85f;

        private const float TunnelInnerMargin = 1.50f;
        private const float TunnelWallThickness = 0.75f;
        private const float TunnelHeight = 6.8f;
        private const float TunnelBaseDrop = -2.15f;

        private const float PlazaMinWallRadius = 29.0f;
        private const float PlazaFloorOverhang = 1.5f;
        private const float PlazaHeightDrop = 0.03f;

        private const float RoadOverlapLength = 0.5f;
        private const float RoadOverlapDrop = 0.012f;

        private const float CurbCurvatureThreshold = 0.008f;
        private const float ChevronCurvatureThreshold = 0.015f;
        private const float ChevronSpacing = 12.0f;

        private struct WallFrame
        {
            public Vector3 anchor;
            public Vector3 forward;
            public Vector3 right;
            public Vector3 up;
            public float innerOffset;
            public float v;
        }

        private class MeshBuffer
        {
            public readonly List<Vector3> vertices = new List<Vector3>();
            public readonly List<Vector2> uvs = new List<Vector2>();
            public readonly List<Color> colors = new List<Color>();
            public readonly List<int> triangles = new List<int>();

            // Winding rule (Unity LH): a=back-left, b=front-left, c=back-right, d=front-right -> Cross(b-a, c-a) = +up.
            public void AddQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector2 uvA, Vector2 uvB, Vector2 uvC, Vector2 uvD, Color col)
            {
                AddQuad(a, b, c, d, uvA, uvB, uvC, uvD, col, col, col, col);
            }

            public void AddQuad(
                Vector3 a, Vector3 b, Vector3 c, Vector3 d,
                Vector2 uvA, Vector2 uvB, Vector2 uvC, Vector2 uvD,
                Color colA, Color colB, Color colC, Color colD)
            {
                int idx = vertices.Count;
                vertices.Add(a);
                vertices.Add(b);
                vertices.Add(c);
                vertices.Add(d);
                uvs.Add(uvA);
                uvs.Add(uvB);
                uvs.Add(uvC);
                uvs.Add(uvD);
                colors.Add(colA);
                colors.Add(colB);
                colors.Add(colC);
                colors.Add(colD);

                triangles.Add(idx);
                triangles.Add(idx + 1);
                triangles.Add(idx + 2);
                triangles.Add(idx + 2);
                triangles.Add(idx + 1);
                triangles.Add(idx + 3);
            }

            public void AddTriangle(Vector3 a, Vector3 b, Vector3 c, Vector2 uvA, Vector2 uvB, Vector2 uvC, Color col)
            {
                int idx = vertices.Count;
                vertices.Add(a);
                vertices.Add(b);
                vertices.Add(c);
                uvs.Add(uvA);
                uvs.Add(uvB);
                uvs.Add(uvC);
                colors.Add(col);
                colors.Add(col);
                colors.Add(col);

                triangles.Add(idx);
                triangles.Add(idx + 1);
                triangles.Add(idx + 2);
            }

            public Mesh ToMesh(string meshName)
            {
                var mesh = new Mesh { name = meshName };
                if (vertices.Count > 65000)
                {
                    mesh.indexFormat = IndexFormat.UInt32;
                }
                mesh.SetVertices(vertices);
                mesh.SetUVs(0, uvs);
                mesh.SetColors(colors);
                mesh.SetTriangles(triangles, 0);
                mesh.RecalculateNormals();
                mesh.RecalculateTangents();
                mesh.RecalculateBounds();
                return mesh;
            }
        }

        public static CourseMeshResult Build(CourseSpline spline, float sampleStep = 3.5f)
        {
            var result = new CourseMeshResult();
            if (spline == null || spline.TotalLength < 10f)
            {
                return result;
            }

            CourseSample[] samples = BuildAdaptiveSamples(spline, Mathf.Max(1.5f, sampleStep));
            int count = samples.Length;
            float[] signedCurvature = ComputeSignedCurvatures(samples);

            var roadBuf = new MeshBuffer();
            var highwayRoadBuf = new MeshBuffer();
            var mountainRoadBuf = new MeshBuffer();
            var shLeftBuf = new MeshBuffer();
            var shRightBuf = new MeshBuffer();
            var grLeftBuf = new MeshBuffer();
            var grRightBuf = new MeshBuffer();
            var swLeftBuf = new MeshBuffer();
            var swRightBuf = new MeshBuffer();
            var startCapBuf = new MeshBuffer();
            var curbBuf = new MeshBuffer();
            var bridgeBuf = new MeshBuffer();
            var tunnelBuf = new MeshBuffer();

            float lastPostDist = -100f;
            float lastStreetLightDist = -100f;
            float lastBridgePillarDist = -100f;
            float lastTunnelLightDist = -100f;
            float lastChevronDist = -100f;

            bool prevHadGuardrail = false;
            bool prevIsBridge = false;
            bool prevIsTunnel = false;
            bool prevHadCurb = false;

            for (int i = 0; i < count - 1; i++)
            {
                CourseSample s0 = samples[i];
                CourseSample s1 = samples[i + 1];
                float hw0 = s0.width * 0.5f;
                float hw1 = s1.width * 0.5f;
                float v0 = s0.distance / 8f;
                float v1 = s1.distance / 8f;

                Color roadCol0 = ComputeRoadVertexColor(s0);
                Color roadCol1 = ComputeRoadVertexColor(s1);
                AddRoadQuad(roadBuf, s0, s1, hw0, hw1, v0, v1, roadCol0, roadCol1);

                bool s0Mountain = IsMountainZone(s0.zone);
                bool s1Mountain = IsMountainZone(s1.zone);
                if (!s0Mountain)
                {
                    AddRoadQuad(highwayRoadBuf, s0, s1, hw0, hw1, v0, v1, roadCol0, roadCol1);
                    if (s1Mountain)
                    {
                        CourseSample lipEnd = ExtrapolateSample(s1, RoadOverlapLength);
                        AddRoadQuad(
                            highwayRoadBuf,
                            OffsetAlongUp(s1, -RoadOverlapDrop),
                            OffsetAlongUp(lipEnd, -RoadOverlapDrop),
                            hw1,
                            hw1,
                            v1,
                            lipEnd.distance / 8f,
                            roadCol1,
                            roadCol1);
                    }
                }
                else
                {
                    AddRoadQuad(mountainRoadBuf, s0, s1, hw0, hw1, v0, v1, roadCol0, roadCol1);
                }

                if (!s0Mountain && s1Mountain)
                {
                    CourseSample lipStart = ExtrapolateSample(s1, -RoadOverlapLength);
                    AddRoadQuad(
                        mountainRoadBuf,
                        OffsetAlongUp(lipStart, -RoadOverlapDrop),
                        OffsetAlongUp(s1, -RoadOverlapDrop),
                        hw1,
                        hw1,
                        lipStart.distance / 8f,
                        v1,
                        roadCol1,
                        roadCol1);
                }

                AppendShoulder(shLeftBuf, s0, s1, -1f, hw0, hw1, v0, v1);
                AppendShoulder(shRightBuf, s0, s1, 1f, hw0, hw1, v0, v1);

                WallFrame leftSw0 = MakeWallFrame(s0, hw0 + SafetyWallInnerOffset, v0);
                WallFrame leftSw1 = MakeWallFrame(s1, hw1 + SafetyWallInnerOffset, v1);
                WallFrame rightSw0 = MakeWallFrame(s0, hw0 + SafetyWallInnerOffset, v0);
                WallFrame rightSw1 = MakeWallFrame(s1, hw1 + SafetyWallInnerOffset, v1);
                AppendSafetyWallSegment(swLeftBuf, leftSw0, leftSw1, -1f);
                AppendSafetyWallSegment(swRightBuf, rightSw0, rightSw1, 1f);
                if (i == 0)
                {
                    AppendSafetyWallCap(swLeftBuf, leftSw0, -1f, false);
                    AppendSafetyWallCap(swRightBuf, rightSw0, 1f, false);
                }

                bool isBridge = s0.zone == RouteZone.Kopru || s1.zone == RouteZone.Kopru;
                bool isTunnel = s0.zone == RouteZone.Tunel || s1.zone == RouteZone.Tunel;
                bool needGuardrail = !isTunnel;

                if (needGuardrail)
                {
                    WallFrame leftGr0 = MakeWallFrame(s0, hw0 + GuardrailInnerOffset, v0);
                    WallFrame leftGr1 = MakeWallFrame(s1, hw1 + GuardrailInnerOffset, v1);
                    WallFrame rightGr0 = MakeWallFrame(s0, hw0 + GuardrailInnerOffset, v0);
                    WallFrame rightGr1 = MakeWallFrame(s1, hw1 + GuardrailInnerOffset, v1);

                    if (!prevHadGuardrail)
                    {
                        AppendGuardrailCap(grLeftBuf, leftGr0, -1f, false);
                        AppendGuardrailCap(grRightBuf, rightGr0, 1f, false);
                    }

                    AppendGuardrailSegment(grLeftBuf, leftGr0, leftGr1, -1f);
                    AppendGuardrailSegment(grRightBuf, rightGr0, rightGr1, 1f);

                    float postSpacing = (s0.zone == RouteZone.Otoban || s0.zone == RouteZone.Sehir) ? 5.0f : 3.75f;
                    if (s0.distance - lastPostDist >= postSpacing)
                    {
                        lastPostDist = s0.distance;
                        Quaternion rot = Quaternion.LookRotation(s0.forward, s0.up);
                        result.guardrailPosts.Add(new RoadsideAnchor
                        {
                            position = s0.position - s0.right * (hw0 + GuardrailInnerOffset + GuardrailThickness * 0.65f),
                            rotation = rot,
                            zone = s0.zone
                        });
                        result.guardrailPosts.Add(new RoadsideAnchor
                        {
                            position = s0.position + s0.right * (hw0 + GuardrailInnerOffset + GuardrailThickness * 0.65f),
                            rotation = rot,
                            zone = s0.zone
                        });
                    }
                }
                else if (prevHadGuardrail)
                {
                    WallFrame leftGrEnd = MakeWallFrame(s0, hw0 + GuardrailInnerOffset, v0);
                    WallFrame rightGrEnd = MakeWallFrame(s0, hw0 + GuardrailInnerOffset, v0);
                    AppendGuardrailCap(grLeftBuf, leftGrEnd, -1f, true);
                    AppendGuardrailCap(grRightBuf, rightGrEnd, 1f, true);
                }
                prevHadGuardrail = needGuardrail;

                bool needCurb = !isTunnel && (Mathf.Abs(s0.curvature) > CurbCurvatureThreshold || Mathf.Abs(s1.curvature) > CurbCurvatureThreshold);
                if (needCurb)
                {
                    float h0 = prevHadCurb ? 1f : 0f;
                    bool nextNeedsCurb = (i + 1 < count - 1)
                        && (samples[i + 1].zone != RouteZone.Tunel)
                        && (Mathf.Abs(samples[i + 1].curvature) > CurbCurvatureThreshold
                            || (i + 2 < count && Mathf.Abs(samples[i + 2].curvature) > CurbCurvatureThreshold));
                    float h1 = nextNeedsCurb ? 1f : 0f;
                    AppendApexCurbSegment(curbBuf, s0, s1, -1f, hw0, hw1, h0, h1);
                    AppendApexCurbSegment(curbBuf, s0, s1, 1f, hw0, hw1, h0, h1);
                }
                prevHadCurb = needCurb;

                float absSignedCurv = Mathf.Abs(signedCurvature[i]);
                float effectiveCurv = Mathf.Max(Mathf.Abs(s0.curvature), absSignedCurv);
                if (!isTunnel && effectiveCurv > ChevronCurvatureThreshold && s0.distance - lastChevronDist >= ChevronSpacing)
                {
                    lastChevronDist = s0.distance;
                    float turnSign = absSignedCurv > 1e-4f ? signedCurvature[i] : 1f;
                    // Positive signed curvature turns right, so the outer danger edge is on the left (-right).
                    float outerSide = turnSign > 0f ? -1f : 1f;
                    Vector3 flatFwd = FlattenNormalized(s0.forward);
                    Vector3 flatRight = Vector3.Cross(Vector3.up, flatFwd).normalized;
                    Vector3 faceDir = (-flatFwd * 0.95f - flatRight * (outerSide * 0.31f)).normalized;
                    result.hairpinChevronAnchors.Add(new RoadsideAnchor
                    {
                        position = s0.position + s0.right * (outerSide * (hw0 + 1.65f)),
                        rotation = Quaternion.LookRotation(faceDir, Vector3.up),
                        zone = s0.zone
                    });
                }

                if (isBridge)
                {
                    if (!prevIsBridge)
                    {
                        AppendBridgeDeckCap(bridgeBuf, s0, hw0 + 1.65f, false);
                    }
                    AppendBridgeDeck(bridgeBuf, s0, s1, hw0 + 1.65f, hw1 + 1.65f, v0, v1);
                    if (s0.distance - lastBridgePillarDist >= 42f)
                    {
                        lastBridgePillarDist = s0.distance;
                        Vector3 basePos = s0.position - Vector3.up * 1.45f;
                        float dropHeight = Mathf.Max(14f, basePos.y + 8f);
                        result.bridgePillars.Add(new BridgePillarDef
                        {
                            topPosition = basePos,
                            rotation = Quaternion.LookRotation(FlattenNormalized(s0.forward), Vector3.up),
                            height = dropHeight
                        });
                    }
                }
                else if (prevIsBridge)
                {
                    AppendBridgeDeckCap(bridgeBuf, s0, hw0 + 1.65f, true);
                }
                prevIsBridge = isBridge;

                if (isTunnel)
                {
                    if (!prevIsTunnel)
                    {
                        AppendTunnelPortalCap(tunnelBuf, s0, hw0 + TunnelInnerMargin, false);
                    }
                    AppendTunnelSegment(tunnelBuf, s0, s1, hw0 + TunnelInnerMargin, hw1 + TunnelInnerMargin, TunnelHeight, v0, v1);
                    if (s0.distance - lastTunnelLightDist >= 18f)
                    {
                        lastTunnelLightDist = s0.distance;
                        result.tunnelLights.Add(new TunnelLightDef
                        {
                            position = s0.position + s0.up * (TunnelHeight - 0.45f),
                            rotation = Quaternion.LookRotation(s0.forward, s0.up)
                        });
                    }
                }
                else if (prevIsTunnel)
                {
                    AppendTunnelPortalCap(tunnelBuf, s0, hw0 + TunnelInnerMargin, true);
                }
                prevIsTunnel = isTunnel;

                if (!isTunnel && s0.zone != RouteZone.Zirve)
                {
                    float lightSpacing = (s0.zone == RouteZone.Sehir || s0.zone == RouteZone.Kopru) ? 28f : 42f;
                    if ((s0.zone == RouteZone.Otoban || s0.zone == RouteZone.Sehir || s0.zone == RouteZone.Kopru)
                        && s0.distance - lastStreetLightDist >= lightSpacing)
                    {
                        lastStreetLightDist = s0.distance;
                        Quaternion leftRot = Quaternion.LookRotation(s0.right, Vector3.up);
                        Quaternion rightRot = Quaternion.LookRotation(-s0.right, Vector3.up);
                        result.streetLightAnchors.Add(new RoadsideAnchor
                        {
                            position = s0.position - s0.right * (hw0 + 1.60f),
                            rotation = leftRot,
                            zone = s0.zone
                        });
                        result.streetLightAnchors.Add(new RoadsideAnchor
                        {
                            position = s0.position + s0.right * (hw0 + 1.60f),
                            rotation = rightRot,
                            zone = s0.zone
                        });
                    }
                }
            }

            CourseSample endSample = samples[count - 1];
            float endHw = endSample.width * 0.5f;
            if (prevIsBridge)
            {
                AppendBridgeDeckCap(bridgeBuf, endSample, endHw + 1.65f, true);
            }
            if (prevIsTunnel)
            {
                AppendTunnelPortalCap(tunnelBuf, endSample, endHw + TunnelInnerMargin, true);
            }

            CourseSample startSample = samples[1];
            AppendStartBackstopWalls(startCapBuf, grLeftBuf, startSample);

            float wallInnerHalfSpan = endHw + SafetyWallInnerOffset;
            float plazaWallRadius = Mathf.Max(PlazaMinWallRadius, wallInnerHalfSpan + 6.0f);
            float plazaFloorRadius = plazaWallRadius + PlazaFloorOverhang;
            Vector3 endFlatFwd = FlattenNormalized(endSample.forward);
            Vector3 endFlatRight = Vector3.Cross(Vector3.up, endFlatFwd).normalized;
            float plazaForwardOffset = Mathf.Sqrt(plazaWallRadius * plazaWallRadius - wallInnerHalfSpan * wallInnerHalfSpan);
            Vector3 plazaCenter = endSample.position + endFlatFwd * plazaForwardOffset;

            AppendSummitRimEnclosure(
                swLeftBuf,
                swRightBuf,
                grLeftBuf,
                grRightBuf,
                result.guardrailPosts,
                endSample,
                endFlatFwd,
                endFlatRight,
                plazaCenter,
                plazaWallRadius,
                wallInnerHalfSpan,
                prevHadGuardrail);

            result.roadSurface = roadBuf.ToMesh("SM_Procedural_RoadSurface");
            result.highwayRoadSurface = highwayRoadBuf.ToMesh("SM_Procedural_HighwayRoadSurface");
            result.mountainRoadSurface = mountainRoadBuf.ToMesh("SM_Procedural_MountainRoadSurface");
            result.shoulderLeft = shLeftBuf.ToMesh("SM_Procedural_ShoulderLeft");
            result.shoulderRight = shRightBuf.ToMesh("SM_Procedural_ShoulderRight");
            result.guardrailLeft = grLeftBuf.ToMesh("SM_Procedural_GuardrailLeft");
            result.guardrailRight = grRightBuf.ToMesh("SM_Procedural_GuardrailRight");
            result.safetyWallLeft = swLeftBuf.ToMesh("SM_Procedural_SafetyWallLeft");
            result.safetyWallRight = swRightBuf.ToMesh("SM_Procedural_SafetyWallRight");
            result.startCapWall = startCapBuf.ToMesh("SM_Procedural_StartCapWall");
            result.apexCurbs = curbBuf.ToMesh("SM_Procedural_ApexCurbs");
            result.bridgeUnderdeck = bridgeBuf.ToMesh("SM_Procedural_BridgeDeck");
            result.tunnelShell = tunnelBuf.ToMesh("SM_Procedural_TunnelShell");
            result.summitPlaza = BuildSummitPlazaMesh(plazaCenter, plazaFloorRadius, 40);

            return result;
        }

        private static CourseSample[] BuildAdaptiveSamples(CourseSpline spline, float baseStep)
        {
            float totalLen = spline.TotalLength;
            float fineStep = Mathf.Min(baseStep, 1.75f);
            var list = new List<CourseSample>(Mathf.CeilToInt(totalLen / fineStep) + 4);

            CourseSample zero = spline.SampleAtDistance(0f);
            list.Add(ExtrapolateFlatSample(zero, -StartExtensionLength));
            list.Add(zero);

            float d = 0f;
            while (d < totalLen - 0.05f)
            {
                CourseSample cur = spline.SampleAtDistance(d);
                CourseSample probe = spline.SampleAtDistance(Mathf.Min(totalLen, d + baseStep * 0.5f));
                float step = (Mathf.Abs(cur.curvature) > 0.012f || Mathf.Abs(probe.curvature) > 0.012f)
                    ? fineStep
                    : baseStep;

                float nextD = Mathf.Min(totalLen, d + step);
                if (totalLen - nextD < 0.25f)
                {
                    nextD = totalLen;
                }
                if (nextD > d + 0.05f)
                {
                    list.Add(spline.SampleAtDistance(nextD));
                }
                d = nextD;
            }

            return list.ToArray();
        }

        private static float[] ComputeSignedCurvatures(CourseSample[] samples)
        {
            int n = samples.Length;
            var signed = new float[n];
            for (int i = 1; i < n - 1; i++)
            {
                float ds = Mathf.Max(0.05f, samples[i + 1].distance - samples[i - 1].distance);
                Vector3 fp = FlattenNormalized(samples[i - 1].forward);
                Vector3 fn = FlattenNormalized(samples[i + 1].forward);
                Vector3 fr = Vector3.Cross(Vector3.up, FlattenNormalized(samples[i].forward)).normalized;
                signed[i] = Vector3.Dot((fn - fp) / ds, fr);
            }
            return signed;
        }

        private static CourseSample ExtrapolateFlatSample(CourseSample origin, float deltaDist)
        {
            Vector3 flatFwd = FlattenNormalized(origin.forward);
            Vector3 flatRight = Vector3.Cross(Vector3.up, flatFwd).normalized;
            return new CourseSample
            {
                position = origin.position + flatFwd * deltaDist,
                forward = flatFwd,
                right = flatRight,
                up = Vector3.up,
                distance = origin.distance + deltaDist,
                width = origin.width,
                curvature = 0f,
                zone = origin.zone,
                bankingDegrees = 0f
            };
        }

        private static CourseSample ExtrapolateSample(CourseSample origin, float deltaDist)
        {
            return new CourseSample
            {
                position = origin.position + origin.forward * deltaDist,
                forward = origin.forward,
                right = origin.right,
                up = origin.up,
                distance = origin.distance + deltaDist,
                width = origin.width,
                curvature = origin.curvature,
                zone = origin.zone,
                bankingDegrees = origin.bankingDegrees
            };
        }

        private static CourseSample OffsetAlongUp(CourseSample sample, float upOffset)
        {
            sample.position += sample.up * upOffset;
            return sample;
        }

        private static bool IsMountainZone(RouteZone zone)
        {
            return zone == RouteZone.DagEtegi || zone == RouteZone.VirajliDag || zone == RouteZone.Zirve;
        }

        private static WallFrame MakeWallFrame(CourseSample s, float innerOffset, float v)
        {
            return new WallFrame
            {
                anchor = s.position,
                forward = s.forward,
                right = s.right,
                up = s.up,
                innerOffset = innerOffset,
                v = v
            };
        }

        private static void AddRoadQuad(MeshBuffer buf, CourseSample s0, CourseSample s1, float hw0, float hw1, float v0, float v1, Color col0, Color col1)
        {
            buf.AddQuad(
                s0.position - s0.right * hw0,
                s1.position - s1.right * hw1,
                s0.position + s0.right * hw0,
                s1.position + s1.right * hw1,
                new Vector2(0f, v0),
                new Vector2(0f, v1),
                new Vector2(1f, v0),
                new Vector2(1f, v1),
                col0, col1, col0, col1);
        }

        private static Color ComputeRoadVertexColor(CourseSample sample)
        {
            float snowFactor = 0f;
            if (sample.zone == RouteZone.VirajliDag)
            {
                snowFactor = Mathf.Clamp01((sample.position.y - 80f) / 100f) * 0.65f;
            }
            else if (sample.zone == RouteZone.Zirve)
            {
                snowFactor = 0.75f;
            }
            return new Color(snowFactor, sample.curvature * 10f, 0f, 1f);
        }

        private static void AppendShoulder(MeshBuffer buf, CourseSample s0, CourseSample s1, float side, float hw0, float hw1, float v0, float v1)
        {
            Color col = Color.white;

            Vector3 i0 = s0.position + s0.right * (side * hw0);
            Vector3 i1 = s1.position + s1.right * (side * hw1);
            Vector3 cTop0 = s0.position + s0.right * (side * (hw0 + ShoulderCurbWidth)) + s0.up * ShoulderCurbHeight;
            Vector3 cTop1 = s1.position + s1.right * (side * (hw1 + ShoulderCurbWidth)) + s1.up * ShoulderCurbHeight;
            Vector3 o0 = s0.position + s0.right * (side * (hw0 + ShoulderVergeWidth)) + s0.up * (ShoulderCurbHeight * 0.5f);
            Vector3 o1 = s1.position + s1.right * (side * (hw1 + ShoulderVergeWidth)) + s1.up * (ShoulderCurbHeight * 0.5f);
            Vector3 skirt0 = o0 - s0.up * ShoulderSkirtDrop;
            Vector3 skirt1 = o1 - s1.up * ShoulderSkirtDrop;

            if (side > 0f)
            {
                buf.AddQuad(i0, i1, cTop0, cTop1, new Vector2(0f, v0), new Vector2(0f, v1), new Vector2(0.25f, v0), new Vector2(0.25f, v1), col);
                buf.AddQuad(cTop0, cTop1, o0, o1, new Vector2(0.25f, v0), new Vector2(0.25f, v1), new Vector2(1f, v0), new Vector2(1f, v1), col);
                buf.AddQuad(o0, o1, skirt0, skirt1, new Vector2(0f, v0), new Vector2(0f, v1), new Vector2(0.5f, v0), new Vector2(0.5f, v1), col);
            }
            else
            {
                buf.AddQuad(cTop0, cTop1, i0, i1, new Vector2(0.25f, v0), new Vector2(0.25f, v1), new Vector2(0f, v0), new Vector2(0f, v1), col);
                buf.AddQuad(o0, o1, cTop0, cTop1, new Vector2(1f, v0), new Vector2(1f, v1), new Vector2(0.25f, v0), new Vector2(0.25f, v1), col);
                buf.AddQuad(skirt0, skirt1, o0, o1, new Vector2(0.5f, v0), new Vector2(0.5f, v1), new Vector2(0f, v0), new Vector2(0f, v1), col);
            }
        }

        // Cross-section points ordered clockwise when viewed along +forward so AddQuad(p0[m], p1[m], p0[n], p1[n]) faces strictly outward.
        private static Vector3[] BuildGuardrailProfile(WallFrame f, float side, out Color[] faceColors)
        {
            float inOff = f.innerOffset;
            float outOff = inOff + GuardrailThickness;
            var pts = new Vector3[7];
            var baseCols = new Color[7];

            float[] offsets = { inOff + 0.04f, inOff, inOff + 0.085f, inOff, inOff + 0.04f, outOff, outOff };
            float[] heights = { GuardrailBottom, 0.36f, 0.55f, 0.74f, GuardrailTop, GuardrailTop, GuardrailBottom };
            Color crestCol = new Color(0.95f, 0.96f, 0.98f, 1f);
            Color valleyCol = new Color(0.62f, 0.65f, 0.70f, 1f);
            Color backCol = new Color(0.72f, 0.74f, 0.78f, 1f);
            Color[] cols = { backCol, crestCol, valleyCol, crestCol, crestCol, backCol, backCol };

            if (side > 0f)
            {
                for (int i = 0; i < 7; i++)
                {
                    pts[i] = f.anchor + f.right * offsets[i] + f.up * heights[i];
                    baseCols[i] = cols[i];
                }
            }
            else
            {
                for (int i = 0; i < 7; i++)
                {
                    int src = 6 - i;
                    pts[i] = f.anchor - f.right * offsets[src] + f.up * heights[src];
                    baseCols[i] = cols[src];
                }
            }

            faceColors = baseCols;
            return pts;
        }

        private static void AppendGuardrailSegment(MeshBuffer buf, WallFrame f0, WallFrame f1, float side)
        {
            Vector3[] p0 = BuildGuardrailProfile(f0, side, out Color[] c0);
            Vector3[] p1 = BuildGuardrailProfile(f1, side, out _);
            int n = p0.Length;
            for (int m = 0; m < n; m++)
            {
                int next = (m + 1) % n;
                float uA = m / (float)n;
                float uB = (m + 1) / (float)n;
                Color faceCol = Color.Lerp(c0[m], c0[next], 0.5f);
                buf.AddQuad(
                    p0[m], p1[m], p0[next], p1[next],
                    new Vector2(uA, f0.v), new Vector2(uA, f1.v),
                    new Vector2(uB, f0.v), new Vector2(uB, f1.v),
                    faceCol);
            }
        }

        private static void AppendGuardrailCap(MeshBuffer buf, WallFrame f, float side, bool isEndCap)
        {
            Vector3[] pts = BuildGuardrailProfile(f, side, out _);
            Vector3 center = f.anchor + f.right * (side * (f.innerOffset + GuardrailThickness * 0.5f)) + f.up * ((GuardrailBottom + GuardrailTop) * 0.5f);
            Color capCol = new Color(0.75f, 0.77f, 0.80f, 1f);
            int n = pts.Length;
            for (int m = 0; m < n; m++)
            {
                int next = (m + 1) % n;
                if (isEndCap)
                {
                    buf.AddTriangle(center, pts[next], pts[m], new Vector2(0.5f, 0.5f), new Vector2(1f, 0f), new Vector2(0f, 0f), capCol);
                }
                else
                {
                    buf.AddTriangle(center, pts[m], pts[next], new Vector2(0.5f, 0.5f), new Vector2(0f, 0f), new Vector2(1f, 0f), capCol);
                }
            }
        }

        private static Vector3[] BuildSafetyWallProfile(WallFrame f, float side)
        {
            float inOff = f.innerOffset;
            float outOff = inOff + SafetyWallThickness;
            Vector3 botIn = f.anchor + f.right * (side * inOff) + f.up * SafetyWallBottom;
            Vector3 topIn = f.anchor + f.right * (side * inOff) + f.up * SafetyWallTop;
            Vector3 topOut = f.anchor + f.right * (side * outOff) + f.up * SafetyWallTop;
            Vector3 botOut = f.anchor + f.right * (side * outOff) + f.up * SafetyWallBottom;

            // Clockwise looking along +forward so every outer shell face points outward (inner face points toward track).
            return side > 0f
                ? new[] { botIn, topIn, topOut, botOut }
                : new[] { botOut, topOut, topIn, botIn };
        }

        private static void AppendSafetyWallSegment(MeshBuffer buf, WallFrame f0, WallFrame f1, float side)
        {
            Color col = Color.white;
            Vector3[] p0 = BuildSafetyWallProfile(f0, side);
            Vector3[] p1 = BuildSafetyWallProfile(f1, side);

            for (int m = 0; m < 4; m++)
            {
                int next = (m + 1) % 4;
                buf.AddQuad(
                    p0[m], p1[m], p0[next], p1[next],
                    new Vector2(0f, f0.v), new Vector2(0f, f1.v),
                    new Vector2(1f, f0.v), new Vector2(1f, f1.v),
                    col);
            }

            // Internal inward-facing catch baffle prevents deep high-speed tunneling without introducing coplanar opposite normals.
            float midOff = f0.innerOffset + SafetyWallThickness * 0.5f;
            float midOff1 = f1.innerOffset + SafetyWallThickness * 0.5f;
            Vector3 mb0 = f0.anchor + f0.right * (side * midOff) + f0.up * SafetyWallBottom;
            Vector3 mt0 = f0.anchor + f0.right * (side * midOff) + f0.up * SafetyWallTop;
            Vector3 mb1 = f1.anchor + f1.right * (side * midOff1) + f1.up * SafetyWallBottom;
            Vector3 mt1 = f1.anchor + f1.right * (side * midOff1) + f1.up * SafetyWallTop;

            if (side > 0f)
            {
                buf.AddQuad(mb0, mb1, mt0, mt1, new Vector2(0f, f0.v), new Vector2(0f, f1.v), new Vector2(1f, f0.v), new Vector2(1f, f1.v), col);
            }
            else
            {
                buf.AddQuad(mt0, mt1, mb0, mb1, new Vector2(0f, f0.v), new Vector2(0f, f1.v), new Vector2(1f, f0.v), new Vector2(1f, f1.v), col);
            }
        }

        private static void AppendSafetyWallCap(MeshBuffer buf, WallFrame f, float side, bool isEndCap)
        {
            Vector3[] p = BuildSafetyWallProfile(f, side);
            if (isEndCap)
            {
                buf.AddQuad(p[0], p[3], p[1], p[2], new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f), Color.white);
            }
            else
            {
                buf.AddQuad(p[0], p[1], p[3], p[2], new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(1f, 0f), new Vector2(1f, 1f), Color.white);
            }
        }

        private static void AppendStartBackstopWalls(MeshBuffer startCapBuf, MeshBuffer guardrailBuf, CourseSample startSample)
        {
            Vector3 flatFwd = FlattenNormalized(startSample.forward);
            Vector3 flatRight = Vector3.Cross(Vector3.up, flatFwd).normalized;
            Vector3 up = Vector3.up;

            float hw = startSample.width * 0.5f;
            float wallHalfSpan = hw + SafetyWallInnerOffset + SafetyWallThickness + 1.2f;
            Vector3 innerCenter = startSample.position - flatFwd * StartCapInnerOffset;
            Vector3 midCenter = innerCenter - flatFwd * (StartCapThickness * 0.5f);
            Vector3 outerCenter = innerCenter - flatFwd * StartCapThickness;

            Vector3 ibl = innerCenter - flatRight * wallHalfSpan + up * SafetyWallBottom;
            Vector3 ibr = innerCenter + flatRight * wallHalfSpan + up * SafetyWallBottom;
            Vector3 itl = innerCenter - flatRight * wallHalfSpan + up * SafetyWallTop;
            Vector3 itr = innerCenter + flatRight * wallHalfSpan + up * SafetyWallTop;

            Vector3 mbl = midCenter - flatRight * wallHalfSpan + up * SafetyWallBottom;
            Vector3 mbr = midCenter + flatRight * wallHalfSpan + up * SafetyWallBottom;
            Vector3 mtl = midCenter - flatRight * wallHalfSpan + up * SafetyWallTop;
            Vector3 mtr = midCenter + flatRight * wallHalfSpan + up * SafetyWallTop;

            Vector3 obl = outerCenter - flatRight * wallHalfSpan + up * SafetyWallBottom;
            Vector3 obr = outerCenter + flatRight * wallHalfSpan + up * SafetyWallBottom;
            Vector3 otl = outerCenter - flatRight * wallHalfSpan + up * SafetyWallTop;
            Vector3 otr = outerCenter + flatRight * wallHalfSpan + up * SafetyWallTop;

            Color col = Color.white;
            // Inner face and mid baffle face +flatFwd (pushing reversing cars cleanly back onto the road).
            startCapBuf.AddQuad(ibl, ibr, itl, itr, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f), col);
            startCapBuf.AddQuad(mbl, mbr, mtl, mtr, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f), col);
            // Outer face faces -flatFwd.
            startCapBuf.AddQuad(obl, otl, obr, otr, new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(1f, 0f), new Vector2(1f, 1f), col);
            // Top (+up), Bottom (-up), Left (-right), Right (+right).
            startCapBuf.AddQuad(itl, itr, otl, otr, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f), col);
            startCapBuf.AddQuad(obl, obr, ibl, ibr, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f), col);
            startCapBuf.AddQuad(ibl, itl, obl, otl, new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(1f, 0f), new Vector2(1f, 1f), col);
            startCapBuf.AddQuad(obr, otr, ibr, itr, new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(1f, 0f), new Vector2(1f, 1f), col);

            // Visible W-beam backstop rail spanning directly across the road in front of the invisible start cap wall.
            float railHalfSpan = hw + GuardrailInnerOffset + GuardrailThickness;
            Vector3 railLineCenter = startSample.position - flatFwd * (StartCapInnerOffset - 0.17f);
            Vector3 railSweepRight = Vector3.Cross(up, flatRight).normalized; // equals -flatFwd
            var railStart = new WallFrame
            {
                anchor = railLineCenter - flatRight * railHalfSpan,
                forward = flatRight,
                right = railSweepRight,
                up = up,
                innerOffset = 0f,
                v = 0f
            };
            var railEnd = new WallFrame
            {
                anchor = railLineCenter + flatRight * railHalfSpan,
                forward = flatRight,
                right = railSweepRight,
                up = up,
                innerOffset = 0f,
                v = (railHalfSpan * 2f) / 8f
            };
            AppendGuardrailCap(guardrailBuf, railStart, 1f, false);
            AppendGuardrailSegment(guardrailBuf, railStart, railEnd, 1f);
            AppendGuardrailCap(guardrailBuf, railEnd, 1f, true);
        }

        private static void AppendSummitRimEnclosure(
            MeshBuffer swLeftBuf,
            MeshBuffer swRightBuf,
            MeshBuffer grLeftBuf,
            MeshBuffer grRightBuf,
            List<RoadsideAnchor> guardrailPosts,
            CourseSample endSample,
            Vector3 endFlatFwd,
            Vector3 endFlatRight,
            Vector3 plazaCenter,
            float plazaWallRadius,
            float wallInnerHalfSpan,
            bool hadRoadGuardrail)
        {
            const int arcSegsPerSide = 16;
            float entrySin = Mathf.Clamp(wallInnerHalfSpan / plazaWallRadius, 0f, 0.99f);
            float beta = Mathf.Asin(entrySin);
            float thetaLeftStart = -Mathf.PI + beta;
            float thetaRightStart = Mathf.PI - beta;
            float apexOverlap = 0.05f;

            float endHw = endSample.width * 0.5f;
            float endV = endSample.distance / 8f;
            float grOffsetDelta = GuardrailInnerOffset - SafetyWallInnerOffset;

            WallFrame prevLeftSw = MakeWallFrame(endSample, wallInnerHalfSpan, endV);
            WallFrame prevLeftGr = MakeWallFrame(endSample, endHw + GuardrailInnerOffset, endV);
            if (!hadRoadGuardrail)
            {
                AppendGuardrailCap(grLeftBuf, prevLeftGr, -1f, false);
            }

            float leftV = endV;
            float lastLeftPostArc = 0f;
            for (int i = 0; i <= arcSegsPerSide; i++)
            {
                float t = i / (float)arcSegsPerSide;
                float theta = Mathf.Lerp(thetaLeftStart, apexOverlap, t);
                Vector3 radialOut = Mathf.Sin(theta) * endFlatRight + Mathf.Cos(theta) * endFlatFwd;
                Vector3 tangentCW = (Mathf.Cos(theta) * endFlatRight - Mathf.Sin(theta) * endFlatFwd).normalized;
                Vector3 arcRightInward = Vector3.Cross(Vector3.up, tangentCW).normalized;
                Vector3 pos = new Vector3(
                    plazaCenter.x + radialOut.x * plazaWallRadius,
                    endSample.position.y,
                    plazaCenter.z + radialOut.z * plazaWallRadius);

                if (i > 0)
                {
                    leftV += Vector3.Distance(prevLeftSw.anchor - prevLeftSw.right * prevLeftSw.innerOffset, pos) / 8f;
                }

                var curSw = new WallFrame
                {
                    anchor = pos,
                    forward = tangentCW,
                    right = arcRightInward,
                    up = Vector3.up,
                    innerOffset = 0f,
                    v = leftV
                };
                var curGr = new WallFrame
                {
                    anchor = pos + radialOut * grOffsetDelta,
                    forward = tangentCW,
                    right = arcRightInward,
                    up = Vector3.up,
                    innerOffset = 0f,
                    v = leftV
                };

                AppendSafetyWallSegment(swLeftBuf, prevLeftSw, curSw, -1f);
                AppendGuardrailSegment(grLeftBuf, prevLeftGr, curGr, -1f);

                float arcLen = (theta - thetaLeftStart) * plazaWallRadius;
                if (i > 0 && i < arcSegsPerSide && arcLen - lastLeftPostArc >= 4.0f)
                {
                    lastLeftPostArc = arcLen;
                    guardrailPosts.Add(new RoadsideAnchor
                    {
                        position = pos + radialOut * (grOffsetDelta + GuardrailThickness * 0.65f),
                        rotation = Quaternion.LookRotation(tangentCW, Vector3.up),
                        zone = RouteZone.Zirve
                    });
                }

                prevLeftSw = curSw;
                prevLeftGr = curGr;
            }
            AppendSafetyWallCap(swLeftBuf, prevLeftSw, -1f, true);
            AppendGuardrailCap(grLeftBuf, prevLeftGr, -1f, true);

            WallFrame prevRightSw = MakeWallFrame(endSample, wallInnerHalfSpan, endV);
            WallFrame prevRightGr = MakeWallFrame(endSample, endHw + GuardrailInnerOffset, endV);
            if (!hadRoadGuardrail)
            {
                AppendGuardrailCap(grRightBuf, prevRightGr, 1f, false);
            }

            float rightV = endV;
            float lastRightPostArc = 0f;
            for (int i = 0; i <= arcSegsPerSide; i++)
            {
                float t = i / (float)arcSegsPerSide;
                float theta = Mathf.Lerp(thetaRightStart, -apexOverlap, t);
                Vector3 radialOut = Mathf.Sin(theta) * endFlatRight + Mathf.Cos(theta) * endFlatFwd;
                Vector3 arcFwd = (-Mathf.Cos(theta) * endFlatRight + Mathf.Sin(theta) * endFlatFwd).normalized;
                Vector3 arcRightOutward = Vector3.Cross(Vector3.up, arcFwd).normalized;
                Vector3 pos = new Vector3(
                    plazaCenter.x + radialOut.x * plazaWallRadius,
                    endSample.position.y,
                    plazaCenter.z + radialOut.z * plazaWallRadius);

                if (i > 0)
                {
                    rightV += Vector3.Distance(prevRightSw.anchor + prevRightSw.right * prevRightSw.innerOffset, pos) / 8f;
                }

                var curSw = new WallFrame
                {
                    anchor = pos,
                    forward = arcFwd,
                    right = arcRightOutward,
                    up = Vector3.up,
                    innerOffset = 0f,
                    v = rightV
                };
                var curGr = new WallFrame
                {
                    anchor = pos + radialOut * grOffsetDelta,
                    forward = arcFwd,
                    right = arcRightOutward,
                    up = Vector3.up,
                    innerOffset = 0f,
                    v = rightV
                };

                AppendSafetyWallSegment(swRightBuf, prevRightSw, curSw, 1f);
                AppendGuardrailSegment(grRightBuf, prevRightGr, curGr, 1f);

                float arcLen = (thetaRightStart - theta) * plazaWallRadius;
                if (i > 0 && i < arcSegsPerSide && arcLen - lastRightPostArc >= 4.0f)
                {
                    lastRightPostArc = arcLen;
                    guardrailPosts.Add(new RoadsideAnchor
                    {
                        position = pos + radialOut * (grOffsetDelta + GuardrailThickness * 0.65f),
                        rotation = Quaternion.LookRotation(arcFwd, Vector3.up),
                        zone = RouteZone.Zirve
                    });
                }

                prevRightSw = curSw;
                prevRightGr = curGr;
            }
            AppendSafetyWallCap(swRightBuf, prevRightSw, 1f, true);
            AppendGuardrailCap(grRightBuf, prevRightGr, 1f, true);
        }

        private static Vector3[] BuildCurbProfile(CourseSample s, float side, float hw, float hScale)
        {
            float hTop = 0.065f * hScale;
            float hEdge = 0.015f * hScale;
            float[] offsets = { hw - 0.32f, hw, hw + 0.22f, hw + 0.32f, hw + 0.32f, hw - 0.32f };
            float[] heights = { 0.004f, hTop, hTop, hEdge, -0.02f, -0.02f };
            var pts = new Vector3[6];

            if (side > 0f)
            {
                for (int i = 0; i < 6; i++)
                {
                    pts[i] = s.position + s.right * offsets[i] + s.up * heights[i];
                }
            }
            else
            {
                for (int i = 0; i < 6; i++)
                {
                    int src = 5 - i;
                    pts[i] = s.position - s.right * offsets[src] + s.up * heights[src];
                }
            }
            return pts;
        }

        private static void AppendApexCurbSegment(
            MeshBuffer buf,
            CourseSample s0,
            CourseSample s1,
            float side,
            float hw0,
            float hw1,
            float hScale0,
            float hScale1)
        {
            Vector3[] p0 = BuildCurbProfile(s0, side, hw0, hScale0);
            Vector3[] p1 = BuildCurbProfile(s1, side, hw1, hScale1);

            bool isOrangeRed = (Mathf.FloorToInt(s0.distance / 1.8f) & 1) == 0;
            Color col = isOrangeRed
                ? new Color(0.95f, 0.22f, 0.07f, 1f)
                : new Color(0.97f, 0.97f, 0.97f, 1f);

            float v0 = s0.distance / 3.6f;
            float v1 = s1.distance / 3.6f;

            for (int m = 0; m < 6; m++)
            {
                int next = (m + 1) % 6;
                buf.AddQuad(
                    p0[m], p1[m], p0[next], p1[next],
                    new Vector2(m / 6f, v0), new Vector2(m / 6f, v1),
                    new Vector2((m + 1) / 6f, v0), new Vector2((m + 1) / 6f, v1),
                    col);
            }
        }

        private static void AppendBridgeDeck(MeshBuffer buf, CourseSample s0, CourseSample s1, float hw0, float hw1, float v0, float v1)
        {
            const float depth = 1.60f;
            Color col = Color.white;

            Vector3 lt0 = s0.position - s0.right * hw0;
            Vector3 lt1 = s1.position - s1.right * hw1;
            Vector3 rt0 = s0.position + s0.right * hw0;
            Vector3 rt1 = s1.position + s1.right * hw1;

            Vector3 lb0 = lt0 - s0.up * depth + s0.right * 0.55f;
            Vector3 lb1 = lt1 - s1.up * depth + s1.right * 0.55f;
            Vector3 rb0 = rt0 - s0.up * depth - s0.right * 0.55f;
            Vector3 rb1 = rt1 - s1.up * depth - s1.right * 0.55f;

            buf.AddQuad(rb0, rb1, lb0, lb1, new Vector2(0f, v0), new Vector2(0f, v1), new Vector2(1f, v0), new Vector2(1f, v1), col);
            buf.AddQuad(lb0, lb1, lt0, lt1, new Vector2(0f, v0), new Vector2(0f, v1), new Vector2(0.4f, v0), new Vector2(0.4f, v1), col);
            buf.AddQuad(rt0, rt1, rb0, rb1, new Vector2(0f, v0), new Vector2(0f, v1), new Vector2(0.4f, v0), new Vector2(0.4f, v1), col);
        }

        private static void AppendBridgeDeckCap(MeshBuffer buf, CourseSample s, float hw, bool isEndCap)
        {
            const float depth = 1.60f;
            Vector3 lt = s.position - s.right * hw;
            Vector3 rt = s.position + s.right * hw;
            Vector3 lb = lt - s.up * depth + s.right * 0.55f;
            Vector3 rb = rt - s.up * depth - s.right * 0.55f;

            if (isEndCap)
            {
                buf.AddQuad(lb, rb, lt, rt, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f), Color.white);
            }
            else
            {
                buf.AddQuad(lb, lt, rb, rt, new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(1f, 0f), new Vector2(1f, 1f), Color.white);
            }
        }

        private static void AppendTunnelSegment(MeshBuffer buf, CourseSample s0, CourseSample s1, float halfSpan0, float halfSpan1, float height, float v0, float v1)
        {
            const int arcSegs = 12;
            Color col = Color.white;

            Vector3 lInBot0 = s0.position - s0.right * halfSpan0 + s0.up * TunnelBaseDrop;
            Vector3 lInBot1 = s1.position - s1.right * halfSpan1 + s1.up * TunnelBaseDrop;
            Vector3 lInTop0 = s0.position - s0.right * halfSpan0;
            Vector3 lInTop1 = s1.position - s1.right * halfSpan1;
            Vector3 lOutBot0 = s0.position - s0.right * (halfSpan0 + TunnelWallThickness) + s0.up * TunnelBaseDrop;
            Vector3 lOutBot1 = s1.position - s1.right * (halfSpan1 + TunnelWallThickness) + s1.up * TunnelBaseDrop;
            Vector3 lOutTop0 = s0.position - s0.right * (halfSpan0 + TunnelWallThickness);
            Vector3 lOutTop1 = s1.position - s1.right * (halfSpan1 + TunnelWallThickness);

            // Left foundation pier: inner faces +right, outer faces -right.
            buf.AddQuad(lInTop0, lInTop1, lInBot0, lInBot1, new Vector2(0f, v0), new Vector2(0f, v1), new Vector2(0.15f, v0), new Vector2(0.15f, v1), col);
            buf.AddQuad(lOutBot0, lOutBot1, lOutTop0, lOutTop1, new Vector2(0.15f, v0), new Vector2(0.15f, v1), new Vector2(0f, v0), new Vector2(0f, v1), col);

            Vector3 rInBot0 = s0.position + s0.right * halfSpan0 + s0.up * TunnelBaseDrop;
            Vector3 rInBot1 = s1.position + s1.right * halfSpan1 + s1.up * TunnelBaseDrop;
            Vector3 rInTop0 = s0.position + s0.right * halfSpan0;
            Vector3 rInTop1 = s1.position + s1.right * halfSpan1;
            Vector3 rOutBot0 = s0.position + s0.right * (halfSpan0 + TunnelWallThickness) + s0.up * TunnelBaseDrop;
            Vector3 rOutBot1 = s1.position + s1.right * (halfSpan1 + TunnelWallThickness) + s1.up * TunnelBaseDrop;
            Vector3 rOutTop0 = s0.position + s0.right * (halfSpan0 + TunnelWallThickness);
            Vector3 rOutTop1 = s1.position + s1.right * (halfSpan1 + TunnelWallThickness);

            // Right foundation pier: inner faces -right, outer faces +right.
            buf.AddQuad(rInBot0, rInBot1, rInTop0, rInTop1, new Vector2(0.85f, v0), new Vector2(0.85f, v1), new Vector2(1f, v0), new Vector2(1f, v1), col);
            buf.AddQuad(rOutTop0, rOutTop1, rOutBot0, rOutBot1, new Vector2(1f, v0), new Vector2(1f, v1), new Vector2(0.85f, v0), new Vector2(0.85f, v1), col);

            for (int j = 0; j < arcSegs; j++)
            {
                float tA = j / (float)arcSegs;
                float tB = (j + 1) / (float)arcSegs;
                float a0 = tA * Mathf.PI;
                float a1 = tB * Mathf.PI;

                float cos0 = -Mathf.Cos(a0);
                float sin0 = Mathf.Sin(a0);
                float cos1 = -Mathf.Cos(a1);
                float sin1 = Mathf.Sin(a1);

                Vector3 in0A = s0.position + s0.right * (cos0 * halfSpan0) + s0.up * (sin0 * height);
                Vector3 in1A = s1.position + s1.right * (cos0 * halfSpan1) + s1.up * (sin0 * height);
                Vector3 in0B = s0.position + s0.right * (cos1 * halfSpan0) + s0.up * (sin1 * height);
                Vector3 in1B = s1.position + s1.right * (cos1 * halfSpan1) + s1.up * (sin1 * height);

                Vector3 out0A = s0.position + s0.right * (cos0 * (halfSpan0 + TunnelWallThickness)) + s0.up * (sin0 * (height + TunnelWallThickness));
                Vector3 out1A = s1.position + s1.right * (cos0 * (halfSpan1 + TunnelWallThickness)) + s1.up * (sin0 * (height + TunnelWallThickness));
                Vector3 out0B = s0.position + s0.right * (cos1 * (halfSpan0 + TunnelWallThickness)) + s0.up * (sin1 * (height + TunnelWallThickness));
                Vector3 out1B = s1.position + s1.right * (cos1 * (halfSpan1 + TunnelWallThickness)) + s1.up * (sin1 * (height + TunnelWallThickness));

                buf.AddQuad(in0B, in1B, in0A, in1A, new Vector2(tB, v0), new Vector2(tB, v1), new Vector2(tA, v0), new Vector2(tA, v1), col);
                buf.AddQuad(out0A, out1A, out0B, out1B, new Vector2(tA, v0), new Vector2(tA, v1), new Vector2(tB, v0), new Vector2(tB, v1), col);
            }
        }

        private static void AppendTunnelPortalCap(MeshBuffer buf, CourseSample s, float halfSpan, bool isExitPortal)
        {
            const int arcSegs = 12;
            Color col = Color.white;
            float outerSpan = halfSpan + TunnelWallThickness;

            Vector3 lInBot = s.position - s.right * halfSpan + s.up * TunnelBaseDrop;
            Vector3 lOutBot = s.position - s.right * outerSpan + s.up * TunnelBaseDrop;
            Vector3 lInTop = s.position - s.right * halfSpan;
            Vector3 lOutTop = s.position - s.right * outerSpan;

            Vector3 rInBot = s.position + s.right * halfSpan + s.up * TunnelBaseDrop;
            Vector3 rOutBot = s.position + s.right * outerSpan + s.up * TunnelBaseDrop;
            Vector3 rInTop = s.position + s.right * halfSpan;
            Vector3 rOutTop = s.position + s.right * outerSpan;

            if (isExitPortal)
            {
                buf.AddQuad(lOutBot, lInBot, lOutTop, lInTop, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f), col);
                buf.AddQuad(rInBot, rOutBot, rInTop, rOutTop, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f), col);
            }
            else
            {
                buf.AddQuad(lInBot, lOutBot, lInTop, lOutTop, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f), col);
                buf.AddQuad(rOutBot, rInBot, rOutTop, rInTop, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f), col);
            }

            for (int j = 0; j < arcSegs; j++)
            {
                float tA = j / (float)arcSegs;
                float tB = (j + 1) / (float)arcSegs;
                float a0 = tA * Mathf.PI;
                float a1 = tB * Mathf.PI;

                float cos0 = -Mathf.Cos(a0);
                float sin0 = Mathf.Sin(a0);
                float cos1 = -Mathf.Cos(a1);
                float sin1 = Mathf.Sin(a1);

                Vector3 inA = s.position + s.right * (cos0 * halfSpan) + s.up * (sin0 * TunnelHeight);
                Vector3 inB = s.position + s.right * (cos1 * halfSpan) + s.up * (sin1 * TunnelHeight);
                Vector3 outA = s.position + s.right * (cos0 * outerSpan) + s.up * (sin0 * (TunnelHeight + TunnelWallThickness));
                Vector3 outB = s.position + s.right * (cos1 * outerSpan) + s.up * (sin1 * (TunnelHeight + TunnelWallThickness));

                if (isExitPortal)
                {
                    buf.AddQuad(outA, inA, outB, inB, new Vector2(0f, tA), new Vector2(1f, tA), new Vector2(0f, tB), new Vector2(1f, tB), col);
                }
                else
                {
                    buf.AddQuad(inA, outA, inB, outB, new Vector2(0f, tA), new Vector2(1f, tA), new Vector2(0f, tB), new Vector2(1f, tB), col);
                }
            }
        }

        private static Mesh BuildSummitPlazaMesh(Vector3 center, float radius, int segments)
        {
            var vertices = new List<Vector3>(segments * 3 + 1);
            var uvs = new List<Vector2>(segments * 3 + 1);
            var triangles = new List<int>(segments * 15);

            Vector3 flatCenter = center - Vector3.up * PlazaHeightDrop;
            vertices.Add(flatCenter);
            uvs.Add(new Vector2(0.5f, 0.5f));

            for (int i = 0; i < segments; i++)
            {
                float ang = (i / (float)segments) * Mathf.PI * 2f;
                float c = Mathf.Cos(ang);
                float s = Mathf.Sin(ang);
                vertices.Add(flatCenter + new Vector3(c * radius, 0f, s * radius));
                uvs.Add(new Vector2(0.5f + c * 0.5f, 0.5f + s * 0.5f));
            }

            for (int i = 0; i < segments; i++)
            {
                float ang = (i / (float)segments) * Mathf.PI * 2f;
                float c = Mathf.Cos(ang);
                float s = Mathf.Sin(ang);
                vertices.Add(flatCenter + new Vector3(c * (radius + 3.0f), -1.4f, s * (radius + 3.0f)));
                uvs.Add(new Vector2(0.5f + c * 0.6f, 0.5f + s * 0.6f));
            }

            for (int i = 0; i < segments; i++)
            {
                float ang = (i / (float)segments) * Mathf.PI * 2f;
                float c = Mathf.Cos(ang);
                float s = Mathf.Sin(ang);
                vertices.Add(flatCenter + new Vector3(c * (radius + 3.0f), -7.0f, s * (radius + 3.0f)));
                uvs.Add(new Vector2(0.5f + c * 0.6f, 0.2f));
            }

            for (int i = 0; i < segments; i++)
            {
                int next = (i + 1) % segments;
                int inner0 = 1 + i;
                int inner1 = 1 + next;
                int outer0 = 1 + segments + i;
                int outer1 = 1 + segments + next;
                int base0 = 1 + segments * 2 + i;
                int base1 = 1 + segments * 2 + next;

                // Top disk (+Y), sloped rim skirt (outward & up), vertical retaining skirt (outward).
                triangles.Add(0);
                triangles.Add(inner1);
                triangles.Add(inner0);

                triangles.Add(inner0);
                triangles.Add(inner1);
                triangles.Add(outer0);

                triangles.Add(outer0);
                triangles.Add(inner1);
                triangles.Add(outer1);

                triangles.Add(outer0);
                triangles.Add(outer1);
                triangles.Add(base0);

                triangles.Add(base0);
                triangles.Add(outer1);
                triangles.Add(base1);
            }

            var mesh = new Mesh { name = "SM_Procedural_SummitPlaza" };
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Vector3 FlattenNormalized(Vector3 v)
        {
            v.y = 0f;
            return v.sqrMagnitude > 1e-6f ? v.normalized : Vector3.forward;
        }
    }
}
