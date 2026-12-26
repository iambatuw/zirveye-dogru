using System;
using System.Collections.Generic;
using UnityEngine;

namespace ZirveyeDogru.Core
{
    public enum RouteZone
    {
        Otoban,
        Sehir,
        Kopru,
        Tunel,
        DagEtegi,
        VirajliDag,
        Zirve
    }

    [Serializable]
    public struct CourseSample
    {
        public Vector3 position;
        public Vector3 forward;
        public Vector3 right;
        public Vector3 up;
        public float distance;
        public float width;
        public float curvature;
        public RouteZone zone;
        public float bankingDegrees;
    }

    [Serializable]
    public struct CheckpointDef
    {
        public string label;
        public float distance;
        public Vector3 position;
        public Quaternion rotation;
        public float width;
        public RouteZone zone;
    }

    public class CourseSpline : MonoBehaviour
    {
        private struct ControlNode
        {
            public Vector3 position;
            public float width;
            public RouteZone zone;
            public float maxBankDeg;

            public ControlNode(float x, float y, float z, float width, RouteZone zone, float maxBankDeg = 0f)
            {
                position = new Vector3(x, y, z);
                this.width = width;
                this.zone = zone;
                this.maxBankDeg = maxBankDeg;
            }
        }

        [SerializeField] private int samplesPerSegment = 24;
        [SerializeField] private float maxBankingDegrees = 5.5f;

        private readonly List<CourseSample> _samples = new List<CourseSample>();
        private readonly List<CheckpointDef> _checkpoints = new List<CheckpointDef>();
        private float[] _signedCurvatures = Array.Empty<float>();
        private float _totalLength;
        private Vector3 _summitPosition;
        private Quaternion _summitRotation = Quaternion.identity;
        private float _finishDistance;
        private bool _isBuilt;

        public const float SummitPlateauRadius = 32f;

        public IReadOnlyList<CourseSample> Samples
        {
            get
            {
                EnsureBuilt();
                return _samples;
            }
        }

        public IReadOnlyList<CheckpointDef> Checkpoints
        {
            get
            {
                EnsureBuilt();
                return _checkpoints;
            }
        }

        public float TotalLength
        {
            get
            {
                EnsureBuilt();
                return _totalLength;
            }
        }

        public Vector3 SummitPosition
        {
            get
            {
                EnsureBuilt();
                return _summitPosition;
            }
        }

        public Quaternion SummitRotation
        {
            get
            {
                EnsureBuilt();
                return _summitRotation;
            }
        }

        public float FinishDistance
        {
            get
            {
                EnsureBuilt();
                return _finishDistance;
            }
        }

        private void Awake()
        {
            RebuildCourse();
        }

        private void EnsureBuilt()
        {
            if (!_isBuilt || _samples.Count < 2)
            {
                RebuildCourse();
            }
        }

