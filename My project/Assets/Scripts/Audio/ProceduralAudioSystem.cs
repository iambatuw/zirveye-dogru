using System;
using UnityEngine;
using UnityEngine.Audio;
using ZirveyeDogru.Core;
using ZirveyeDogru.Vehicle;

namespace ZirveyeDogru.Audio
{
    public class ProceduralAudioSystem : MonoBehaviour
    {
        private const int LoopSampleRate = 22050;
        private const int CrispSfxSampleRate = 32000;
        private const float Bpm = 118f;
        private const float TwoPi = Mathf.PI * 2f;
        private const int SinLutSize = 2048;
        private const int SinLutMask = SinLutSize - 1;
        private const float LookupRetryInterval = 0.5f;

        private static readonly float[] SinLut = BuildSinLut();

        public GameStateManager gameState;
        public ArcadeCarController car;
        public AudioMixerGroup musicGroup;
        public AudioMixerGroup sfxGroup;

        public float masterVolume = 0.85f;
        public float musicVolume = 0.65f;
        public float sfxVolume = 0.85f;

        private AudioSource _engineSource;
        private AudioLowPassFilter _engineFilter;
        private AudioSource _skidAsphaltSource;
        private AudioSource _skidSnowSource;
        private AudioSource _windSource;
        private AudioSource _ambientUrbanSource;
        private AudioSource _ambientMountainSource;
        private AudioSource _musicHighwaySource;
        private AudioSource _musicAlpineSource;
        private AudioSource _sfxOneShotSource;
        private AudioSource _impactOneShotSource;
        private AudioSource _exhaustPopSource;

        private AudioClip _engineClip;
        private AudioClip _exhaustPopClip;
        private AudioClip _skidAsphaltClip;
        private AudioClip _skidSnowClip;
        private AudioClip _windClip;
        private AudioClip _ambientUrbanClip;
        private AudioClip _ambientMountainClip;
        private AudioClip _musicHighwayClip;
        private AudioClip _musicAlpineClip;
        private AudioClip _checkpointClip;
        private AudioClip _collisionClip;
        private AudioClip _summitClip;
        private AudioClip _uiClickClip;
        private AudioClip _uiSelectClip;

        private float _lastSettingsMaster = -1f;
        private float _lastSettingsMusic = -1f;
        private float _lastSettingsSfx = -1f;
        private float _nextLookupTime;
        private float _lastCollisionTime = -10f;
        private float _lastPopTime = -10f;
        private int _lastGear = 1;
        private int _popSeed = 1337;

        private GameStateManager _boundGameState;
        private ArcadeCarController _boundCar;
        private float _shiftDuckTimer;
        private float _smoothRpmNorm;
        private float _smoothWindVol;
        private float _smoothMusicBlend;
        private float _smoothZoneBlend;
        private string _lastModeName = string.Empty;

        private void Awake()
        {
            BuildSources();
            SynthesizeClips();
            AssignAndStartLoops();
            ApplyVolumes(masterVolume, musicVolume, sfxVolume);
        }

        private void Start()
        {
            if (gameState == null)
                gameState = FindAnyObjectByType<GameStateManager>();
            if (car == null)
                car = FindAnyObjectByType<ArcadeCarController>();

            if (car != null)
                _lastGear = car.CurrentGear;

            RebindCarEvents();
            RebindGameStateEvents();
        }

        private void OnEnable()
        {
            RebindCarEvents();
            RebindGameStateEvents();
        }

        private void OnDisable()
        {
            UnbindCarEvents();
            UnbindGameStateEvents();
        }

        private void Update()
        {
            if ((gameState == null || car == null) && Time.unscaledTime >= _nextLookupTime)
            {
                _nextLookupTime = Time.unscaledTime + LookupRetryInterval;

                if (gameState == null)
                {
                    gameState = FindAnyObjectByType<GameStateManager>();
                    if (gameState != null)
                        RebindGameStateEvents();
                }

                if (car == null)
                {
                    car = FindAnyObjectByType<ArcadeCarController>();
                    if (car != null)
                    {
                        _lastGear = car.CurrentGear;
                        RebindCarEvents();
                    }
                }
            }

            if (gameState != null && gameState.Settings != null)
            {
                GameSettings s = gameState.Settings;
                if (!Mathf.Approximately(s.masterVolume, _lastSettingsMaster) ||
                    !Mathf.Approximately(s.musicVolume, _lastSettingsMusic) ||
                    !Mathf.Approximately(s.sfxVolume, _lastSettingsSfx))
                {
                    _lastSettingsMaster = s.masterVolume;
                    _lastSettingsMusic = s.musicVolume;
                    _lastSettingsSfx = s.sfxVolume;
                    ApplyVolumes(s.masterVolume, s.musicVolume, s.sfxVolume);
                }
            }

            // Use unscaled delta so pause/menu volume fades remain responsive even when timeScale is 0.
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
            string modeName = gameState != null ? gameState.CurrentMode.ToString() : "Playing";
            bool isPlaying = modeName == "Playing";
            bool isPaused = modeName == "Paused";
            bool isFinished = modeName == "Finished";

            if (isFinished && _lastModeName != "Finished")
                PlaySummitFanfare();
            _lastModeName = modeName;

            UpdateVehicleLoops(dt, isPlaying, isPaused);
            UpdateAmbientAndMusic(dt, isPlaying, isPaused, isFinished);
        }

        private void OnDestroy()
        {
            UnbindCarEvents();
            UnbindGameStateEvents();

            StopAndClearSource(_engineSource);
            StopAndClearSource(_skidAsphaltSource);
            StopAndClearSource(_skidSnowSource);
            StopAndClearSource(_windSource);
            StopAndClearSource(_ambientUrbanSource);
            StopAndClearSource(_ambientMountainSource);
            StopAndClearSource(_musicHighwaySource);
            StopAndClearSource(_musicAlpineSource);
            StopAndClearSource(_sfxOneShotSource);
            StopAndClearSource(_impactOneShotSource);
            StopAndClearSource(_exhaustPopSource);

            DestroyClip(ref _engineClip);
            DestroyClip(ref _exhaustPopClip);
            DestroyClip(ref _skidAsphaltClip);
            DestroyClip(ref _skidSnowClip);
            DestroyClip(ref _windClip);
            DestroyClip(ref _ambientUrbanClip);
            DestroyClip(ref _ambientMountainClip);
            DestroyClip(ref _musicHighwayClip);
            DestroyClip(ref _musicAlpineClip);
            DestroyClip(ref _checkpointClip);
            DestroyClip(ref _collisionClip);
            DestroyClip(ref _summitClip);
            DestroyClip(ref _uiClickClip);
            DestroyClip(ref _uiSelectClip);
        }

