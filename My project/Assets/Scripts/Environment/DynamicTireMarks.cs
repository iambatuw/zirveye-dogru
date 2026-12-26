using UnityEngine;
using UnityEngine.Rendering;
using ZirveyeDogru.Vehicle;

namespace ZirveyeDogru.Environment
{
    public class DynamicTireMarks : MonoBehaviour
    {
        private const int MaxSegments = 240;
        private const int MaxVertices = MaxSegments * 4;
        private const int MaxIndices = MaxSegments * 6;
        private const float SurfaceOffsetMeters = 0.025f;

        public ArcadeCarController car;
        public Material trailMaterial;
        public float markWidth = 0.28f;
        public float minSegmentLength = 0.35f;
        public float maxSegmentBreakDistance = 2.5f;
        public float fadeSpeed = 0.09f;

        private sealed class WheelTrail
        {
            public GameObject host;
            public Mesh mesh;
            public Vector3[] vertices;
            public Color32[] colors;
            public Vector2[] uvs;
            public int[] indices;
            public float[] alpha;
            public int head;
            public int count;
            public bool hasLastPoint;
            public Vector3 lastLeft;
            public Vector3 lastRight;
            public Vector3 lastCenter;
            public byte r;
            public byte g;
            public byte b;
        }

        private WheelTrail[] _trails;
        private Material _runtimeMaterial;
        private bool _ownsMaterial;
        private WheelCollider[] _boundWheels;
        private float _nextCarLookupTime;

        private void Start()
        {
            if (car == null)
                car = FindAnyObjectByType<ArcadeCarController>();

            InitializeTrails();
        }

        private void LateUpdate()
        {
            if (car == null)
            {
                if (Time.time < _nextCarLookupTime)
                    return;

                car = FindAnyObjectByType<ArcadeCarController>();
                _nextCarLookupTime = Time.time + 0.5f;
                if (car == null)
                    return;
            }

            if (_trails == null || _boundWheels != car.AllWheels)
                InitializeTrails();

            if (_trails == null)
                return;

            float dt = Time.deltaTime;
            bool isSnow = car.IsSlipperySurface;
            bool globalSlip = car.SlipIntensity > 0.22f || (car.IsBraking && car.SpeedKmh > 35f);

            for (int i = 0; i < _trails.Length; i++)
            {
                WheelTrail trail = _trails[i];
                WheelCollider wheel = _boundWheels[i];

                bool changed = FadeTrail(trail, dt, out bool anyVisible);
                bool emitted = false;

                if (wheel != null && wheel.GetGroundHit(out WheelHit hit))
                {
                    bool rearWheel = i >= 2;
                    bool shouldEmit = isSnow
                        ? car.SpeedKmh > 6f
                        : (rearWheel ? globalSlip : (car.SlipIntensity > 0.42f || (car.IsBraking && car.SpeedKmh > 55f)));

                    if (shouldEmit)
                    {
                        float strength = isSnow
                            ? Mathf.Clamp01(0.48f + car.SpeedKmh * 0.008f)
                            : Mathf.Clamp01(Mathf.Max(car.SlipIntensity, car.IsBraking ? 0.60f : 0f));

                        Color32 markColor = isSnow
                            ? new Color32(178, 192, 208, (byte)Mathf.Clamp(strength * 195f, 0f, 255f))
                            : new Color32(12, 14, 18, (byte)Mathf.Clamp(strength * 225f, 0f, 255f));

                        Vector3 normal = hit.normal.sqrMagnitude > 0.01f ? hit.normal.normalized : Vector3.up;
                        Vector3 point = hit.point + normal * SurfaceOffsetMeters;
                        Vector3 right = Vector3.Cross(normal, car.transform.forward);
                        if (right.sqrMagnitude < 0.001f)
                            right = car.transform.right;
                        right = right.normalized * (markWidth * 0.5f);

                        emitted = EmitPoint(trail, point, right, markColor);
                    }
                    else
                    {
                        trail.hasLastPoint = false;
                    }
                }
                else
                {
                    trail.hasLastPoint = false;
                }

                if (changed || emitted)
                    UploadMesh(trail);

                if (!anyVisible && !emitted && trail.count > 0)
                {
                    trail.count = 0;
                    trail.head = 0;
                }
            }
        }

