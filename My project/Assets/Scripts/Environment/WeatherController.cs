using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using ZirveyeDogru.Core;
using ZirveyeDogru.Vehicle;

namespace ZirveyeDogru.Environment
{
    public enum WeatherState
    {
        Acik,
        Bulutlu,
        Kar
    }

    public class WeatherController : MonoBehaviour
    {
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int SmoothnessId = Shader.PropertyToID("_Smoothness");

        public GameStateManager gameState;
        public DayNightController dayNight;
        public ArcadeCarController car;
        public ParticleSystem snowParticles;
        public Material roadMaterial;
        public Volume postProcessVolume;

        private const float MinSnowEmissionRate = 110f;
        private const float MaxSnowEmissionRateCap = 180f;
        private const int MaxSnowParticles = 450;

        public float transitionSpeed = 1.6f;
        public float maxSnowEmissionRate = 165f;
        public float snowAheadOffset = 14f;
        public float snowHeightOffset = 10f;

        private static readonly Color ClearFogColor = new Color(0.68f, 0.84f, 0.98f);
        private static readonly Color CloudyFogColor = new Color(0.66f, 0.74f, 0.84f);
        private static readonly Color SnowFogColor = new Color(0.84f, 0.90f, 0.97f);
        private static readonly Color SummitFogColor = new Color(0.90f, 0.91f, 0.96f);

        private bool _overrideActive;
        private WeatherState _overrideWeather;

        private float _currentCloud = 0.14f;
        private float _currentFogDensity = 0.00062f;
        private Color _currentFogColor = ClearFogColor;
        private float _currentSnow;
        private float _currentGrip = 1f;
        private float _currentSaturation = 10f;

        private Color _originalRoadColor = Color.white;
        private float _originalRoadSmoothness = 0.3f;
        private bool _cachedRoadColor;
        private bool _cachedRoadSmoothness;
        private float _lastRoadSnowDust = -1f;
        private float _lastRoadSmoothness = -1f;
        private float _nextCarLookupTime;

        private VolumeProfile _cachedProfile;
        private bool _volumeOverridesCached;
        private ColorAdjustments _colorAdjustments;
        private MotionBlur _motionBlur;
        private Bloom _bloom;
        private Vignette _vignette;

        private ParticleSystem.EmissionModule _snowEmission;
        private ParticleSystem.VelocityOverLifetimeModule _snowVelocity;
        private bool _hasSnowSystem;

        public WeatherState CurrentWeather { get; private set; } = WeatherState.Acik;
        public float SnowIntensity => _currentSnow;
        public float GripMultiplier => _currentGrip;
        public bool IsRoadSlippery { get; private set; }

        private void Awake()
        {
            CacheRoadProperties();
            CacheVolumeOverrides();
            CacheSnowModules();
        }

        private void Start()
        {
            if (gameState == null)
                gameState = FindAnyObjectByType<GameStateManager>();
            if (dayNight == null)
                dayNight = FindAnyObjectByType<DayNightController>();
            if (car == null)
                car = FindAnyObjectByType<ArcadeCarController>();

            EvaluateTargets(out WeatherState state, out float cloud, out float fogDensity, out Color fogColor, out float snow, out float grip, out bool slippery, out float sat);
            CurrentWeather = state;
            _currentCloud = cloud;
            _currentFogDensity = fogDensity;
            _currentFogColor = fogColor;
            _currentSnow = snow;
            _currentGrip = grip;
            IsRoadSlippery = slippery;
            _currentSaturation = sat;

            ApplyOutputs(1f);
        }

        private void Update()
        {
            if (car == null && Time.time >= _nextCarLookupTime)
            {
                car = FindAnyObjectByType<ArcadeCarController>();
                _nextCarLookupTime = Time.time + 0.5f;
            }

            EvaluateTargets(out WeatherState state, out float cloud, out float fogDensity, out Color fogColor, out float snow, out float grip, out bool slippery, out float sat);
            CurrentWeather = state;
            IsRoadSlippery = slippery;

            float dt = Time.deltaTime;
            float blend = 1f - Mathf.Exp(-transitionSpeed * dt);

            _currentCloud = Mathf.Lerp(_currentCloud, cloud, blend);
            _currentFogDensity = Mathf.Lerp(_currentFogDensity, fogDensity, blend);
            _currentFogColor = Color.Lerp(_currentFogColor, fogColor, blend);
            _currentSnow = Mathf.Lerp(_currentSnow, snow, blend);
            _currentGrip = Mathf.Lerp(_currentGrip, grip, blend);
            _currentSaturation = Mathf.Lerp(_currentSaturation, sat, blend);

            ApplyOutputs(dt);
        }