        public void ApplyVolumes(float master, float music, float sfx)
        {
            masterVolume = SanitizeVolume(master);
            musicVolume = SanitizeVolume(music);
            sfxVolume = SanitizeVolume(sfx);
            // GameSettings.Apply also scales AudioListener.volume by masterVolume; do not multiply sources by master again.
            AudioListener.volume = masterVolume;
        }

        public void PlayCheckpointChime()
        {
            if (_sfxOneShotSource != null && _checkpointClip != null)
                _sfxOneShotSource.PlayOneShot(_checkpointClip, 0.58f * sfxVolume);
        }

        public void PlayCollisionThud(float impactSpeed)
        {
            if (_impactOneShotSource == null || _collisionClip == null)
                return;

            float now = Time.unscaledTime;
            if (now - _lastCollisionTime < 0.065f)
                return;
            _lastCollisionTime = now;

            float safeSpeed = (float.IsNaN(impactSpeed) || float.IsInfinity(impactSpeed)) ? 0f : impactSpeed;
            float strength = Mathf.Clamp01(Mathf.InverseLerp(2f, 38f, safeSpeed));
            float vol = Mathf.Lerp(0.18f, 0.64f, strength) * sfxVolume;
            // Dedicated source preserves dynamic impact pitch without shifting chimes or UI cues.
            _impactOneShotSource.pitch = Mathf.Lerp(1.16f, 0.78f, strength);
            _impactOneShotSource.PlayOneShot(_collisionClip, vol);
        }

        public void PlaySummitFanfare()
        {
            if (_sfxOneShotSource != null && _summitClip != null)
                _sfxOneShotSource.PlayOneShot(_summitClip, 0.62f * sfxVolume);
        }

        public void PlayUiClick()
        {
            if (_sfxOneShotSource != null && _uiClickClip != null)
                _sfxOneShotSource.PlayOneShot(_uiClickClip, 0.40f * sfxVolume);
        }

        public void PlayUiSelect()
        {
            if (_sfxOneShotSource != null && _uiSelectClip != null)
                _sfxOneShotSource.PlayOneShot(_uiSelectClip, 0.48f * sfxVolume);
        }

        private void HandleCollisionImpact(float impactSpeed)
        {
            PlayCollisionThud(impactSpeed);
        }

        private void HandleGearShift()
        {
            _shiftDuckTimer = 0.13f;

            if (car == null || _exhaustPopSource == null || _exhaustPopClip == null)
                return;

            int gear = car.CurrentGear;
            bool isUpshift = gear >= _lastGear;
            _lastGear = gear;

            if (car.SpeedKmh < 18f)
                return;

            float now = Time.unscaledTime;
            if (now - _lastPopTime < 0.12f)
                return;
            _lastPopTime = now;

            _popSeed = unchecked(_popSeed * 1664525 + 1013904223);
            float jitter = ((_popSeed & 0xFFFF) / 65535f) * 2f - 1f;
            float basePitch = isUpshift ? 0.96f : 1.12f;
            float rpmBoost = Mathf.Clamp01(_smoothRpmNorm);
            float vol = Mathf.Lerp(0.18f, 0.36f, rpmBoost) * sfxVolume;

            _exhaustPopSource.pitch = basePitch + jitter * 0.08f;
            _exhaustPopSource.PlayOneShot(_exhaustPopClip, vol);
        }

        private void HandleCheckpointReached(int index, string label)
        {
            PlayCheckpointChime();
        }

        private void RebindGameStateEvents()
        {
            if (_boundGameState == gameState)
                return;

            UnbindGameStateEvents();
            _boundGameState = gameState;
            if (_boundGameState != null)
                _boundGameState.OnCheckpointReached += HandleCheckpointReached;
        }

        private void UnbindGameStateEvents()
        {
            if (_boundGameState == null)
                return;

            _boundGameState.OnCheckpointReached -= HandleCheckpointReached;
            _boundGameState = null;
        }

        private void RebindCarEvents()
        {
            if (_boundCar == car)
                return;

            UnbindCarEvents();
            _boundCar = car;
            if (_boundCar != null)
            {
                _lastGear = _boundCar.CurrentGear;
                _boundCar.OnCollisionImpact += HandleCollisionImpact;
                _boundCar.OnGearShift += HandleGearShift;
            }
        }

        private void UnbindCarEvents()
        {
            if (_boundCar == null)
                return;

            _boundCar.OnCollisionImpact -= HandleCollisionImpact;
            _boundCar.OnGearShift -= HandleGearShift;
            _boundCar = null;
        }

        private void UpdateVehicleLoops(float dt, bool isPlaying, bool isPaused)
        {
            if (_engineSource == null || _skidAsphaltSource == null || _skidSnowSource == null || _windSource == null)
                return;

            float muteFactor = isPaused ? 0.12f : (isPlaying ? 1f : 0.14f);

            if (car == null)
            {
                _engineSource.volume = 0f;
                _skidAsphaltSource.volume = 0f;
                _skidSnowSource.volume = 0f;
                _windSource.volume = 0f;
                return;
            }

            float maxRpm = (car.Config != null && car.Config.maxRpm > 1000f) ? car.Config.maxRpm : 8200f;
            float targetRpmNorm = Mathf.Clamp01((car.EngineRpm - 800f) / (maxRpm - 800f));
            _smoothRpmNorm = Mathf.Lerp(_smoothRpmNorm, targetRpmNorm, 1f - Mathf.Exp(-16f * dt));

            if (_shiftDuckTimer > 0f)
                _shiftDuckTimer = Mathf.Max(0f, _shiftDuckTimer - dt);

            float shiftProgress = 1f - (_shiftDuckTimer / 0.13f);
            float shiftDip = _shiftDuckTimer > 0f ? Mathf.Lerp(0.34f, 1f, shiftProgress * shiftProgress) : 1f;
            float throttle = Mathf.Clamp01(car.ThrottleInput);
            float throttleBoost = Mathf.Lerp(0.58f, 1f, throttle);
            float engineVol = Mathf.Lerp(0.14f, 0.38f, _smoothRpmNorm) * throttleBoost * shiftDip * muteFactor * sfxVolume;

            _engineSource.pitch = Mathf.Lerp(0.58f, 2.52f, _smoothRpmNorm);
            _engineSource.volume = engineVol;

            if (_engineFilter != null)
            {
                float openFactor = Mathf.Clamp01(_smoothRpmNorm * 0.62f + throttle * 0.45f) * shiftDip;
                float targetCutoff = Mathf.Lerp(680f, 4400f, openFactor);
                _engineFilter.cutoffFrequency = Mathf.Lerp(_engineFilter.cutoffFrequency, targetCutoff, 1f - Mathf.Exp(-14f * dt));
            }

            float speed01 = Mathf.Clamp01(car.SpeedKmh / 260f);
            float targetWindVol = Mathf.Pow(speed01, 1.35f) * 0.32f * muteFactor * sfxVolume;
            _smoothWindVol = Mathf.Lerp(_smoothWindVol, targetWindVol, 1f - Mathf.Exp(-8f * dt));
            _windSource.pitch = Mathf.Lerp(0.72f, 1.56f, speed01);
            _windSource.volume = _smoothWindVol;

            float rawSlip = Mathf.Clamp01(Mathf.Max(car.SlipIntensity, Mathf.Abs(car.LateralG) * 0.48f));
            float movingMask = Mathf.InverseLerp(8f, 32f, car.SpeedKmh);
            bool isSnow = car.IsSlipperySurface;

            float asphaltSlip = Mathf.InverseLerp(0.14f, 0.95f, rawSlip);
            float snowSlip = Mathf.InverseLerp(0.08f, 0.92f, rawSlip);
            float targetAsphalt = isSnow ? 0f : asphaltSlip * movingMask * 0.34f * muteFactor * sfxVolume;
            float snowRollBed = movingMask * Mathf.Lerp(0.13f, 0.24f, speed01);
            float targetSnow = isSnow ? Mathf.Max(snowRollBed, snowSlip * movingMask * 0.38f) * muteFactor * sfxVolume : 0f;

            _skidAsphaltSource.volume = Mathf.Lerp(_skidAsphaltSource.volume, targetAsphalt, 1f - Mathf.Exp(-13f * dt));
            _skidAsphaltSource.pitch = Mathf.Lerp(0.86f, 1.22f, asphaltSlip);
            _skidSnowSource.volume = Mathf.Lerp(_skidSnowSource.volume, targetSnow, 1f - Mathf.Exp(-10f * dt));
            _skidSnowSource.pitch = Mathf.Lerp(0.84f, 1.24f, Mathf.Max(speed01 * 0.85f, snowSlip * 0.6f));
        }