        private void OnDestroy()
        {
            if (_trails != null)
            {
                for (int i = 0; i < _trails.Length; i++)
                {
                    if (_trails[i]?.mesh != null)
                        Destroy(_trails[i].mesh);
                    if (_trails[i]?.host != null)
                        Destroy(_trails[i].host);
                }
            }

            if (_ownsMaterial && _runtimeMaterial != null)
                Destroy(_runtimeMaterial);
        }

        public void ClearAllMarks()
        {
            if (_trails == null)
                return;

            for (int i = 0; i < _trails.Length; i++)
            {
                WheelTrail trail = _trails[i];
                trail.head = 0;
                trail.count = 0;
                trail.hasLastPoint = false;
                for (int s = 0; s < MaxSegments; s++)
                {
                    trail.alpha[s] = 0f;
                    int v = s * 4;
                    trail.vertices[v] = Vector3.zero;
                    trail.vertices[v + 1] = Vector3.zero;
                    trail.vertices[v + 2] = Vector3.zero;
                    trail.vertices[v + 3] = Vector3.zero;
                    Color32 clear = new Color32(0, 0, 0, 0);
                    trail.colors[v] = clear;
                    trail.colors[v + 1] = clear;
                    trail.colors[v + 2] = clear;
                    trail.colors[v + 3] = clear;
                }

                UploadMesh(trail);
            }
        }

        private void InitializeTrails()
        {
            if (car == null || car.AllWheels == null || car.AllWheels.Length == 0)
                return;

            if (_trails != null)
            {
                for (int i = 0; i < _trails.Length; i++)
                {
                    if (_trails[i]?.mesh != null)
                        Destroy(_trails[i].mesh);
                    if (_trails[i]?.host != null)
                        Destroy(_trails[i].host);
                }
            }

            if (_runtimeMaterial == null)
            {
                if (trailMaterial != null)
                {
                    _runtimeMaterial = trailMaterial;
                    _ownsMaterial = false;
                }
                else
                {
                    Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
                    if (shader == null)
                        shader = Shader.Find("Sprites/Default");

                    _runtimeMaterial = new Material(shader);
                    _runtimeMaterial.SetFloat("_Surface", 1f);
                    _runtimeMaterial.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
                    _runtimeMaterial.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                    _runtimeMaterial.SetInt("_ZWrite", 0);
                    _runtimeMaterial.renderQueue = (int)RenderQueue.Transparent;
                    _ownsMaterial = true;
                }
            }

            _boundWheels = car.AllWheels;
            _trails = new WheelTrail[_boundWheels.Length];

            for (int i = 0; i < _boundWheels.Length; i++)
            {
                var host = new GameObject($"TireTrail_{i}");
                host.transform.SetParent(transform, false);
                host.transform.position = Vector3.zero;
                host.transform.rotation = Quaternion.identity;

                var filter = host.AddComponent<MeshFilter>();
                var rend = host.AddComponent<MeshRenderer>();
                rend.sharedMaterial = _runtimeMaterial;
                rend.shadowCastingMode = ShadowCastingMode.Off;
                rend.receiveShadows = false;

                var mesh = new Mesh
                {
                    name = $"TireMarksMesh_{i}"
                };
                mesh.MarkDynamic();

                var trail = new WheelTrail
                {
                    host = host,
                    mesh = mesh,
                    vertices = new Vector3[MaxVertices],
                    colors = new Color32[MaxVertices],
                    uvs = new Vector2[MaxVertices],
                    indices = new int[MaxIndices],
                    alpha = new float[MaxSegments]
                };

                for (int s = 0; s < MaxSegments; s++)
                {
                    int v = s * 4;
                    int t = s * 6;
                    trail.uvs[v] = new Vector2(0f, 0f);
                    trail.uvs[v + 1] = new Vector2(1f, 0f);
                    trail.uvs[v + 2] = new Vector2(0f, 1f);
                    trail.uvs[v + 3] = new Vector2(1f, 1f);

                    trail.indices[t] = v;
                    trail.indices[t + 1] = v + 2;
                    trail.indices[t + 2] = v + 1;
                    trail.indices[t + 3] = v + 1;
                    trail.indices[t + 4] = v + 2;
                    trail.indices[t + 5] = v + 3;
                }

                mesh.vertices = trail.vertices;
                mesh.colors32 = trail.colors;
                mesh.uv = trail.uvs;
                mesh.triangles = trail.indices;
                mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 8000f);
                filter.sharedMesh = mesh;

                _trails[i] = trail;
            }
        }