        private void OnDestroy()
        {
            if (roadMaterial == null)
                return;

            if (_cachedRoadColor && roadMaterial.HasProperty(BaseColorId))
                roadMaterial.SetColor(BaseColorId, _originalRoadColor);
            if (_cachedRoadSmoothness && roadMaterial.HasProperty(SmoothnessId))
                roadMaterial.SetFloat(SmoothnessId, _originalRoadSmoothness);
        }

        public void SetWeather(WeatherState state, bool lockOverride = true)
        {
            _overrideActive = lockOverride;
            _overrideWeather = state;
            CurrentWeather = state;
        }

        public void ClearWeatherOverride()
        {
            _overrideActive = false;
        }

        private void EvaluateTargets(
            out WeatherState state,
            out float cloud,
            out float fogDensity,
            out Color fogColor,
            out float snow,
            out float grip,
            out bool slippery,
            out float saturation)
        {
            float snowGrip = (car != null && car.Config != null) ? car.Config.snowGripRetention : 0.42f;

            if (_overrideActive)
            {
                state = _overrideWeather;
                switch (state)
                {
                    case WeatherState.Bulutlu:
                        cloud = 0.68f;
                        fogDensity = 0.0012f;
                        fogColor = CloudyFogColor;
                        snow = 0f;
                        grip = 0.93f;
                        slippery = false;
                        saturation = -2f;
                        return;
                    case WeatherState.Kar:
                        cloud = 0.92f;
                        fogDensity = 0.0042f;
                        fogColor = SnowFogColor;
                        snow = 1f;
                        grip = snowGrip;
                        slippery = true;
                        saturation = -4f;
                        return;
                    default:
                        cloud = 0.14f;
                        fogDensity = 0.00062f;
                        fogColor = ClearFogColor;
                        snow = 0f;
                        grip = 1f;
                        slippery = false;
                        saturation = 10f;
                        return;
                }
            }

            float progress = gameState != null ? Mathf.Clamp01(gameState.RouteProgress01) : 0f;

            if (progress < 0.38f)
            {
                // Otoban / Sehir / Kopru: crisp sunny alpine daylight
                state = WeatherState.Acik;
                cloud = 0.14f;
                fogDensity = 0.00062f;
                fogColor = ClearFogColor;
                snow = 0f;
                grip = 1f;
                slippery = false;
                saturation = 10f;
            }
            else if (progress < 0.56f)
            {
                // Tunel / DagEtegi: dramatic gathering clouds and cool breeze
                float t = Mathf.InverseLerp(0.38f, 0.56f, progress);
                state = WeatherState.Bulutlu;
                cloud = Mathf.Lerp(0.28f, 0.68f, t);
                fogDensity = Mathf.Lerp(0.00080f, 0.0012f, t);
                fogColor = Color.Lerp(ClearFogColor, CloudyFogColor, t);
                snow = 0f;
                grip = Mathf.Lerp(0.99f, 0.93f, t);
                slippery = false;
                saturation = Mathf.Lerp(7f, -2f, t);
            }
            else if (progress < 0.90f)
            {
                // VirajliDag: wind-driven snowfall with crisp icy fog and reduced grip
                float rampIn = Mathf.InverseLerp(0.56f, 0.66f, progress);
                state = WeatherState.Kar;
                cloud = Mathf.Lerp(0.72f, 0.92f, rampIn);
                fogDensity = Mathf.Lerp(0.0018f, 0.0042f, rampIn);
                fogColor = Color.Lerp(CloudyFogColor, SnowFogColor, rampIn);
                snow = Mathf.Lerp(0.38f, 1.0f, rampIn);
                grip = Mathf.Lerp(0.84f, snowGrip, rampIn);
                slippery = true;
                saturation = Mathf.Lerp(-2f, -4f, rampIn);
            }
            else
            {
                // Zirve: sunny alpine summit clearing with sparkling drifting flakes
                float clearT = Mathf.InverseLerp(0.90f, 0.98f, progress);
                state = WeatherState.Acik;
                cloud = Mathf.Lerp(0.58f, 0.18f, clearT);
                fogDensity = Mathf.Lerp(0.0028f, 0.0013f, clearT);
                fogColor = Color.Lerp(SnowFogColor, SummitFogColor, clearT);
                snow = Mathf.Lerp(0.42f, 0.12f, clearT);
                grip = Mathf.Lerp(snowGrip, 0.66f, clearT);
                slippery = true;
                saturation = Mathf.Lerp(-1f, 12f, clearT);
            }
        }