        private void UpdateAmbientAndMusic(float dt, bool isPlaying, bool isPaused, bool isFinished)
        {
            if (_ambientUrbanSource == null || _ambientMountainSource == null ||
                _musicHighwaySource == null || _musicAlpineSource == null)
                return;

            float progress = gameState != null ? Mathf.Clamp01(gameState.RouteProgress01) : 0f;
            float targetMountain = progress;

            if (gameState != null)
            {
                RouteZone zone = gameState.CurrentZone;
                if (zone == RouteZone.VirajliDag || zone == RouteZone.Zirve)
                    targetMountain = 1f;
                else if (zone == RouteZone.DagEtegi)
                    targetMountain = Mathf.Max(progress, 0.55f);
                else if (zone == RouteZone.Otoban || zone == RouteZone.Sehir)
                    targetMountain = Mathf.Min(progress, 0.25f);
            }

            _smoothZoneBlend = Mathf.Lerp(_smoothZoneBlend, targetMountain, 1f - Mathf.Exp(-0.85f * dt));
            float targetMusicBlend = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.35f, 0.72f, _smoothZoneBlend));
            _smoothMusicBlend = Mathf.Lerp(_smoothMusicBlend, targetMusicBlend, 1f - Mathf.Exp(-0.6f * dt));

            float ambientMute = isPaused ? 0.22f : 1f;
            float ambientBase = 0.16f * sfxVolume * ambientMute;
            float zoneAngle = _smoothZoneBlend * Mathf.PI * 0.5f;
            _ambientUrbanSource.volume = ambientBase * Mathf.Cos(zoneAngle);
            _ambientMountainSource.volume = ambientBase * Mathf.Sin(zoneAngle) * 1.08f;