        public void RebuildCourse()
        {
            ControlNode[] nodes = BuildControlNodes();
            _samples.Clear();
            _checkpoints.Clear();

            int subSteps = Mathf.Max(8, samplesPerSegment);
            var rawPositions = new List<Vector3>((nodes.Length - 1) * subSteps + 1);
            var rawWidths = new List<float>(rawPositions.Capacity);
            var rawZones = new List<RouteZone>(rawPositions.Capacity);
            var rawBankCaps = new List<float>(rawPositions.Capacity);

            for (int i = 0; i < nodes.Length - 1; i++)
            {
                Vector3 p0 = i > 0 ? nodes[i - 1].position : nodes[i].position - (nodes[i + 1].position - nodes[i].position);
                Vector3 p1 = nodes[i].position;
                Vector3 p2 = nodes[i + 1].position;
                Vector3 p3 = i + 2 < nodes.Length ? nodes[i + 2].position : nodes[i + 1].position + (nodes[i + 1].position - nodes[i].position);

                int steps = i == nodes.Length - 2 ? subSteps + 1 : subSteps;
                for (int s = 0; s < steps; s++)
                {
                    float u = s / (float)subSteps;
                    float smoothU = SmoothStep(u);
                    rawPositions.Add(EvaluateCentripetalCatmullRom(p0, p1, p2, p3, u));
                    rawWidths.Add(Mathf.Lerp(nodes[i].width, nodes[i + 1].width, smoothU));
                    rawZones.Add(u < 0.5f ? nodes[i].zone : nodes[i + 1].zone);
                    rawBankCaps.Add(Mathf.Lerp(nodes[i].maxBankDeg, nodes[i + 1].maxBankDeg, smoothU));
                }
            }

            int count = rawPositions.Count;
            var distances = new float[count];
            float cumulative = 0f;
            for (int i = 1; i < count; i++)
            {
                cumulative += Vector3.Distance(rawPositions[i - 1], rawPositions[i]);
                distances[i] = cumulative;
            }
            _totalLength = cumulative;

            var tangents = new Vector3[count];
            for (int i = 0; i < count; i++)
            {
                Vector3 prev = i > 0 ? rawPositions[i - 1] : rawPositions[i];
                Vector3 next = i < count - 1 ? rawPositions[i + 1] : rawPositions[i];
                Vector3 dir = next - prev;
                tangents[i] = dir.sqrMagnitude > 1e-6f ? dir.normalized : Vector3.forward;
            }

            var signedCurvatures = new float[count];
            for (int i = 1; i < count - 1; i++)
            {
                float ds = Mathf.Max(0.05f, distances[i + 1] - distances[i - 1]);
                Vector3 flatPrev = FlattenNormalized(tangents[i - 1]);
                Vector3 flatNext = FlattenNormalized(tangents[i + 1]);
                Vector3 flatRight = Vector3.Cross(Vector3.up, FlattenNormalized(tangents[i])).normalized;
                Vector3 dT = (flatNext - flatPrev) / ds;
                signedCurvatures[i] = Vector3.Dot(dT, flatRight);
            }

            float[] smoothedCurv = SmoothArray(signedCurvatures, 5);
            _signedCurvatures = smoothedCurv;

            float effectiveMaxBank = Mathf.Clamp(maxBankingDegrees, 0f, 6.0f);
            var rawBanks = new float[count];
            for (int i = 0; i < count; i++)
            {
                // Negative roll around forward drops the inner edge on right turns (positive curvature).
                float bankCap = Mathf.Min(effectiveMaxBank, rawBankCaps[i]);
                rawBanks[i] = Mathf.Clamp(-smoothedCurv[i] * 175f, -bankCap, bankCap);
            }
            float[] smoothedBanks = SmoothArray(rawBanks, 6);

            Vector3 matrixOffset = transform.position;
            Quaternion matrixRot = transform.rotation;

            for (int i = 0; i < count; i++)
            {
                Vector3 localPos = rawPositions[i];
                Vector3 localFwd = tangents[i];
                Vector3 flatFwd = FlattenNormalized(localFwd);
                Vector3 unbankedRight = Vector3.Cross(Vector3.up, flatFwd).normalized;
                Vector3 unbankedUp = Vector3.Cross(localFwd, unbankedRight).normalized;

                float bankDeg = Mathf.Clamp(smoothedBanks[i], -effectiveMaxBank, effectiveMaxBank);
                Quaternion bankRot = Quaternion.AngleAxis(bankDeg, localFwd);

                Vector3 worldPos = matrixOffset + matrixRot * localPos;
                Vector3 worldFwd = (matrixRot * localFwd).normalized;
                Vector3 worldRight = (matrixRot * (bankRot * unbankedRight)).normalized;
                Vector3 worldUp = (matrixRot * (bankRot * unbankedUp)).normalized;

                _samples.Add(new CourseSample
                {
                    position = worldPos,
                    forward = worldFwd,
                    right = worldRight,
                    up = worldUp,
                    distance = distances[i],
                    width = rawWidths[i],
                    curvature = Mathf.Abs(smoothedCurv[i]),
                    zone = rawZones[i],
                    bankingDegrees = bankDeg
                });
            }

            _isBuilt = true;
            BuildCheckpoints();
        }

