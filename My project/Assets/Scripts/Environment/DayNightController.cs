using UnityEngine;
using UnityEngine.Rendering;
using ZirveyeDogru.Vehicle;

namespace ZirveyeDogru.Environment
{
    public class DayNightController : MonoBehaviour
    {
        private static readonly int SunDirId = Shader.PropertyToID("_SunDir");
        private static readonly int ZenithColorId = Shader.PropertyToID("_ZenithColor");
        private static readonly int HorizonColorId = Shader.PropertyToID("_HorizonColor");
        private static readonly int GroundColorId = Shader.PropertyToID("_GroundColor");
        private static readonly int SunColorId = Shader.PropertyToID("_SunColor");
        private static readonly int CloudCoverageId = Shader.PropertyToID("_CloudCoverage");
        private static readonly int CloudColorId = Shader.PropertyToID("_CloudColor");
        private static readonly int StarVisibilityId = Shader.PropertyToID("_StarVisibility");
        private static readonly int TimeOffsetId = Shader.PropertyToID("_TimeOffset");
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        [Range(0f, 1f)] public float timeOfDay = 0.38f;
        public float cycleDurationSeconds = 180f;
        public bool autoAdvance = true;

        public Light sunLight;
        public Light moonLight;
        public Material skyMaterial;
        public Material[] cityWindowMaterials;
        public Light[] streetLampLights;
        public Renderer[] streetLampEmissives;
        public Light[] tunnelLights;
        public RoadsideLampController[] roadsideLamps;
        public ArcadeCarController car;

        public float lampMaxIntensity = 3.2f;
        public float lampEmissionIntensity = 1.95f;
        public Color lampColor = new Color(1.0f, 0.78f, 0.46f, 1.0f);
        public Color cityWindowEmissionColor = new Color(1.0f, 0.83f, 0.54f, 1.0f);
        public float cityWindowMaxEmission = 1.65f;
        public float tunnelLightIntensity = 1.55f;

        private const int MaxActiveStreetLamps = 6;
        private const float MaxLampEmissionCap = 2.0f;

        private static readonly Color DayZenith = new Color(0.10f, 0.36f, 0.80f);
        private static readonly Color DayHorizon = new Color(0.64f, 0.84f, 0.99f);
        private static readonly Color DayGround = new Color(0.32f, 0.38f, 0.46f);
        private static readonly Color DaySun = new Color(1.00f, 0.96f, 0.87f);
        private static readonly Color DayCloud = new Color(0.98f, 0.99f, 1.00f);

        private static readonly Color DuskZenith = new Color(0.16f, 0.28f, 0.50f);
        private static readonly Color DuskHorizon = new Color(0.92f, 0.61f, 0.36f);
        private static readonly Color DuskGround = new Color(0.18f, 0.21f, 0.26f);
        private static readonly Color DuskSun = new Color(1.00f, 0.72f, 0.42f);
        private static readonly Color DuskCloud = new Color(0.94f, 0.76f, 0.59f);

        private static readonly Color NightZenith = new Color(0.03f, 0.07f, 0.17f);
        private static readonly Color NightHorizon = new Color(0.08f, 0.14f, 0.26f);
        private static readonly Color NightGround = new Color(0.03f, 0.05f, 0.08f);
        private static readonly Color MoonColor = new Color(0.56f, 0.68f, 0.88f);
        private static readonly Color NightCloud = new Color(0.14f, 0.20f, 0.32f);

        private MaterialPropertyBlock _lampBlock;
        private Color[] _originalWindowEmissions;
        private readonly int[] _nearestLampIndices = new int[MaxActiveStreetLamps];
        private readonly float[] _nearestLampDistSq = new float[MaxActiveStreetLamps];

        private float _cloudCoverage = 0.14f;
        private Color _weatherFogColor = new Color(0.68f, 0.84f, 0.98f);
        private float _weatherFogDensity = 0.00062f;
        private bool _hasWeatherFog;
        private bool _atmosphereInitialized;
        private bool _atmosphereDirty = true;
        private float _lastAppliedTime = -1f;
        private float _lastAppliedCloud = -1f;
        private Color _lastAppliedFogColor;
        private float _lastAppliedFogDensity = -1f;
        private bool _lastAppliedHasWeatherFog;
        private float _lastLampFactor = -1f;
        private float _lastLampLightFactor = -1f;
        private bool _lastLampActive;
        private bool _lampsInitialized;
        private Vector3 _lastLampFocusPos;
        private float _nextCarLookupTime;
        private bool _lastNotifiedNight;
        private bool _hasNotifiedCar;
        private float _cloudTimeOffset;
        private float _lastEnvGiUpdateTime = -1f;