        private bool EmitPoint(WheelTrail trail, Vector3 center, Vector3 halfRight, Color32 color)
        {
            Vector3 left = center - halfRight;
            Vector3 right = center + halfRight;

            if (!trail.hasLastPoint)
            {
                trail.hasLastPoint = true;
                trail.lastCenter = center;
                trail.lastLeft = left;
                trail.lastRight = right;
                trail.r = color.r;
                trail.g = color.g;
                trail.b = color.b;
                return false;
            }

            float distSq = (center - trail.lastCenter).sqrMagnitude;
            if (distSq > maxSegmentBreakDistance * maxSegmentBreakDistance)
            {
                trail.lastCenter = center;
                trail.lastLeft = left;
                trail.lastRight = right;
                return false;
            }

            if (distSq < minSegmentLength * minSegmentLength)
                return false;

            int seg = trail.head;
            int v = seg * 4;

            trail.vertices[v] = trail.lastLeft;
            trail.vertices[v + 1] = trail.lastRight;
            trail.vertices[v + 2] = left;
            trail.vertices[v + 3] = right;

            float normAlpha = color.a / 255f;
            Color32 cStart = new Color32(trail.r, trail.g, trail.b, color.a);
            Color32 cEnd = new Color32(color.r, color.g, color.b, color.a);
            trail.colors[v] = cStart;
            trail.colors[v + 1] = cStart;
            trail.colors[v + 2] = cEnd;
            trail.colors[v + 3] = cEnd;
            trail.alpha[seg] = normAlpha;

            trail.head = (trail.head + 1) % MaxSegments;
            if (trail.count < MaxSegments)
                trail.count++;

            trail.lastCenter = center;
            trail.lastLeft = left;
            trail.lastRight = right;
            trail.r = color.r;
            trail.g = color.g;
            trail.b = color.b;
            return true;
        }

        private bool FadeTrail(WheelTrail trail, float dt, out bool anyVisible)
        {
            anyVisible = false;
            if (trail.count == 0)
                return false;

            float deltaAlpha = fadeSpeed * dt;
            bool changed = false;
            for (int s = 0; s < MaxSegments; s++)
            {
                float a = trail.alpha[s];
                if (a <= 0f)
                    continue;

                a = Mathf.Max(0f, a - deltaAlpha);
                trail.alpha[s] = a;
                changed = true;
                if (a > 0f)
                    anyVisible = true;

                byte ab = (byte)(a * 255f);
                int v = s * 4;
                trail.colors[v].a = ab;
                trail.colors[v + 1].a = ab;
                trail.colors[v + 2].a = ab;
                trail.colors[v + 3].a = ab;
            }
            return changed;
        }

        private static void UploadMesh(WheelTrail trail)
        {
            // Keep preallocated arrays bound in-place so SetVertices/SetColors avoid per-frame allocations.
            trail.mesh.SetVertices(trail.vertices);
            trail.mesh.SetColors(trail.colors);
        }
    }
}