        private void BuildCheckpoints()
        {
            float finishDist = FindZoneStartDistance(RouteZone.Zirve) + 74f;
            finishDist = Mathf.Clamp(finishDist, _totalLength * 0.85f, _totalLength - 28f);
            _finishDistance = finishDist;

            AddCheckpoint("Şehir Girişi", FindZoneStartDistance(RouteZone.Sehir));
            AddCheckpoint("Vadi Köprüsü", FindZoneStartDistance(RouteZone.Kopru));
            AddCheckpoint("Dağ Tüneli", FindZoneStartDistance(RouteZone.Tunel));
            AddCheckpoint("Dağ Eteği", FindZoneStartDistance(RouteZone.DagEtegi));
            AddCheckpoint("İlk Viraj", FindZoneStartDistance(RouteZone.VirajliDag) + 45f);
            AddCheckpoint("Yüksek Geçit", Mathf.Lerp(FindZoneStartDistance(RouteZone.VirajliDag), finishDist, 0.62f));

            CourseSample summit = SampleAtDistance(finishDist);
            _summitPosition = summit.position;
            _summitRotation = Quaternion.LookRotation(FlattenNormalized(summit.forward), Vector3.up);

            _checkpoints.Add(new CheckpointDef
            {
                label = "Zirve",
                distance = summit.distance,
                position = summit.position,
                rotation = _summitRotation,
                width = summit.width,
                zone = RouteZone.Zirve
            });
        }

        private void AddCheckpoint(string label, float targetDistance)
        {
            CourseSample s = SampleAtDistance(targetDistance);
            _checkpoints.Add(new CheckpointDef
            {
                label = label,
                distance = s.distance,
                position = s.position,
                rotation = Quaternion.LookRotation(FlattenNormalized(s.forward), Vector3.up),
                width = s.width,
                zone = s.zone
            });
        }

        private float FindZoneStartDistance(RouteZone zone)
        {
            for (int i = 0; i < _samples.Count; i++)
            {
                if (_samples[i].zone == zone)
                {
                    return _samples[i].distance;
                }
            }
            return 0f;
        }

        public CourseSample SampleAtDistance(float distance)
        {
            EnsureBuilt();

            if (distance <= 0f)
            {
                return _samples[0];
            }
            if (distance >= _totalLength)
            {
                return _samples[_samples.Count - 1];
            }

            int low = 0;
            int high = _samples.Count - 1;
            while (low + 1 < high)
            {
                int mid = (low + high) >> 1;
                if (_samples[mid].distance <= distance)
                {
                    low = mid;
                }
                else
                {
                    high = mid;
                }
            }

            CourseSample a = _samples[low];
            CourseSample b = _samples[high];
            float span = Mathf.Max(1e-5f, b.distance - a.distance);
            float t = Mathf.Clamp01((distance - a.distance) / span);
            return InterpolateSamples(a, b, t);
        }

        public CourseSample ProjectWorldPoint(Vector3 worldPos, float hintDistance = -1f)
        {
            EnsureBuilt();

            int bestIndex = 0;
            float bestDistSq = float.MaxValue;
            float bestT = 0f;

            if (hintDistance >= 0f && _samples.Count > 2)
            {
                int center = FindIndexForDistance(hintDistance);
                int window = 28;
                int start = Mathf.Max(0, center - window);
                int end = Mathf.Min(_samples.Count - 2, center + window);
                EvaluateRange(worldPos, start, end, ref bestIndex, ref bestT, ref bestDistSq);

                if (bestDistSq > 1600f)
                {
                    EvaluateRange(worldPos, 0, _samples.Count - 2, ref bestIndex, ref bestT, ref bestDistSq);
                }
            }
            else
            {
                EvaluateRange(worldPos, 0, _samples.Count - 2, ref bestIndex, ref bestT, ref bestDistSq);
            }

            return InterpolateSamples(_samples[bestIndex], _samples[bestIndex + 1], bestT);
        }

        public float GetLateralOffset(Vector3 worldPos, CourseSample sample)
        {
            return Vector3.Dot(worldPos - sample.position, sample.right);
        }