        public bool IsNight { get; private set; }
        public float NightFactor { get; private set; }
        public float CloudCoverage => _cloudCoverage;

        private void Awake()
        {
            _lampBlock = new MaterialPropertyBlock();

            if (cityWindowMaterials != null && cityWindowMaterials.Length > 0)
            {
                _originalWindowEmissions = new Color[cityWindowMaterials.Length];
                for (int i = 0; i < cityWindowMaterials.Length; i++)
                {
                    Material mat = cityWindowMaterials[i];
                    if (mat == null)
                        continue;

                    if (mat.HasProperty(EmissionColorId))
                        _originalWindowEmissions[i] = mat.GetColor(EmissionColorId);
                    mat.EnableKeyword("_EMISSION");
                }
            }

            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;

            if (skyMaterial != null)
                RenderSettings.skybox = skyMaterial;

            ApplyTunnelLights();
        }

        private void Start()
        {
            if (car == null)
                car = FindAnyObjectByType<ArcadeCarController>();

            ApplyAtmosphere(true);
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            if (autoAdvance && cycleDurationSeconds > 1f)
            {
                timeOfDay = Mathf.Repeat(timeOfDay + dt / cycleDurationSeconds, 1f);
            }

            _cloudTimeOffset += dt;
            if (skyMaterial != null)
                skyMaterial.SetFloat(TimeOffsetId, _cloudTimeOffset);

            if (car == null && Time.time >= _nextCarLookupTime)
            {
                car = FindAnyObjectByType<ArcadeCarController>();
                _nextCarLookupTime = Time.time + 0.5f;
            }

            if (NeedsAtmosphereUpdate())
            {
                ApplyAtmosphere(false);
            }
            else if (_lastLampFactor > 0.01f && car != null)
            {
                if ((car.transform.position - _lastLampFocusPos).sqrMagnitude > 4f)
                    UpdateStreetLampLights(_lastLampFactor);
            }
        }

        private void OnDestroy()
        {
            if (cityWindowMaterials == null || _originalWindowEmissions == null)
                return;

            for (int i = 0; i < cityWindowMaterials.Length; i++)
            {
                Material mat = cityWindowMaterials[i];
                if (mat != null && mat.HasProperty(EmissionColorId))
                    mat.SetColor(EmissionColorId, _originalWindowEmissions[i]);
            }
        }

        public void SetTimeOfDay(float normalizedTime)
        {
            timeOfDay = Mathf.Repeat(normalizedTime, 1f);
            _atmosphereDirty = true;
            ApplyAtmosphere(true);
        }

        public void SetCloudCoverage(float coverage01)
        {
            float clamped = Mathf.Clamp01(coverage01);
            if (Mathf.Abs(clamped - _cloudCoverage) > 0.001f)
            {
                _cloudCoverage = clamped;
                _atmosphereDirty = true;
            }
        }

        public void SetWeatherFog(Color fogColor, float fogDensity)
        {
            float clampedDensity = Mathf.Max(0.0001f, fogDensity);
            if (!_hasWeatherFog ||
                Mathf.Abs(clampedDensity - _weatherFogDensity) > 0.00001f ||
                ColorDiffExceeds(fogColor, _weatherFogColor, 0.002f))
            {
                _weatherFogColor = fogColor;
                _weatherFogDensity = clampedDensity;
                _hasWeatherFog = true;
                _atmosphereDirty = true;
            }
        }