        private void ApplyOutputs(float dt)
        {
            if (dayNight != null)
            {
                dayNight.SetCloudCoverage(_currentCloud);
                dayNight.SetWeatherFog(_currentFogColor, _currentFogDensity);
            }

            if (car != null)
            {
                car.SetSurfaceGripMultiplier(_currentGrip, IsRoadSlippery);
            }

            UpdateSnowParticles(dt);
            UpdateRoadMaterial();
            UpdatePostProcessing();
        }

        private void UpdateSnowParticles(float dt)
        {
            if (!_hasSnowSystem || snowParticles == null)
                return;

            float effectiveMaxRate = Mathf.Clamp(maxSnowEmissionRate, MinSnowEmissionRate, MaxSnowEmissionRateCap);
            float rate = effectiveMaxRate * _currentSnow;
            bool emitting = rate > 1f;

            if (car != null && (emitting || snowParticles.isPlaying))
            {
                float speedAhead = Mathf.Clamp(car.SpeedKmh * 0.09f, 0f, 12f);
                Transform carTf = car.transform;
                snowParticles.transform.position = carTf.position + carTf.forward * (snowAheadOffset + speedAhead) + Vector3.up * snowHeightOffset;
            }

            _snowEmission.enabled = emitting;
            _snowEmission.rateOverTime = rate;

            if (emitting)
            {
                float gust = Mathf.Sin(Time.time * 0.9f) * 3.5f + Mathf.Sin(Time.time * 2.1f) * 1.4f;
                float windStrength = Mathf.Lerp(1.8f, 8.8f, _currentSnow);
                _snowVelocity.enabled = true;
                _snowVelocity.space = ParticleSystemSimulationSpace.World;
                _snowVelocity.x = windStrength + gust;
                _snowVelocity.y = Mathf.Lerp(-4.2f, -6.8f, _currentSnow);
                _snowVelocity.z = Mathf.Cos(Time.time * 0.65f) * (windStrength * 0.45f);

                if (!snowParticles.isPlaying)
                    snowParticles.Play();
            }
            else if (snowParticles.isPlaying && snowParticles.particleCount == 0 && dt > 0f)
            {
                snowParticles.Stop(false, ParticleSystemStopBehavior.StopEmitting);
            }
        }

        private void UpdateRoadMaterial()
        {
            if (roadMaterial == null)
                return;

            float snowDust = IsRoadSlippery ? Mathf.Clamp01(0.28f + _currentSnow * 0.42f) : Mathf.Clamp01(_currentCloud * 0.10f);
            float wetBoost = (CurrentWeather == WeatherState.Bulutlu ? 0.14f : 0f) + (IsRoadSlippery ? 0.18f : 0f);
            float targetSmoothness = Mathf.Clamp01(_originalRoadSmoothness + wetBoost);

            if (_cachedRoadColor && roadMaterial.HasProperty(BaseColorId) && Mathf.Abs(snowDust - _lastRoadSnowDust) > 0.002f)
            {
                Color dusted = Color.Lerp(_originalRoadColor, new Color(0.84f, 0.89f, 0.95f, _originalRoadColor.a), snowDust);
                roadMaterial.SetColor(BaseColorId, dusted);
                _lastRoadSnowDust = snowDust;
            }

            if (_cachedRoadSmoothness && roadMaterial.HasProperty(SmoothnessId) && Mathf.Abs(targetSmoothness - _lastRoadSmoothness) > 0.002f)
            {
                roadMaterial.SetFloat(SmoothnessId, targetSmoothness);
                _lastRoadSmoothness = targetSmoothness;
            }
        }