        public float MaxCurvatureAhead(float currentDistance, float lookAheadMeters, out float signedTurn)
        {
            EnsureBuilt();
            signedTurn = 0f;

            if (_samples.Count < 2 || _signedCurvatures.Length != _samples.Count || lookAheadMeters <= 0f)
            {
                return 0f;
            }

            float startDist = Mathf.Clamp(currentDistance, 0f, _totalLength);
            float endDist = Mathf.Clamp(startDist + lookAheadMeters, startDist, _totalLength);
            if (endDist <= startDist + 1e-4f)
            {
                return 0f;
            }

            int startIdx = FindIndexForDistance(startDist);
            int endIdx = Mathf.Min(_samples.Count - 1, FindIndexForDistance(endDist) + 1);

            float maxAbs = 0f;
            float bestSigned = 0f;
            for (int i = startIdx; i <= endIdx; i++)
            {
                float absCurv = Mathf.Abs(_signedCurvatures[i]);
                if (absCurv > maxAbs)
                {
                    maxAbs = absCurv;
                    bestSigned = _signedCurvatures[i];
                }
            }

            signedTurn = bestSigned;
            return maxAbs;
        }

        public int GetCurrentZoneIndex(RouteZone zone)
        {
            return Mathf.Clamp((int)zone, 0, (int)RouteZone.Zirve);
        }

        public Vector2[] GetMinimapPolyline(int targetCount = 120)
        {
            EnsureBuilt();

            int count = Mathf.Max(2, targetCount);
            var points = new Vector2[count];
            for (int i = 0; i < count; i++)
            {
                float d = (i / (float)(count - 1)) * _totalLength;
                Vector3 pos = SampleAtDistance(d).position;
                points[i] = new Vector2(pos.x, pos.z);
            }
            return points;
        }

        private void EvaluateRange(Vector3 worldPos, int start, int end, ref int bestIndex, ref float bestT, ref float bestDistSq)
        {
            for (int i = start; i <= end; i++)
            {
                Vector3 a = _samples[i].position;
                Vector3 b = _samples[i + 1].position;
                Vector3 ab = b - a;
                float lenSq = ab.sqrMagnitude;
                float t = lenSq > 1e-6f ? Mathf.Clamp01(Vector3.Dot(worldPos - a, ab) / lenSq) : 0f;
                Vector3 closest = a + ab * t;
                float distSq = (worldPos - closest).sqrMagnitude;
                if (distSq < bestDistSq)
                {
                    bestDistSq = distSq;
                    bestIndex = i;
                    bestT = t;
                }
            }
        }

        private int FindIndexForDistance(float distance)
        {
            int low = 0;
            int high = _samples.Count - 1;
            while (low + 1 < high)
            {
                int mid = (low + high) >> 1;
                if (_samples[mid].distance <= distance)
                {
                    low = mid;
                }
                else
                {
                    high = mid;
                }
            }
            return low;
        }

        private static CourseSample InterpolateSamples(CourseSample a, CourseSample b, float t)
        {
            Vector3 fwd = Vector3.Slerp(a.forward, b.forward, t).normalized;
            Vector3 up = Vector3.Slerp(a.up, b.up, t).normalized;
            Vector3 right = Vector3.Cross(up, fwd).normalized;
            up = Vector3.Cross(fwd, right).normalized;

            return new CourseSample
            {
                position = Vector3.Lerp(a.position, b.position, t),
                forward = fwd,
                right = right,
                up = up,
                distance = Mathf.Lerp(a.distance, b.distance, t),
                width = Mathf.Lerp(a.width, b.width, t),
                curvature = Mathf.Lerp(a.curvature, b.curvature, t),
                zone = t < 0.5f ? a.zone : b.zone,
                bankingDegrees = Mathf.Lerp(a.bankingDegrees, b.bankingDegrees, t)
            };
        }

        // Centripetal parameterization prevents overshoot and cusps when leg chords meet tight hairpin chords.
        private static Vector3 EvaluateCentripetalCatmullRom(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float u)
        {
            const float alpha = 0.5f;
            float t0 = 0f;
            float t1 = t0 + Mathf.Pow(Mathf.Max(1e-4f, Vector3.Distance(p0, p1)), alpha);
            float t2 = t1 + Mathf.Pow(Mathf.Max(1e-4f, Vector3.Distance(p1, p2)), alpha);
            float t3 = t2 + Mathf.Pow(Mathf.Max(1e-4f, Vector3.Distance(p2, p3)), alpha);

            float t = Mathf.Lerp(t1, t2, u);

            Vector3 a1 = ((t1 - t) * p0 + (t - t0) * p1) / Mathf.Max(1e-5f, t1 - t0);
            Vector3 a2 = ((t2 - t) * p1 + (t - t1) * p2) / Mathf.Max(1e-5f, t2 - t1);
            Vector3 a3 = ((t3 - t) * p2 + (t - t2) * p3) / Mathf.Max(1e-5f, t3 - t2);

            Vector3 b1 = ((t2 - t) * a1 + (t - t0) * a2) / Mathf.Max(1e-5f, t2 - t0);
            Vector3 b2 = ((t3 - t) * a2 + (t - t1) * a3) / Mathf.Max(1e-5f, t3 - t1);

            return ((t2 - t) * b1 + (t - t1) * b2) / Mathf.Max(1e-5f, t2 - t1);
        }