            // Equal-power crossfade prevents a mid-climb volume dip between highway and alpine stems.
            float musicDuck = isPaused ? 0.26f : (isFinished ? 0.44f : (isPlaying ? 0.48f : 0.36f));
            float totalMusic = musicDuck * musicVolume;
            float musicAngle = _smoothMusicBlend * Mathf.PI * 0.5f;
            _musicHighwaySource.volume = totalMusic * Mathf.Cos(musicAngle);
            _musicAlpineSource.volume = totalMusic * Mathf.Sin(musicAngle);
        }

        private void BuildSources()
        {
            _engineSource = CreateSource("EngineLoop", true, sfxGroup);
            _engineFilter = _engineSource.gameObject.AddComponent<AudioLowPassFilter>();
            _engineFilter.cutoffFrequency = 1800f;
            _engineFilter.lowpassResonanceQ = 1.15f;

            _skidAsphaltSource = CreateSource("SkidAsphaltLoop", true, sfxGroup);
            _skidSnowSource = CreateSource("SkidSnowLoop", true, sfxGroup);
            _windSource = CreateSource("WindLoop", true, sfxGroup);
            _ambientUrbanSource = CreateSource("AmbientUrbanLoop", true, sfxGroup);
            _ambientMountainSource = CreateSource("AmbientMountainLoop", true, sfxGroup);
            _musicHighwaySource = CreateSource("MusicHighwayLoop", true, musicGroup);
            _musicAlpineSource = CreateSource("MusicAlpineLoop", true, musicGroup);
            _sfxOneShotSource = CreateSource("SfxOneShot", false, sfxGroup);
            _impactOneShotSource = CreateSource("ImpactOneShot", false, sfxGroup);
            _exhaustPopSource = CreateSource("ExhaustPopOneShot", false, sfxGroup);
        }

        private AudioSource CreateSource(string objectName, bool loop, AudioMixerGroup group)
        {
            var child = new GameObject(objectName);
            child.transform.SetParent(transform, false);
            var src = child.AddComponent<AudioSource>();
            src.loop = loop;
            src.playOnAwake = false;
            src.spatialBlend = 0f;
            src.volume = 0f;
            src.pitch = 1f;
            if (group != null)
                src.outputAudioMixerGroup = group;
            return src;
        }

        private void AssignAndStartLoops()
        {
            double syncStart = AudioSettings.dspTime + 0.08;

            _engineSource.clip = _engineClip;
            _skidAsphaltSource.clip = _skidAsphaltClip;
            _skidSnowSource.clip = _skidSnowClip;
            _windSource.clip = _windClip;
            _ambientUrbanSource.clip = _ambientUrbanClip;
            _ambientMountainSource.clip = _ambientMountainClip;
            _musicHighwaySource.clip = _musicHighwayClip;
            _musicAlpineSource.clip = _musicAlpineClip;

            _engineSource.Play();
            _skidAsphaltSource.Play();
            _skidSnowSource.Play();
            _windSource.Play();
            _ambientUrbanSource.Play();
            _ambientMountainSource.Play();
            // Schedule both music stems on the same DSP timestamp so crossfades remain beat-locked.
            _musicHighwaySource.PlayScheduled(syncStart);
            _musicAlpineSource.PlayScheduled(syncStart);
        }

        private void SynthesizeClips()
        {
            _engineClip = CreateEngineLoop();
            _exhaustPopClip = CreateExhaustPop();
            _skidAsphaltClip = CreateAsphaltSkidLoop();
            _skidSnowClip = CreateSnowSkidLoop();
            _windClip = CreateWindLoop();
            _ambientUrbanClip = CreateAmbientLoop("AmbientUrban", 2.5f, false, 303);
            _ambientMountainClip = CreateAmbientLoop("AmbientMountain", 2.5f, true, 404);
            _musicHighwayClip = CreateHighwayMusicLoop();
            _musicAlpineClip = CreateAlpineMusicLoop();
            _checkpointClip = CreateCheckpointChime();
            _collisionClip = CreateCollisionThud();
            _summitClip = CreateSummitFanfare();
            _uiClickClip = CreateUiClick();
            _uiSelectClip = CreateUiSelect();
        }

        private static AudioClip CreateEngineLoop()
        {
            const float duration = 2.0f;
            int length = Mathf.RoundToInt(LoopSampleRate * duration);
            float[] data = new float[length];
            const float invSr = 1f / LoopSampleRate;

            // Every frequency is a multiple of 0.5 Hz so all oscillators wrap on exact integer cycles over 2.0 s.
            const float f0 = 88f;
            const float fDetune = 88.5f;
            const float f2Detune = 176.5f;
            const float fSub = 44f;
            const float fHalf1 = 66f;
            const float fHalf2 = 132f;
            const float fChug1 = 22f;
            const float fChug2 = 11f;

            float p0 = 0f, pDet = 0f, p2Det = 0f, pSub = 0f, pH1 = 0f, pH2 = 0f, pC1 = 0f, pC2 = 0f;
            float lpState = 0f;
            double sum = 0.0;

            // Warm up the 1-pole filter so sample 0 matches the steady-state value at loop wrap.
            for (int i = -64; i < length; i++)
            {
                float core =
                    FastSinTurns(p0) * 0.34f +
                    FastSinTurns(p0 * 2f) * 0.23f +
                    FastSinTurns(p0 * 3f) * 0.16f +
                    FastSinTurns(p0 * 4f) * 0.11f +
                    FastSinTurns(p0 * 5f) * 0.07f +
                    FastSinTurns(p0 * 6f) * 0.045f +
                    FastSinTurns(p0 * 7f) * 0.025f +
                    FastSinTurns(p0 * 8f) * 0.015f;

                float bankBeat = FastSinTurns(pDet) * 0.16f + FastSinTurns(p2Det) * 0.09f;
                float v8Growl = FastSinTurns(pSub) * 0.30f + FastSinTurns(pH1) * 0.11f + FastSinTurns(pH2) * 0.10f;
                float pulse = 0.84f + 0.11f * FastSinTurns(pC1) + 0.05f * FastSinTurns(pC2);

                // Slight bias introduces even-harmonic exhaust warmth; DC offset is removed below.
                float saturated = FastTanh((core + bankBeat + v8Growl) * 1.35f + 0.10f) * pulse * 0.58f;
                lpState += 0.34f * (saturated - lpState);

                if (i >= 0)
                {
                    data[i] = lpState;
                    sum += lpState;
                }

                p0 = Wrap01(p0 + f0 * invSr);
                pDet = Wrap01(pDet + fDetune * invSr);
                p2Det = Wrap01(p2Det + f2Detune * invSr);
                pSub = Wrap01(pSub + fSub * invSr);
                pH1 = Wrap01(pH1 + fHalf1 * invSr);
                pH2 = Wrap01(pH2 + fHalf2 * invSr);
                pC1 = Wrap01(pC1 + fChug1 * invSr);
                pC2 = Wrap01(pC2 + fChug2 * invSr);
            }

            float dc = (float)(sum / length);
            for (int i = 0; i < length; i++)
                data[i] = Mathf.Clamp(data[i] - dc, -0.92f, 0.92f);

            AudioClip clip = AudioClip.Create("EngineLoop", length, 1, LoopSampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip CreateExhaustPop()
        {
            const float duration = 0.18f;
            int length = Mathf.RoundToInt(LoopSampleRate * duration);
            float[] data = new float[length];
            var rng = new System.Random(606);
            const float invSr = 1f / LoopSampleRate;

            float phase = 0f;
            float lp = 0f;
            float hpPrev = 0f;

            for (int i = 0; i < length; i++)
            {
                float t = i * invSr;
                float freq = 62f + 135f * Mathf.Exp(-t * 48f);
                phase = Wrap01(phase + freq * invSr);

                float attack = Mathf.Clamp01(t * 900f);
                float body = FastSinTurns(phase) * Mathf.Exp(-t * 32f) * 0.62f;

                float n = (float)(rng.NextDouble() * 2.0 - 1.0);
                lp += 0.36f * (n - lp);
                float hp = lp - hpPrev;
                hpPrev = lp;

                float mainCrack = hp * Mathf.Exp(-t * 72f) * 0.68f;
                float burble1 = t > 0.048f ? hp * Mathf.Exp(-(t - 0.048f) * 95f) * 0.42f : 0f;
                float burble2 = t > 0.098f ? hp * Mathf.Exp(-(t - 0.098f) * 110f) * 0.28f : 0f;

                data[i] = FastTanh((body + mainCrack + burble1 + burble2) * attack * 1.35f) * 0.65f;
            }

            ApplyLoopEndTaper(data, Mathf.RoundToInt(LoopSampleRate * 0.01f));
            AudioClip clip = AudioClip.Create("ExhaustPop", length, 1, LoopSampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip CreateAsphaltSkidLoop()
        {
            const float duration = 1.8f;
            int length = Mathf.RoundToInt(LoopSampleRate * duration);
            int fadeSamples = Mathf.RoundToInt(LoopSampleRate * 0.18f);
            float[] raw = new float[length + fadeSamples];
            var rng = new System.Random(101);
            const float invSr = 1f / LoopSampleRate;

            float lp1 = 0f, bp1 = 0f;
            float lp2 = 0f, bp2 = 0f;
            float smooth = 0f;
            float mod1 = 0f, mod2 = 0f;

            float f1 = 2f * Mathf.Sin(Mathf.PI * 1280f * invSr);
            float f2 = 2f * Mathf.Sin(Mathf.PI * 2260f * invSr);

            for (int i = 0; i < raw.Length; i++)
            {
                float n = (float)(rng.NextDouble() * 2.0 - 1.0);
                float hp1 = n - lp1 - 0.14f * bp1;
                bp1 += f1 * hp1;
                lp1 += f1 * bp1;

                float hp2 = n - lp2 - 0.18f * bp2;
                bp2 += f2 * hp2;
                lp2 += f2 * bp2;

                float wobble = 0.72f + 0.18f * FastSinTurns(mod1) + 0.10f * FastSinTurns(mod2);
                float grit = FastTanh((bp1 * 0.42f + bp2 * 0.26f + n * 0.07f) * wobble * 1.15f) * 0.54f;
                smooth += 0.62f * (grit - smooth);
                raw[i] = smooth;

                mod1 = Wrap01(mod1 + 8.5f * invSr);
                mod2 = Wrap01(mod2 + 14.5f * invSr);
            }

            float[] data = ApplyEqualPowerLoopCrossfade(raw, length, fadeSamples);
            AudioClip clip = AudioClip.Create("SkidAsphalt", length, 1, LoopSampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip CreateSnowSkidLoop()
        {
            const float duration = 1.8f;
            int length = Mathf.RoundToInt(LoopSampleRate * duration);
            int fadeSamples = Mathf.RoundToInt(LoopSampleRate * 0.18f);
            float[] raw = new float[length + fadeSamples];
            var rng = new System.Random(202);
            const float invSr = 1f / LoopSampleRate;

            float crunchLp = 0f, crunchBp = 0f;
            float hissLp = 0f;
            float env1 = 0f, env2 = 0f;
            float fCrunch = 2f * Mathf.Sin(Mathf.PI * 340f * invSr);
            float grainAmp = 0f;

            for (int i = 0; i < raw.Length; i++)
            {
                float n = (float)(rng.NextDouble() * 2.0 - 1.0);

                // Low-mid tire compaction crunch.
                float hp = n - crunchLp - 0.38f * crunchBp;
                crunchBp += fCrunch * hp;
                crunchLp += fCrunch * crunchBp;

                // Airy dry-powder hiss (high-passed noise).
                hissLp += 0.28f * (n - hissLp);
                float hiss = n - hissLp;

                if (rng.NextDouble() > 0.978)
                    grainAmp = 0.28f + (float)rng.NextDouble() * 0.55f;
                grainAmp *= 0.972f;

                float treadMod = 0.62f + 0.38f * FastSinTurns(env1) * FastSinTurns(env2);
                float sample = (crunchBp * 0.58f * treadMod + hiss * 0.26f + n * grainAmp * 0.34f);
                raw[i] = FastTanh(sample * 1.15f) * 0.56f;

                env1 = Wrap01(env1 + 13.5f * invSr);
                env2 = Wrap01(env2 + 6.0f * invSr);
            }

            float[] data = ApplyEqualPowerLoopCrossfade(raw, length, fadeSamples);
            AudioClip clip = AudioClip.Create("SkidSnow", length, 1, LoopSampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip CreateWindLoop()
        {
            const float duration = 2.2f;
            int length = Mathf.RoundToInt(LoopSampleRate * duration);
            int fadeSamples = Mathf.RoundToInt(LoopSampleRate * 0.22f);
            float[] raw = new float[length + fadeSamples];
            var rng = new System.Random(505);
            const float invSr = 1f / LoopSampleRate;

            float low = 0f;
            float midLp = 0f;
            float highLp = 0f;
            float gustPhase = 0f;
            float gustInc = (1f / duration) * invSr;

            for (int i = 0; i < raw.Length; i++)
            {
                float n = (float)(rng.NextDouble() * 2.0 - 1.0);
                low += 0.032f * (n - low);
                midLp += 0.16f * (n - midLp);
                highLp += 0.42f * (n - highLp);

                float gust = 0.80f + 0.20f * FastSinTurns(gustPhase);
                float body = low * 1.30f + (midLp - low) * 0.46f + (highLp - midLp) * 0.12f;
                raw[i] = FastTanh(body * gust * 1.05f) * 0.55f;
                gustPhase = Wrap01(gustPhase + gustInc);
            }

            float[] data = ApplyEqualPowerLoopCrossfade(raw, length, fadeSamples);
            AudioClip clip = AudioClip.Create("WindLoop", length, 1, LoopSampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip CreateAmbientLoop(string name, float duration, bool mountain, int seed)
        {
            int length = Mathf.RoundToInt(LoopSampleRate * duration);
            int fadeSamples = Mathf.RoundToInt(LoopSampleRate * 0.30f);
            float[] raw = new float[length + fadeSamples];
            var rng = new System.Random(seed);
            const float invSr = 1f / LoopSampleRate;

            float lp = 0f, bp = 0f;
            float lp2 = 0f, bp2 = 0f;
            float f1 = 2f * Mathf.Sin(Mathf.PI * (mountain ? 620f : 120f) * invSr);
            float f2 = 2f * Mathf.Sin(Mathf.PI * (mountain ? 1420f : 270f) * invSr);
            float swayPhase = 0f;
            float swayInc = (1f / duration) * invSr;
            float humPhase = 0f;

            for (int i = 0; i < raw.Length; i++)
            {
                float n = (float)(rng.NextDouble() * 2.0 - 1.0);
                float hp1 = n - lp - (mountain ? 0.22f : 0.48f) * bp;
                bp += f1 * hp1;
                lp += f1 * bp;

                float hp2 = n - lp2 - (mountain ? 0.26f : 0.55f) * bp2;
                bp2 += f2 * hp2;
                lp2 += f2 * bp2;

                float sample;
                if (mountain)
                {
                    float sway = 0.62f + 0.38f * FastSinTurns(swayPhase);
                    sample = (bp * 0.46f + bp2 * 0.16f + lp * 0.22f) * sway;
                }
                else
                {
                    float hum = FastSinTurns(humPhase) * 0.05f;
                    sample = lp * 0.68f + bp2 * 0.16f + hum;
                    humPhase = Wrap01(humPhase + 55f * invSr);
                }

                raw[i] = FastTanh(sample * 1.1f) * 0.55f;
                swayPhase = Wrap01(swayPhase + swayInc);
            }

            float[] data = ApplyEqualPowerLoopCrossfade(raw, length, fadeSamples);
            AudioClip clip = AudioClip.Create(name, length, 1, LoopSampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip CreateHighwayMusicLoop()
        {
            const float beatSec = 60f / Bpm;
            const float totalSec = beatSec * 32f;
            int length = Mathf.RoundToInt(LoopSampleRate * totalSec);
            float[] data = new float[length];
            const float invSr = 1f / LoopSampleRate;
            const float invBeatSec = 1f / beatSec;

            // Dm9 -> Bbmaj7 -> Fmaj9 -> Cadd9 over 8 bars (2 bars per chord), locked to the alpine stem.
            float[] bassRoots = { 73.42f, 58.27f, 87.31f, 65.41f };
            float[][] pads =
            {
                new[] { 146.83f, 220.00f, 261.63f, 329.63f },
                new[] { 116.54f, 174.61f, 220.00f, 293.66f },
                new[] { 174.61f, 261.63f, 329.63f, 392.00f },
                new[] { 130.81f, 196.00f, 293.66f, 329.63f }
            };
            float[][] arps =
            {
                new[] { 293.66f, 349.23f, 440.00f, 523.25f },
                new[] { 233.08f, 293.66f, 349.23f, 440.00f },
                new[] { 261.63f, 349.23f, 440.00f, 523.25f },
                new[] { 261.63f, 329.63f, 392.00f, 523.25f }
            };

            var rng = new System.Random(707);
            float bassLp = 0f, hatLp = 0f, snareLp = 0f, padLp = 0f;
            float bassPhase = 0f, arpPhase = 0f, snarePhase = 0f;
            float p0 = 0f, p1 = 0f, p2 = 0f, p3 = 0f;

            for (int i = 0; i < length; i++)
            {
                float t = i * invSr;
                float beatPos = t * invBeatSec;
                int intBeat = (int)beatPos;
                float beatFrac = beatPos - intBeat;
                int chordIdx = Mathf.Clamp(intBeat >> 3, 0, 3);
                float chordLocalBeat = beatPos - (chordIdx * 8);
                float chordFade = Mathf.Clamp01(chordLocalBeat * 8f) * Mathf.Clamp01((8f - chordLocalBeat) * 8f);

                float eighthPos = beatPos * 2f;
                int intEighth = (int)eighthPos;
                float eighthFrac = eighthPos - intEighth;

                // Punchy, rounded four-on-the-floor kick with monotonic downward pitch sweep.
                float kickTime = beatFrac * beatSec;
                float kickEnv = Mathf.Exp(-beatFrac * 9.8f) * Mathf.Clamp01(kickTime * 450f);
                float kickTurns = 50f * kickTime + (94f * beatSec / 26f) * (1f - Mathf.Exp(-beatFrac * 26f));
                float kick = FastSinTurns(kickTurns) * kickEnv * 0.34f;

                float sidechain = 1f - 0.32f * Mathf.Exp(-beatFrac * 7.5f);

                float noise = (float)(rng.NextDouble() * 2.0 - 1.0);
                hatLp += 0.30f * (noise - hatLp);
                float hatHi = noise - hatLp;
                float offBeatFrac = (beatPos + 0.5f) - Mathf.Floor(beatPos + 0.5f);
                float sixteenthFrac = (beatPos * 4f) - Mathf.Floor(beatPos * 4f);
                float hat = hatHi * Mathf.Exp(-offBeatFrac * 30f) * 0.065f +
                            hatHi * Mathf.Exp(-sixteenthFrac * 42f) * 0.022f;

                float snare = 0f;
                if ((intBeat & 3) == 1 || (intBeat & 3) == 3)
                {
                    snareLp += 0.16f * (noise - snareLp);
                    float sEnv = Mathf.Exp(-beatFrac * 18f) * Mathf.Clamp01(kickTime * 380f);
                    snarePhase = Wrap01(snarePhase + 185f * invSr);
                    snare = (snareLp * 0.65f + FastSinTurns(snarePhase) * 0.35f) * sEnv * 0.085f;
                }

                // Driving 8th-note analog bass with octave bounce on alternate eighths.
                float bassFreq = bassRoots[chordIdx] * (((intEighth & 1) == 1) ? 2f : 1f);
                bassPhase = Wrap01(bassPhase + bassFreq * invSr);
                float bassAtk = Mathf.Clamp01(eighthFrac * 26f);
                float bassEnv = Mathf.Exp(-eighthFrac * 4.4f) * bassAtk;
                float bassGain = ((intEighth & 1) == 1) ? 0.72f : 1f;
                float bassRaw = (FastSinTurns(bassPhase) * 0.66f +
                                 FastSinTurns(bassPhase * 2f) * 0.28f +
                                 FastSinTurns(bassPhase * 3f) * 0.12f) * bassEnv * bassGain;
                bassLp += 0.22f * (bassRaw - bassLp);

                // Warm analog pad with soft low-pass and chord-boundary taper.
                float[] pNotes = pads[chordIdx];
                p0 = Wrap01(p0 + pNotes[0] * invSr);
                p1 = Wrap01(p1 + pNotes[1] * invSr);
                p2 = Wrap01(p2 + pNotes[2] * invSr);
                p3 = Wrap01(p3 + pNotes[3] * invSr);
                float padRaw = (FastSinTurns(p0) + FastSinTurns(p1) + FastSinTurns(p2) + FastSinTurns(p3) +
                                FastSinTurns(p1 * 2f) * 0.15f) * 0.055f * chordFade;
                padLp += 0.18f * (padRaw - padLp);

                // Evolving melodic pluck arpeggio (gentle octave variation in second bar of each chord).
                float[] aNotes = arps[chordIdx];
                float arpFreq = aNotes[intEighth & 3] * (chordLocalBeat >= 4f && (intEighth & 3) == 3 ? 2f : 1f);
                arpPhase = Wrap01(arpPhase + arpFreq * invSr);
                float arpEnv = Mathf.Exp(-eighthFrac * 5.6f) * Mathf.Clamp01(eighthFrac * 30f);
                float arp = (FastSinTurns(arpPhase) * 0.78f + FastSinTurns(arpPhase * 2f) * 0.16f) * arpEnv * 0.088f;

                float mix = kick + hat + snare + (bassLp * 0.44f + padLp + arp) * sidechain;
                data[i] = FastTanh(mix * 1.15f) * 0.56f;
            }

            ApplyLoopEndTaper(data, Mathf.RoundToInt(LoopSampleRate * 0.025f));
            AudioClip clip = AudioClip.Create("MusicHighwayLoop", length, 1, LoopSampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip CreateAlpineMusicLoop()
        {
            const float beatSec = 60f / Bpm;
            const float totalSec = beatSec * 32f;
            int length = Mathf.RoundToInt(LoopSampleRate * totalSec);
            float[] data = new float[length];
            const float invSr = 1f / LoopSampleRate;
            const float invBeatSec = 1f / beatSec;

            // Airy Dm9 -> Bbmaj7 -> Fmaj9 -> Csus4/C voicings locked to the highway bar grid.
            float[][] pads =
            {
                new[] { 146.83f, 220.00f, 329.63f, 349.23f },
                new[] { 116.54f, 220.00f, 293.66f, 349.23f },
                new[] { 174.61f, 261.63f, 329.63f, 392.00f },
                new[] { 130.81f, 196.00f, 261.63f, 349.23f }
            };
            float[] subRoots = { 73.42f, 58.27f, 87.31f, 65.41f };
            float[] bellMelody = { 587.33f, 523.25f, 440.00f, 392.00f, 523.25f, 659.25f, 587.33f, 440.00f };

            float p0 = 0f, p1 = 0f, p2 = 0f, p3 = 0f;
            float d0 = 0f, d1 = 0f, d2 = 0f, d3 = 0f;
            float subPhase = 0f, bellPhase = 0f, echoPhase = 0f;

            for (int i = 0; i < length; i++)
            {
                float t = i * invSr;
                float beatPos = t * invBeatSec;
                int intBeat = (int)beatPos;
                int chordIdx = Mathf.Clamp(intBeat >> 3, 0, 3);
                float chordLocalBeat = beatPos - (chordIdx * 8);
                float chordNorm = Mathf.Clamp01(chordLocalBeat * 0.125f);
                float swell = FastSinTurns(chordNorm * 0.5f);
                float chordFade = Mathf.Clamp01(chordLocalBeat * 5f) * Mathf.Clamp01((8f - chordLocalBeat) * 5f);

                float[] notes = pads[chordIdx];
                p0 = Wrap01(p0 + notes[0] * invSr);
                p1 = Wrap01(p1 + notes[1] * invSr);
                p2 = Wrap01(p2 + notes[2] * invSr);
                p3 = Wrap01(p3 + notes[3] * invSr);
                d0 = Wrap01(d0 + notes[0] * 1.0024f * invSr);
                d1 = Wrap01(d1 + notes[1] * 1.0024f * invSr);
                d2 = Wrap01(d2 + notes[2] * 1.0024f * invSr);
                d3 = Wrap01(d3 + notes[3] * 1.0024f * invSr);

                float pad =
                    (FastSinTurns(p0) + FastSinTurns(p1) + FastSinTurns(p2) + FastSinTurns(p3)) * 0.68f +
                    (FastSinTurns(d0) + FastSinTurns(d1) + FastSinTurns(d2) + FastSinTurns(d3)) * 0.32f;
                pad *= 0.088f * (0.42f + 0.58f * swell) * chordFade;

                // Soft deep alpine sub pulse at each chord bar start for smooth rhythmic continuity.
                subPhase = Wrap01(subPhase + subRoots[chordIdx] * invSr);
                float barFrac = (beatPos * 0.25f) - Mathf.Floor(beatPos * 0.25f);
                float subEnv = Mathf.Exp(-barFrac * 2.2f) * Mathf.Clamp01(barFrac * 24f);
                float sub = FastSinTurns(subPhase) * subEnv * 0.14f;

                float fourBeatSlot = beatPos * 0.25f;
                int bellIdx = ((int)fourBeatSlot) & 7;
                float bellFrac = fourBeatSlot - (int)fourBeatSlot;
                float bellFreq = bellMelody[bellIdx];
                bellPhase = Wrap01(bellPhase + bellFreq * invSr);
                float bellEnv = Mathf.Exp(-bellFrac * 2.7f) * (1f - Mathf.Exp(-bellFrac * 85f));
                float bell = (FastSinTurns(bellPhase) * 0.74f + FastSinTurns(bellPhase * 2f) * 0.14f + FastSinTurns(bellPhase * 3f) * 0.07f) * bellEnv * 0.135f;

                // Delicate delayed canyon echo tap offset by 3/8 of a bar.
                float echoSlot = fourBeatSlot - 0.375f;
                if (echoSlot < 0f)
                    echoSlot += 8f;
                int echoIdx = ((int)echoSlot) & 7;
                float echoFrac = echoSlot - (int)echoSlot;
                echoPhase = Wrap01(echoPhase + bellMelody[echoIdx] * invSr);
                float echoEnv = Mathf.Exp(-echoFrac * 3.1f) * (1f - Mathf.Exp(-echoFrac * 70f));
                float echo = FastSinTurns(echoPhase) * echoEnv * 0.045f;

                data[i] = FastTanh((pad + sub + bell + echo) * 1.08f) * 0.58f;
            }

            ApplyLoopEndTaper(data, Mathf.RoundToInt(LoopSampleRate * 0.035f));
            AudioClip clip = AudioClip.Create("MusicAlpineLoop", length, 1, LoopSampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip CreateCheckpointChime()
        {
            const float duration = 0.72f;
            int length = Mathf.RoundToInt(CrispSfxSampleRate * duration);
            float[] data = new float[length];
            const float invSr = 1f / CrispSfxSampleRate;

            // Open D5 -> A5 -> D6 chime blends harmonically across all Dm/F chords.
            float[] freqs = { 587.33f, 880.00f, 1174.66f };
            float[] starts = { 0f, 0.085f, 0.175f };
            float[] gains = { 0.30f, 0.32f, 0.24f };
            float[] decays = { 6.2f, 5.4f, 4.6f };
            float[] phases = new float[3];

            for (int i = 0; i < length; i++)
            {
                float t = i * invSr;
                float sum = 0f;
                for (int n = 0; n < 3; n++)
                {
                    float nt = t - starts[n];
                    if (nt <= 0f)
                        continue;

                    phases[n] = Wrap01(phases[n] + freqs[n] * invSr);
                    float env = Mathf.Exp(-nt * decays[n]) * Mathf.Clamp01(nt * 240f);
                    sum += (FastSinTurns(phases[n]) * 0.78f + FastSinTurns(phases[n] * 2f) * 0.16f + FastSinTurns(phases[n] * 3f) * 0.05f) * env * gains[n];
                }

                data[i] = FastTanh(sum * 1.05f) * 0.62f;
            }

            ApplyLoopEndTaper(data, Mathf.RoundToInt(CrispSfxSampleRate * 0.015f));
            AudioClip clip = AudioClip.Create("CheckpointChime", length, 1, CrispSfxSampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip CreateCollisionThud()
        {
            const float duration = 0.48f;
            int length = Mathf.RoundToInt(LoopSampleRate * duration);
            float[] data = new float[length];
            var rng = new System.Random(808);
            const float invSr = 1f / LoopSampleRate;

            float thumpPhase = 0f;
            float lp = 0f;
            float scrapeLp = 0f, scrapeBp = 0f;
            float fScrape = 2f * Mathf.Sin(Mathf.PI * 1480f * invSr);

            for (int i = 0; i < length; i++)
            {
                float t = i * invSr;
                float thumpFreq = 42f + 98f * Mathf.Exp(-t * 24f);
                thumpPhase = Wrap01(thumpPhase + thumpFreq * invSr);
                float thump = FastSinTurns(thumpPhase) * Mathf.Exp(-t * 11.5f) * 0.74f;

                float noise = (float)(rng.NextDouble() * 2.0 - 1.0);
                lp += 0.22f * (noise - lp);
                float crunch = lp * Mathf.Exp(-t * 19f) * 0.50f;

                float hp = noise - scrapeLp - 0.24f * scrapeBp;
                scrapeBp += fScrape * hp;
                scrapeLp += fScrape * scrapeBp;
                float scrapeEnv = Mathf.Exp(-t * 6.5f) * Mathf.Clamp01(t * 95f);
                float scrape = scrapeBp * scrapeEnv * 0.26f;

                float attack = Mathf.Clamp01(t * 480f);
                data[i] = FastTanh((thump + crunch + scrape) * attack * 1.45f) * 0.72f;
            }

            ApplyLoopEndTaper(data, Mathf.RoundToInt(LoopSampleRate * 0.02f));
            AudioClip clip = AudioClip.Create("CollisionThud", length, 1, LoopSampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip CreateSummitFanfare()
        {
            const float duration = 2.8f;
            int length = Mathf.RoundToInt(CrispSfxSampleRate * duration);
            float[] data = new float[length];
            const float invSr = 1f / CrispSfxSampleRate;

            // Warm F major ascent (grounding F3 pedal + Fmaj9 glowing bloom).
            float[] notes = { 174.61f, 349.23f, 440.00f, 523.25f, 659.25f, 698.46f, 880.00f };
            float[] offsets = { 0.00f, 0.00f, 0.13f, 0.26f, 0.56f, 0.40f, 0.58f };
            float[] gains = { 0.22f, 0.21f, 0.19f, 0.20f, 0.11f, 0.22f, 0.19f };
            float[] decays = { 1.15f, 1.35f, 1.45f, 1.45f, 1.65f, 1.50f, 1.55f };
            float[] pMain = new float[notes.Length];
            float[] pDet = new float[notes.Length];

            for (int i = 0; i < length; i++)
            {
                float t = i * invSr;
                float sum = 0f;
                for (int n = 0; n < notes.Length; n++)
                {
                    float nt = t - offsets[n];
                    if (nt <= 0f)
                        continue;

                    float f = notes[n];
                    pMain[n] = Wrap01(pMain[n] + f * invSr);
                    pDet[n] = Wrap01(pDet[n] + f * 1.0025f * invSr);

                    float attack = Mathf.Clamp01(nt * 32f);
                    float env = Mathf.Exp(-nt * decays[n]) * attack;
                    float voice = FastSinTurns(pMain[n]) * 0.58f +
                                  FastSinTurns(pDet[n]) * 0.24f +
                                  FastSinTurns(pMain[n] * 2f) * 0.14f +
                                  FastSinTurns(pMain[n] * 3f) * 0.04f;
                    sum += voice * env * gains[n];
                }

                data[i] = FastTanh(sum * 1.15f) * 0.66f;
            }

            ApplyLoopEndTaper(data, Mathf.RoundToInt(CrispSfxSampleRate * 0.06f));
            AudioClip clip = AudioClip.Create("SummitFanfare", length, 1, CrispSfxSampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip CreateUiClick()
        {
            const float duration = 0.038f;
            int length = Mathf.RoundToInt(CrispSfxSampleRate * duration);
            float[] data = new float[length];
            const float invSr = 1f / CrispSfxSampleRate;
            float phase = 0f;

            for (int i = 0; i < length; i++)
            {
                float t = i * invSr;
                float freq = 620f + 360f * Mathf.Exp(-t * 140f);
                phase = Wrap01(phase + freq * invSr);
                float attack = Mathf.Clamp01(t * 750f);
                data[i] = FastSinTurns(phase) * Mathf.Exp(-t * 115f) * attack * 0.42f;
            }

            ApplyEndFade(data, Mathf.RoundToInt(CrispSfxSampleRate * 0.004f));
            AudioClip clip = AudioClip.Create("UiClick", length, 1, CrispSfxSampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip CreateUiSelect()
        {
            const float duration = 0.16f;
            int length = Mathf.RoundToInt(CrispSfxSampleRate * duration);
            float[] data = new float[length];
            const float invSr = 1f / CrispSfxSampleRate;
            float p1 = 0f, p2 = 0f;

            for (int i = 0; i < length; i++)
            {
                float t = i * invSr;
                p1 = Wrap01(p1 + 587.33f * invSr);
                float n1 = FastSinTurns(p1) * Mathf.Exp(-t * 34f) * Mathf.Clamp01(t * 500f);

                float n2 = 0f;
                float t2 = t - 0.038f;
                if (t2 > 0f)
                {
                    p2 = Wrap01(p2 + 880.00f * invSr);
                    n2 = (FastSinTurns(p2) * 0.85f + FastSinTurns(p2 * 2f) * 0.12f) * Mathf.Exp(-t2 * 30f) * Mathf.Clamp01(t2 * 500f);
                }

                data[i] = (n1 * 0.34f + n2 * 0.38f);
            }

            ApplyEndFade(data, Mathf.RoundToInt(CrispSfxSampleRate * 0.015f));
            AudioClip clip = AudioClip.Create("UiSelect", length, 1, CrispSfxSampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static float[] BuildSinLut()
        {
            float[] lut = new float[SinLutSize + 1];
            for (int i = 0; i <= SinLutSize; i++)
                lut[i] = Mathf.Sin((i / (float)SinLutSize) * TwoPi);
            return lut;
        }

        private static float FastSinTurns(float turns)
        {
            float scaled = turns * SinLutSize;
            int i = Mathf.FloorToInt(scaled);
            float frac = scaled - i;
            int idx = i & SinLutMask;
            return SinLut[idx] + (SinLut[idx + 1] - SinLut[idx]) * frac;
        }

        private static float Wrap01(float phase)
        {
            return phase >= 1f ? phase - Mathf.Floor(phase) : phase;
        }

        private static float FastTanh(float x)
        {
            if (x >= 3f)
                return 1f;
            if (x <= -3f)
                return -1f;
            float x2 = x * x;
            return x * (27f + x2) / (27f + 9f * x2);
        }

        private static float SanitizeVolume(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
                return 0f;
            return Mathf.Clamp01(value);
        }

        private static float[] ApplyEqualPowerLoopCrossfade(float[] raw, int length, int fadeSamples)
        {
            float[] result = new float[length];
            Array.Copy(raw, result, length);
            float invFade = 1f / fadeSamples;
            for (int i = 0; i < fadeSamples; i++)
            {
                float angle = i * invFade * Mathf.PI * 0.5f;
                result[i] = raw[length + i] * Mathf.Cos(angle) + raw[i] * Mathf.Sin(angle);
            }
            return result;
        }

        private static void ApplyLoopEndTaper(float[] data, int taperSamples)
        {
            int n = data.Length;
            int count = Mathf.Min(taperSamples, n / 2);
            if (count <= 0)
                return;

            float invCount = 1f / count;
            for (int i = 0; i < count; i++)
            {
                float t = i * invCount;
                data[i] *= t;
                data[n - 1 - i] *= t;
            }
        }

        private static void ApplyEndFade(float[] data, int fadeSamples)
        {
            int n = data.Length;
            int count = Mathf.Min(fadeSamples, n);
            if (count <= 0)
                return;

            float invCount = 1f / count;
            for (int i = 0; i < count; i++)
                data[n - 1 - i] *= i * invCount;
        }

        private static void StopAndClearSource(AudioSource source)
        {
            if (source == null)
                return;

            source.Stop();
            source.clip = null;
        }

        private static void DestroyClip(ref AudioClip clip)
        {
            if (clip != null)
            {
                Destroy(clip);
                clip = null;
            }
        }
    }
}