        private void UpdatePostProcessing()
        {
            if (postProcessVolume == null || postProcessVolume.sharedProfile == null)
                return;

            if (!_volumeOverridesCached || _cachedProfile != postProcessVolume.sharedProfile)
                CacheVolumeOverrides();

            if (_colorAdjustments != null)
            {
                if (!_colorAdjustments.saturation.overrideState)
                    _colorAdjustments.saturation.overrideState = true;
                if (Mathf.Abs(_colorAdjustments.saturation.value - _currentSaturation) > 0.05f)
                    _colorAdjustments.saturation.value = _currentSaturation;
            }

            if (_bloom != null)
            {
                float targetThreshold = Mathf.Max(1.1f, _bloom.threshold.value);
                if (!_bloom.threshold.overrideState)
                    _bloom.threshold.overrideState = true;
                if (Mathf.Abs(_bloom.threshold.value - targetThreshold) > 0.001f)
                    _bloom.threshold.value = targetThreshold;

                float targetIntensity = Mathf.Min(0.25f, _bloom.intensity.value);
                if (!_bloom.intensity.overrideState)
                    _bloom.intensity.overrideState = true;
                if (Mathf.Abs(_bloom.intensity.value - targetIntensity) > 0.001f)
                    _bloom.intensity.value = targetIntensity;
            }

            if (_vignette != null)
            {
                float targetVignette = Mathf.Min(0.26f, Mathf.Lerp(0.16f, 0.24f, _currentSnow));
                if (!_vignette.intensity.overrideState)
                    _vignette.intensity.overrideState = true;
                if (Mathf.Abs(_vignette.intensity.value - targetVignette) > 0.001f)
                    _vignette.intensity.value = targetVignette;
            }

            if (_motionBlur != null)
            {
                bool blurAllowed = gameState != null && gameState.Settings != null && gameState.Settings.motionBlurEnabled;
                float speedKmh = car != null ? car.SpeedKmh : 0f;
                float targetBlur = blurAllowed ? Mathf.InverseLerp(55f, 250f, speedKmh) * 0.22f : 0f;
                bool shouldActivate = blurAllowed && targetBlur > 0.005f;
                if (_motionBlur.active != shouldActivate)
                    _motionBlur.active = shouldActivate;
                if (!_motionBlur.intensity.overrideState)
                    _motionBlur.intensity.overrideState = true;
                if (Mathf.Abs(_motionBlur.intensity.value - targetBlur) > 0.001f)
                    _motionBlur.intensity.value = targetBlur;
            }
        }

        private void CacheRoadProperties()
        {
            if (roadMaterial == null)
                return;

            if (roadMaterial.HasProperty(BaseColorId))
            {
                _originalRoadColor = roadMaterial.GetColor(BaseColorId);
                _cachedRoadColor = true;
            }
            if (roadMaterial.HasProperty(SmoothnessId))
            {
                _originalRoadSmoothness = roadMaterial.GetFloat(SmoothnessId);
                _cachedRoadSmoothness = true;
            }
        }

        private void CacheVolumeOverrides()
        {
            _colorAdjustments = null;
            _motionBlur = null;
            _bloom = null;
            _vignette = null;
            _cachedProfile = null;
            _volumeOverridesCached = false;

            if (postProcessVolume == null || postProcessVolume.sharedProfile == null)
                return;

            VolumeProfile prof = postProcessVolume.sharedProfile;
            prof.TryGet(out _colorAdjustments);
            prof.TryGet(out _motionBlur);
            prof.TryGet(out _bloom);
            prof.TryGet(out _vignette);
            _cachedProfile = prof;
            _volumeOverridesCached = true;
        }

        private void CacheSnowModules()
        {
            if (snowParticles == null)
            {
                _hasSnowSystem = false;
                return;
            }

            maxSnowEmissionRate = Mathf.Clamp(maxSnowEmissionRate, MinSnowEmissionRate, MaxSnowEmissionRateCap);

            // Larger soft flakes at 110-180/sec with maxParticles=450 look full and wind-driven at lower GPU cost.
            ParticleSystem.MainModule main = snowParticles.main;
            main.maxParticles = MaxSnowParticles;
            main.startSize = new ParticleSystem.MinMaxCurve(0.11f, 0.28f);
            main.startLifetime = new ParticleSystem.MinMaxCurve(2.0f, 2.7f);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(0.94f, 0.97f, 1.0f, 0.60f),
                new Color(1.0f, 1.0f, 1.0f, 0.90f));

            _snowEmission = snowParticles.emission;
            _snowVelocity = snowParticles.velocityOverLifetime;
            _hasSnowSystem = true;
        }
    }
}