        private static float[] SmoothArray(float[] values, int radius)
        {
            int n = values.Length;
            var result = new float[n];
            for (int i = 0; i < n; i++)
            {
                float sum = 0f;
                int count = 0;
                int start = Mathf.Max(0, i - radius);
                int end = Mathf.Min(n - 1, i + radius);
                for (int j = start; j <= end; j++)
                {
                    sum += values[j];
                    count++;
                }
                result[i] = count > 0 ? sum / count : 0f;
            }
            return result;
        }

        private static Vector3 FlattenNormalized(Vector3 v)
        {
            v.y = 0f;
            return v.sqrMagnitude > 1e-6f ? v.normalized : Vector3.forward;
        }

        private static float SmoothStep(float t)
        {
            return t * t * (3f - 2f * t);
        }

        // Authored as ~3.71 km continuous climb (max grade 8.42%, C2-smooth vertical profile)
        // aiming straight +Z toward Summit (0, 204.49, 1484) with 3 wide R=36 m hairpins (edge clearance >= 57.9 m).
        private static ControlNode[] BuildControlNodes()
        {
            return new[]
            {
                new ControlNode(0.00f, 0.000f, 0.00f, 15.0f, RouteZone.Otoban, 0.0f),
                new ControlNode(0.00f, 0.000f, 90.00f, 15.0f, RouteZone.Otoban, 0.0f),
                new ControlNode(0.00f, 0.000f, 180.00f, 15.0f, RouteZone.Otoban, 0.0f),
                new ControlNode(0.00f, 0.043f, 265.00f, 15.0f, RouteZone.Otoban, 0.0f),
                new ControlNode(20.00f, 0.472f, 345.00f, 15.0f, RouteZone.Otoban, 2.0f),
                new ControlNode(76.00f, 1.733f, 412.00f, 15.0f, RouteZone.Otoban, 2.5f),

                new ControlNode(156.00f, 3.775f, 458.00f, 15.0f, RouteZone.Sehir, 2.0f),
                new ControlNode(248.00f, 6.078f, 486.00f, 15.0f, RouteZone.Sehir, 1.5f),
                new ControlNode(342.00f, 8.424f, 512.00f, 15.0f, RouteZone.Sehir, 1.8f),
                new ControlNode(412.00f, 10.488f, 562.00f, 15.0f, RouteZone.Sehir, 2.5f),
                new ControlNode(428.00f, 12.164f, 628.00f, 15.0f, RouteZone.Sehir, 2.5f),

                new ControlNode(386.00f, 14.254f, 684.00f, 15.0f, RouteZone.Kopru, 0.0f),
                new ControlNode(304.00f, 17.705f, 710.00f, 15.0f, RouteZone.Kopru, 0.0f),
                new ControlNode(206.00f, 22.500f, 718.00f, 15.0f, RouteZone.Kopru, 0.0f),
                new ControlNode(108.00f, 27.401f, 722.00f, 15.0f, RouteZone.Kopru, 0.0f),

                new ControlNode(10.00f, 32.477f, 738.00f, 15.0f, RouteZone.Tunel, 1.2f),
                new ControlNode(-82.00f, 38.219f, 774.00f, 15.0f, RouteZone.Tunel, 1.5f),
                new ControlNode(-160.00f, 44.797f, 828.00f, 15.0f, RouteZone.Tunel, 1.5f),
                new ControlNode(-218.00f, 51.831f, 898.00f, 15.0f, RouteZone.Tunel, 1.5f),

                new ControlNode(-246.00f, 58.465f, 976.00f, 15.0f, RouteZone.DagEtegi, 2.5f),
                new ControlNode(-244.00f, 63.425f, 1038.00f, 13.6f, RouteZone.DagEtegi, 3.5f),
                new ControlNode(-204.00f, 68.425f, 1086.00f, 12.4f, RouteZone.DagEtegi, 3.5f),
                new ControlNode(-138.00f, 73.865f, 1102.00f, 11.5f, RouteZone.DagEtegi, 3.0f),

                new ControlNode(-90.00f, 77.705f, 1104.00f, 10.4f, RouteZone.VirajliDag, 2.5f),
                new ControlNode(-10.00f, 84.105f, 1104.00f, 10.4f, RouteZone.VirajliDag, 2.5f),
                new ControlNode(70.00f, 90.505f, 1104.00f, 10.4f, RouteZone.VirajliDag, 2.5f),
                new ControlNode(142.00f, 96.265f, 1104.00f, 10.4f, RouteZone.VirajliDag, 3.5f),
                new ControlNode(176.00f, 98.985f, 1104.00f, 10.4f, RouteZone.VirajliDag, 4.5f),
                new ControlNode(194.00f, 100.425f, 1104.00f, 10.4f, RouteZone.VirajliDag, 5.0f),
                new ControlNode(208.00f, 101.545f, 1104.00f, 10.4f, RouteZone.VirajliDag, 5.5f),
                new ControlNode(221.78f, 102.665f, 1106.74f, 10.4f, RouteZone.VirajliDag, 5.5f),
                new ControlNode(233.46f, 103.785f, 1114.54f, 10.4f, RouteZone.VirajliDag, 5.5f),
                new ControlNode(241.26f, 104.905f, 1126.22f, 10.4f, RouteZone.VirajliDag, 5.5f),
                new ControlNode(244.00f, 106.045f, 1140.00f, 10.4f, RouteZone.VirajliDag, 5.5f),
                new ControlNode(241.26f, 107.165f, 1153.78f, 10.4f, RouteZone.VirajliDag, 5.5f),
                new ControlNode(233.46f, 108.285f, 1165.46f, 10.4f, RouteZone.VirajliDag, 5.5f),
                new ControlNode(221.78f, 109.405f, 1173.26f, 10.4f, RouteZone.VirajliDag, 5.5f),
                new ControlNode(208.00f, 110.525f, 1176.00f, 10.4f, RouteZone.VirajliDag, 5.5f),
                new ControlNode(194.00f, 111.645f, 1176.00f, 10.4f, RouteZone.VirajliDag, 5.0f),
                new ControlNode(176.00f, 113.085f, 1176.00f, 10.4f, RouteZone.VirajliDag, 4.5f),
                new ControlNode(140.00f, 115.965f, 1176.00f, 10.4f, RouteZone.VirajliDag, 3.0f),
                new ControlNode(66.00f, 121.885f, 1176.00f, 10.4f, RouteZone.VirajliDag, 2.0f),
                new ControlNode(-14.00f, 128.285f, 1176.00f, 10.4f, RouteZone.VirajliDag, 2.0f),
                new ControlNode(-94.00f, 134.685f, 1176.00f, 10.4f, RouteZone.VirajliDag, 2.0f),
                new ControlNode(-160.00f, 139.965f, 1176.00f, 10.4f, RouteZone.VirajliDag, 3.5f),
                new ControlNode(-184.00f, 141.885f, 1176.00f, 10.4f, RouteZone.VirajliDag, 4.5f),
                new ControlNode(-198.00f, 143.005f, 1176.00f, 10.4f, RouteZone.VirajliDag, 5.0f),
                new ControlNode(-212.00f, 144.125f, 1176.00f, 10.4f, RouteZone.VirajliDag, 5.5f),
                new ControlNode(-225.78f, 145.265f, 1178.74f, 10.4f, RouteZone.VirajliDag, 5.5f),
                new ControlNode(-237.46f, 146.385f, 1186.54f, 10.4f, RouteZone.VirajliDag, 5.5f),
                new ControlNode(-245.26f, 147.505f, 1198.22f, 10.4f, RouteZone.VirajliDag, 5.5f),
                new ControlNode(-248.00f, 148.625f, 1212.00f, 10.4f, RouteZone.VirajliDag, 5.5f),
                new ControlNode(-245.26f, 149.745f, 1225.78f, 10.4f, RouteZone.VirajliDag, 5.5f),
                new ControlNode(-237.46f, 150.865f, 1237.46f, 10.4f, RouteZone.VirajliDag, 5.5f),
                new ControlNode(-225.78f, 152.005f, 1245.26f, 10.4f, RouteZone.VirajliDag, 5.5f),
                new ControlNode(-212.00f, 153.125f, 1248.00f, 10.4f, RouteZone.VirajliDag, 5.5f),
                new ControlNode(-198.00f, 154.245f, 1248.00f, 10.4f, RouteZone.VirajliDag, 5.0f),
                new ControlNode(-184.00f, 155.365f, 1248.00f, 10.4f, RouteZone.VirajliDag, 4.5f),
                new ControlNode(-150.00f, 158.085f, 1248.00f, 10.4f, RouteZone.VirajliDag, 3.0f),
                new ControlNode(-76.00f, 164.005f, 1248.00f, 10.4f, RouteZone.VirajliDag, 2.0f),
                new ControlNode(4.00f, 170.405f, 1248.00f, 10.4f, RouteZone.VirajliDag, 2.0f),
                new ControlNode(84.00f, 176.805f, 1248.00f, 10.4f, RouteZone.VirajliDag, 2.5f),
                new ControlNode(128.00f, 180.325f, 1248.00f, 10.4f, RouteZone.VirajliDag, 3.5f),
                new ControlNode(150.00f, 182.085f, 1248.00f, 10.4f, RouteZone.VirajliDag, 4.5f),
                new ControlNode(162.00f, 183.045f, 1248.00f, 10.4f, RouteZone.VirajliDag, 5.0f),
                new ControlNode(176.00f, 184.165f, 1248.00f, 10.4f, RouteZone.VirajliDag, 5.5f),
                new ControlNode(189.78f, 185.285f, 1250.74f, 10.4f, RouteZone.VirajliDag, 5.5f),
                new ControlNode(201.46f, 186.405f, 1258.54f, 10.4f, RouteZone.VirajliDag, 5.5f),
                new ControlNode(209.26f, 187.525f, 1270.22f, 10.4f, RouteZone.VirajliDag, 5.5f),
                new ControlNode(212.00f, 188.665f, 1284.00f, 10.4f, RouteZone.VirajliDag, 5.5f),
                new ControlNode(209.26f, 189.785f, 1297.78f, 10.4f, RouteZone.VirajliDag, 5.5f),
                new ControlNode(201.46f, 190.905f, 1309.46f, 10.4f, RouteZone.VirajliDag, 5.5f),
                new ControlNode(189.78f, 192.025f, 1317.26f, 10.4f, RouteZone.VirajliDag, 5.5f),
                new ControlNode(176.00f, 193.145f, 1320.00f, 10.4f, RouteZone.VirajliDag, 5.5f),
                new ControlNode(162.00f, 194.265f, 1320.00f, 10.4f, RouteZone.VirajliDag, 5.0f),
                new ControlNode(144.00f, 195.705f, 1320.00f, 10.4f, RouteZone.VirajliDag, 4.0f),
                new ControlNode(102.00f, 199.056f, 1324.00f, 10.4f, RouteZone.VirajliDag, 3.0f),
                new ControlNode(48.00f, 202.843f, 1348.00f, 10.4f, RouteZone.VirajliDag, 2.5f),
                new ControlNode(10.00f, 204.354f, 1392.00f, 10.4f, RouteZone.VirajliDag, 1.5f),

                new ControlNode(0.00f, 204.484f, 1428.00f, 16.0f, RouteZone.Zirve, 0.0f),
                new ControlNode(0.00f, 204.486f, 1456.00f, 16.0f, RouteZone.Zirve, 0.0f),
                new ControlNode(0.00f, 204.486f, 1484.00f, 16.0f, RouteZone.Zirve, 0.0f),
                new ControlNode(0.00f, 204.486f, 1512.00f, 16.0f, RouteZone.Zirve, 0.0f)
            };
        }
    }
}