        private bool NeedsAtmosphereUpdate()
        {
            if (!_atmosphereInitialized || _atmosphereDirty)
                return true;

            if (Mathf.Abs(timeOfDay - _lastAppliedTime) > 0.0002f)
                return true;

            if (Mathf.Abs(_cloudCoverage - _lastAppliedCloud) > 0.001f)
                return true;

            if (_hasWeatherFog != _lastAppliedHasWeatherFog)
                return true;

            if (_hasWeatherFog &&
                (Mathf.Abs(_weatherFogDensity - _lastAppliedFogDensity) > 0.00001f ||
                 ColorDiffExceeds(_weatherFogColor, _lastAppliedFogColor, 0.002f)))
            {
                return true;
            }

            return false;
        }

        private static bool ColorDiffExceeds(Color a, Color b, float epsilon)
        {
            return Mathf.Abs(a.r - b.r) > epsilon ||
                   Mathf.Abs(a.g - b.g) > epsilon ||
                   Mathf.Abs(a.b - b.b) > epsilon;
        }

        private void ApplyAtmosphere(bool force)
        {
            _atmosphereInitialized = true;
            _atmosphereDirty = false;
            _lastAppliedTime = timeOfDay;
            _lastAppliedCloud = _cloudCoverage;
            _lastAppliedFogColor = _weatherFogColor;
            _lastAppliedFogDensity = _weatherFogDensity;
            _lastAppliedHasWeatherFog = _hasWeatherFog;

            float sunElev = -Mathf.Cos(timeOfDay * Mathf.PI * 2f);
            // Map solar elevation to a 68.4 degree summer noon apex matching alpine daylight direction.
            float pitchDeg = Mathf.Asin(Mathf.Clamp(sunElev, -1f, 1f)) * Mathf.Rad2Deg * 0.76f;
            float yawDeg = timeOfDay * 360f - 115f;

            Quaternion sunRot = Quaternion.Euler(pitchDeg, yawDeg, 0f);
            Vector3 sunDirToSky = -(sunRot * Vector3.forward);

            float dayFactor = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-0.08f, 0.36f, sunElev));
            float duskPeak = Mathf.Clamp01(1f - Mathf.Abs(sunElev - 0.08f) / 0.30f);
            NightFactor = Mathf.Clamp01(Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.16f, -0.18f, sunElev)));
            IsNight = NightFactor > 0.48f;

            Color zenith = Color.Lerp(NightZenith, DayZenith, dayFactor);
            zenith = Color.Lerp(zenith, DuskZenith, duskPeak * 0.65f);
            Color horizon = Color.Lerp(NightHorizon, DayHorizon, dayFactor);
            horizon = Color.Lerp(horizon, DuskHorizon, duskPeak * 0.78f);
            Color ground = Color.Lerp(NightGround, DayGround, dayFactor);
            ground = Color.Lerp(ground, DuskGround, duskPeak * 0.45f);
            Color sunCol = Color.Lerp(DuskSun, DaySun, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.0f, 0.44f, sunElev)));
            Color cloudCol = Color.Lerp(NightCloud, DayCloud, dayFactor);
            cloudCol = Color.Lerp(cloudCol, DuskCloud, duskPeak * 0.62f);

            // Preserve vivid clear-sky azure when cloud coverage is low; desaturate only into overcast/snow.
            float overcastDesat = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.16f, 0.94f, _cloudCoverage)) * 0.48f;
            Color overcastZenith = Color.Lerp(NightHorizon, new Color(0.56f, 0.64f, 0.74f), dayFactor);
            Color overcastHorizon = Color.Lerp(NightHorizon * 1.15f, new Color(0.75f, 0.81f, 0.88f), dayFactor);
            zenith = Color.Lerp(zenith, overcastZenith, overcastDesat);
            horizon = Color.Lerp(horizon, overcastHorizon, overcastDesat);
            cloudCol = Color.Lerp(cloudCol, overcastHorizon * 0.98f, _cloudCoverage * 0.30f);

            float cloudSunAtten = Mathf.Lerp(1.0f, 0.62f, _cloudCoverage);

            if (sunLight != null)
            {
                sunLight.transform.rotation = sunRot;
                sunLight.color = sunCol;
                float rawSunIntensity = Mathf.Lerp(0f, 1.65f, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-0.04f, 0.36f, sunElev)));
                sunLight.intensity = rawSunIntensity * cloudSunAtten;
                sunLight.shadowStrength = Mathf.Lerp(0.58f, 0.86f, dayFactor) * Mathf.Lerp(1f, 0.78f, _cloudCoverage);
                sunLight.enabled = sunLight.intensity > 0.02f;
            }

            if (moonLight != null)
            {
                Quaternion moonRot = Quaternion.Euler(-pitchDeg, yawDeg + 180f, 0f);
                moonLight.transform.rotation = moonRot;
                moonLight.color = MoonColor;
                moonLight.intensity = NightFactor * 0.58f * Mathf.Lerp(1f, 0.72f, _cloudCoverage);
                moonLight.shadowStrength = 0.38f;
                moonLight.enabled = moonLight.intensity > 0.02f;
            }

            RenderSettings.ambientSkyColor = Color.Lerp(zenith, horizon, 0.32f) * Mathf.Lerp(0.84f, 0.96f, dayFactor);
            RenderSettings.ambientEquatorColor = horizon * Mathf.Lerp(0.56f, 0.80f, dayFactor);
            RenderSettings.ambientGroundColor = ground * Mathf.Lerp(0.52f, 0.70f, dayFactor);

            float fogLuminance = Mathf.Lerp(0.20f, 1.0f, dayFactor);
            Color targetFogColor = _hasWeatherFog
                ? Color.Lerp(horizon, _weatherFogColor * fogLuminance, 0.72f)
                : horizon;
            RenderSettings.fogColor = targetFogColor;
            RenderSettings.fogDensity = _hasWeatherFog ? _weatherFogDensity : 0.00062f;

            if (skyMaterial != null)
            {
                skyMaterial.SetVector(SunDirId, sunDirToSky);
                skyMaterial.SetColor(ZenithColorId, zenith);
                skyMaterial.SetColor(HorizonColorId, horizon);
                skyMaterial.SetColor(GroundColorId, ground);
                skyMaterial.SetColor(SunColorId, sunCol);
                skyMaterial.SetFloat(CloudCoverageId, _cloudCoverage);
                skyMaterial.SetColor(CloudColorId, cloudCol);
                skyMaterial.SetFloat(StarVisibilityId, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.28f, 0.92f, NightFactor)));
                skyMaterial.SetFloat(TimeOffsetId, _cloudTimeOffset);
            }

            float lampFactor = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.22f, 0.68f, NightFactor));
            if (force || !_lampsInitialized || Mathf.Abs(lampFactor - _lastLampFactor) > 0.002f)
            {
                ApplyLampVisuals(lampFactor);
                UpdateStreetLampLights(lampFactor);
                _lastLampFactor = lampFactor;
            }
            else if (lampFactor > 0.01f && car != null && (car.transform.position - _lastLampFocusPos).sqrMagnitude > 4f)
            {
                UpdateStreetLampLights(lampFactor);
            }

            if (car != null && (!_hasNotifiedCar || _lastNotifiedNight != IsNight))
            {
                car.SetAutoNightHeadlights(IsNight);
                _lastNotifiedNight = IsNight;
                _hasNotifiedCar = true;
            }

            // Refresh real-time environment GI when sun moves roughly 16 degrees or when forced.
            if (force || _lastEnvGiUpdateTime < 0f || Mathf.Abs(Mathf.DeltaAngle(timeOfDay * 360f, _lastEnvGiUpdateTime * 360f)) >= 16f)
            {
                _lastEnvGiUpdateTime = timeOfDay;
                DynamicGI.UpdateEnvironment();
            }
        }

        private void UpdateStreetLampLights(float factor)
        {
            bool active = factor > 0.01f;
            Vector3 focusPos = car != null ? car.transform.position : Vector3.zero;
            bool forceRefresh = !_lampsInitialized || active != _lastLampActive || Mathf.Abs(factor - _lastLampLightFactor) > 0.004f;

            _lampsInitialized = true;
            _lastLampActive = active;
            _lastLampLightFactor = factor;
            _lastLampFocusPos = focusPos;

            if (streetLampLights == null)
                return;

            int count = streetLampLights.Length;
            if (!active)
            {
                if (!forceRefresh)
                    return;

                for (int i = 0; i < count; i++)
                {
                    Light lamp = streetLampLights[i];
                    if (lamp != null && lamp.enabled)
                        lamp.enabled = false;
                }
                return;
            }

            // Cap active dynamic point lights to the 6 nearest lamps using preallocated arrays (zero GC).
            for (int k = 0; k < MaxActiveStreetLamps; k++)
            {
                _nearestLampIndices[k] = -1;
                _nearestLampDistSq[k] = float.MaxValue;
            }

            int chosenCount = 0;
            for (int i = 0; i < count; i++)
            {
                Light lamp = streetLampLights[i];
                if (lamp == null)
                    continue;

                float d2 = (lamp.transform.position - focusPos).sqrMagnitude;
                if (chosenCount < MaxActiveStreetLamps || d2 < _nearestLampDistSq[MaxActiveStreetLamps - 1])
                {
                    int insertPos = chosenCount < MaxActiveStreetLamps ? chosenCount : MaxActiveStreetLamps - 1;
                    while (insertPos > 0 && d2 < _nearestLampDistSq[insertPos - 1])
                    {
                        if (insertPos < MaxActiveStreetLamps)
                        {
                            _nearestLampIndices[insertPos] = _nearestLampIndices[insertPos - 1];
                            _nearestLampDistSq[insertPos] = _nearestLampDistSq[insertPos - 1];
                        }
                        insertPos--;
                    }
                    _nearestLampIndices[insertPos] = i;
                    _nearestLampDistSq[insertPos] = d2;
                    if (chosenCount < MaxActiveStreetLamps)
                        chosenCount++;
                }
            }

            float intensity = lampMaxIntensity * factor;
            for (int i = 0; i < count; i++)
            {
                Light lamp = streetLampLights[i];
                if (lamp == null)
                    continue;

                bool shouldEnable = IsIndexInTop(i, chosenCount);
                if (lamp.enabled != shouldEnable)
                    lamp.enabled = shouldEnable;

                if (shouldEnable)
                {
                    if (forceRefresh || lamp.color != lampColor)
                        lamp.color = lampColor;
                    if (forceRefresh || Mathf.Abs(lamp.intensity - intensity) > 0.005f)
                        lamp.intensity = intensity;
                }
            }
        }

        private bool IsIndexInTop(int index, int chosenCount)
        {
            for (int k = 0; k < chosenCount; k++)
            {
                if (_nearestLampIndices[k] == index)
                    return true;
            }
            return false;
        }

        private void ApplyLampVisuals(float factor)
        {
            if (streetLampEmissives != null)
            {
                if (_lampBlock == null)
                    _lampBlock = new MaterialPropertyBlock();

                float cappedEmission = Mathf.Min(lampEmissionIntensity, MaxLampEmissionCap);
                Color emissive = lampColor * (cappedEmission * factor);
                for (int i = 0; i < streetLampEmissives.Length; i++)
                {
                    Renderer rend = streetLampEmissives[i];
                    if (rend == null)
                        continue;

                    rend.GetPropertyBlock(_lampBlock);
                    _lampBlock.SetColor(EmissionColorId, emissive);
                    rend.SetPropertyBlock(_lampBlock);
                }
            }

            if (roadsideLamps != null)
            {
                for (int i = 0; i < roadsideLamps.Length; i++)
                {
                    if (roadsideLamps[i] != null)
                        roadsideLamps[i].SetLit(factor);
                }
            }

            ApplyCityWindows(factor);
        }

        private void ApplyCityWindows(float factor)
        {
            if (cityWindowMaterials == null)
                return;

            Color emissive = cityWindowEmissionColor * (cityWindowMaxEmission * factor);
            for (int i = 0; i < cityWindowMaterials.Length; i++)
            {
                Material mat = cityWindowMaterials[i];
                if (mat != null && mat.HasProperty(EmissionColorId))
                    mat.SetColor(EmissionColorId, emissive);
            }
        }

        private void ApplyTunnelLights()
        {
            if (tunnelLights == null)
                return;

            for (int i = 0; i < tunnelLights.Length; i++)
            {
                Light lamp = tunnelLights[i];
                if (lamp == null)
                    continue;

                lamp.enabled = true;
                lamp.color = new Color(1.0f, 0.81f, 0.54f, 1.0f);
                lamp.intensity = tunnelLightIntensity;
            }
        }
    }
}
