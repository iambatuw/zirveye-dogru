using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.UIElements;
using ZirveyeDogru.Audio;
using ZirveyeDogru.Core;
using ZirveyeDogru.Environment;
using ZirveyeDogru.Vehicle;

namespace ZirveyeDogru.UI
{
    [RequireComponent(typeof(PanelRenderer))]
    public class HUDController : MonoBehaviour
    {
        private const float GearFlashDuration = 0.24f;
        private const float CurveWarnEnterDeg = 24f;
        private const float CurveWarnExitDeg = 20f;
        private const float CurveStepMeters = 15f;
        private const float AltitudeBaseMeters = 120f;
        private const float AltitudeSummitMeters = 1850f;
        private const float CourseMaxElevation = 185f;

        private static readonly Color RpmLowColor = new Color(0.298f, 0.769f, 0.604f, 1f);   // #4CC49A
        private static readonly Color RpmMidColor = new Color(0.969f, 0.792f, 0.259f, 1f);   // #F7CA42
        private static readonly Color RpmHighColor = new Color(1.000f, 0.302f, 0.329f, 1f);  // #FF4D54
        private static readonly Color GearFlashBgColor = new Color(0.949f, 0.416f, 0.188f, 1f);
        private static readonly Color GearFlashBorderColor = new Color(1.000f, 0.620f, 0.420f, 1f);
        private static readonly Color GearFlashTextColor = new Color(0.071f, 0.094f, 0.125f, 1f);

        [SerializeField] private GameStateManager gameState;
        [SerializeField] private WeatherController weatherController;
        [SerializeField] private DayNightController dayNightController;
        [SerializeField] private ProceduralAudioSystem audioSystem;

        private PanelRenderer _panelRenderer;
        private int _uiVersion = -1;

        private VisualElement _hudRoot;
        private VisualElement _progressFill;
        private VisualElement _progressTicks;
        private Label _checkpointText;
        private Label _timerText;
        private Label _altitudeText;
        private Label _remainingText;
        private VisualElement _curveWarning;
        private Label _curveWarningText;
        private Button _pauseButton;
        private VisualElement _toastContainer;
        private VisualElement _toastIcon;
        private Label _toastTitle;
        private Label _toastSubtitle;
        private VisualElement _slipWarning;
        private MinimapElement _minimap;
        private Label _zoneLabel;
        private Label _weatherLabel;
        private VisualElement _headlightBadge;
        private Label _speedValue;
        private Label _gearBadge;
        private VisualElement _rpmFill;
        private VisualElement _rpmRedlineGlow;

        private CourseSpline _boundCourse;
        private GameStateManager _subscribedGameState;
        private ArcadeCarController _subscribedCar;
        private float _toastRemainingSeconds;
        private float _gearFlashTimer;
        private bool _gearFlashActive;
        private float _displayedSpeedKmh;
        private float _displayedRpmNorm;
        private int _lastCheckpointCount = -1;
        private int _lastTotalCheckpoints = -1;
        private int _lastSpeedKmh = int.MinValue;
        private int _lastGear = int.MinValue;
        private float _lastRpmNorm = -1f;
        private int _lastAltitudeMeters = int.MinValue;
        private int _lastRemainingTenths = int.MinValue;
        private int _lastCurveState;
        private int _lastCollisionCount;
        private RouteZone _lastZone = (RouteZone)(-1);
        private string _lastWeatherText = string.Empty;
        private bool _previewOverride;

        public VisualElement Root { get; private set; }

        private void Awake()
        {
            _panelRenderer = GetComponent<PanelRenderer>();
            ResolveReferences();
        }

        private void OnEnable()
        {
            if (!_panelRenderer)
                _panelRenderer = GetComponent<PanelRenderer>();

            ResolveReferences();
            SubscribeGameStateEvents();
            SubscribeCarEvents(gameState ? gameState.Car : null);

            if (_panelRenderer)
                _panelRenderer.RegisterUIReloadCallback(OnUIReload);
        }

        private void OnDisable()
        {
            if (_panelRenderer)
                _panelRenderer.UnregisterUIReloadCallback(OnUIReload);

            if (_pauseButton != null)
                _pauseButton.clicked -= OnPauseClicked;

            UnsubscribeCarEvents();
            UnsubscribeGameStateEvents();
        }

        private void OnUIReload(PanelRenderer panelRenderer, VisualElement rootElement, int version)
        {
            if (version == _uiVersion && Root != null)
                return;

            if (_pauseButton != null)
                _pauseButton.clicked -= OnPauseClicked;

            _uiVersion = version;
            Root = rootElement;
            _boundCourse = null;
            _lastCheckpointCount = -1;
            _lastTotalCheckpoints = -1;
            _lastSpeedKmh = int.MinValue;
            _lastGear = int.MinValue;
            _lastRpmNorm = -1f;
            _lastAltitudeMeters = int.MinValue;
            _lastRemainingTenths = int.MinValue;
            _lastCurveState = 0;
            _lastZone = (RouteZone)(-1);
            _lastWeatherText = string.Empty;
            _gearFlashTimer = 0f;
            _gearFlashActive = false;

            if (Root == null)
                return;

            _hudRoot = Root.Q<VisualElement>("hud-root");
            _progressFill = Root.Q<VisualElement>("hud-progress-fill");
            _progressTicks = Root.Q<VisualElement>("hud-progress-ticks");
            _checkpointText = Root.Q<Label>("hud-checkpoint-text");
            _timerText = Root.Q<Label>("hud-timer-text");
            _altitudeText = Root.Q<Label>("hud-altitude-text");
            _remainingText = Root.Q<Label>("hud-remaining-text");
            _curveWarning = Root.Q<VisualElement>("hud-curve-warning");
            _curveWarningText = Root.Q<Label>("hud-curve-warning-text");
            if (_curveWarningText == null && _curveWarning is Label curveLabelFallback)
                _curveWarningText = curveLabelFallback;
            _pauseButton = Root.Q<Button>("btn-pause");
            _toastContainer = Root.Q<VisualElement>("hud-toast");
            _toastIcon = Root.Q<VisualElement>("hud-toast-icon");
            _toastTitle = Root.Q<Label>("hud-toast-title");
            _toastSubtitle = Root.Q<Label>("hud-toast-subtitle");
            _slipWarning = Root.Q<VisualElement>("hud-slip-warning");
            _minimap = Root.Q<MinimapElement>("hud-minimap");
            _zoneLabel = Root.Q<Label>("hud-zone-label");
            _weatherLabel = Root.Q<Label>("hud-weather-label");
            _headlightBadge = Root.Q<VisualElement>("hud-headlight-badge");
            _speedValue = Root.Q<Label>("hud-speed-value");
            _gearBadge = Root.Q<Label>("hud-gear-badge");
            _rpmFill = Root.Q<VisualElement>("hud-rpm-fill");
            _rpmRedlineGlow = Root.Q<VisualElement>("hud-rpm-redline-glow");

            if (_minimap != null)
                _minimap.SyncCompassLabel();

            SetCurveWarning(0);
            ClearGearFlashVisual();

            if (_pauseButton != null)
                _pauseButton.clicked += OnPauseClicked;

            if (_hudRoot != null && !_previewOverride)
            {
                bool showHud = gameState && gameState.CurrentMode == GameMode.Playing;
                _hudRoot.style.display = showHud ? DisplayStyle.Flex : DisplayStyle.None;
            }

            if (gameState)
            {
                _lastCollisionCount = gameState.CollisionCount;
                BindCourseIfNeeded(gameState.Course);
                SubscribeCarEvents(gameState.Car);
            }
        }

        private void Update()
        {
            if (Root == null || _hudRoot == null)
                return;

            if (_previewOverride)
            {
                UpdateToastTimer(Time.unscaledDeltaTime);
                UpdateGearFlash(Time.unscaledDeltaTime);
                return;
            }

            if (!gameState)
            {
                if (_hudRoot.style.display != DisplayStyle.None)
                    _hudRoot.style.display = DisplayStyle.None;
                return;
            }

            bool isPlaying = gameState.CurrentMode == GameMode.Playing;
            DisplayStyle targetDisplay = isPlaying ? DisplayStyle.Flex : DisplayStyle.None;
            if (_hudRoot.style.display != targetDisplay)
                _hudRoot.style.display = targetDisplay;

            if (!isPlaying)
                return;

            SubscribeGameStateEvents();
            SubscribeCarEvents(gameState.Car);
            BindCourseIfNeeded(gameState.Course);
            UpdateTopStrip();
            UpdateAltitudeAndRemaining();
            UpdateCurveWarning();
            UpdateMinimapAndEnvironment();
            UpdateTelemetry(Time.deltaTime);
            UpdateGearFlash(Time.deltaTime);
            UpdateToastTimer(Time.unscaledDeltaTime);

            if (gameState.CollisionCount > _lastCollisionCount)
            {
                _lastCollisionCount = gameState.CollisionCount;
                ShowToast("ÇARPIŞMA", $"Toplam temas: {_lastCollisionCount}", true, 1.8f);
            }
        }

        public void SetPreviewState(
            float speedKmh,
            int gear,
            float rpmNormalized,
            float progress01,
            int checkpointsPassed,
            int totalCheckpoints,
            float elapsedSeconds,
            RouteZone zone,
            string weatherText,
            bool isSlippery,
            bool headlightsOn,
            bool showToast = false,
            string toastTitle = "KONTROL NOKTASI 2 / 6",
            string toastSubtitle = "Şehir Çıkışı")
        {
            _previewOverride = true;
            if (_hudRoot != null)
                _hudRoot.style.display = DisplayStyle.Flex;

            float clampedProgress = Mathf.Clamp01(progress01);
            if (_progressFill != null)
                _progressFill.style.width = Length.Percent(clampedProgress * 100f);

            BuildTicks(totalCheckpoints);

            if (_checkpointText != null)
                _checkpointText.text = $"{checkpointsPassed} / {totalCheckpoints}";

            if (_timerText != null)
                _timerText.text = FormatTime(elapsedSeconds);

            if (_altitudeText != null)
            {
                int previewAlt = Mathf.RoundToInt(Mathf.Lerp(AltitudeBaseMeters, AltitudeSummitMeters, clampedProgress));
                _lastAltitudeMeters = previewAlt;
                _altitudeText.text = $"{previewAlt} m";
            }

            if (_remainingText != null)
            {
                int previewTenths = Mathf.RoundToInt(Mathf.Max(0f, (1f - clampedProgress) * 3.2f) * 10f);
                _lastRemainingTenths = previewTenths;
                _remainingText.text = string.Format(CultureInfo.InvariantCulture, "{0:0.0} km", previewTenths * 0.1f);
            }

            SetCurveWarning(0);

            if (_zoneLabel != null)
                _zoneLabel.text = ZoneToTurkish(zone);

            if (_weatherLabel != null)
                _weatherLabel.text = weatherText;

            SetVisible(_slipWarning, isSlippery);
            SetVisible(_headlightBadge, headlightsOn);
            _displayedSpeedKmh = Mathf.Abs(speedKmh);
            _displayedRpmNorm = Mathf.Clamp01(rpmNormalized);
            ClearGearFlashVisual();
            ApplySpeedGearRpm(_displayedSpeedKmh, gear, _displayedRpmNorm);

            if (_minimap != null)
                _minimap.SetPreviewData();

            if (showToast)
                ShowToast(toastTitle, toastSubtitle, false, 999f);
            else
                HideToastImmediate();
        }

        public void ClearPreviewOverride()
        {
            _previewOverride = false;
            HideToastImmediate();
            SetCurveWarning(0);
            ClearGearFlashVisual();
            if (_hudRoot != null)
            {
                bool showHud = gameState && gameState.CurrentMode == GameMode.Playing;
                _hudRoot.style.display = showHud ? DisplayStyle.Flex : DisplayStyle.None;
            }
        }

        private void ResolveReferences()
        {
            if (!gameState)
                gameState = FindAnyObjectByType<GameStateManager>();
            if (!weatherController)
                weatherController = FindAnyObjectByType<WeatherController>();
            if (!dayNightController)
                dayNightController = FindAnyObjectByType<DayNightController>();
            if (!audioSystem)
                audioSystem = FindAnyObjectByType<ProceduralAudioSystem>();
        }

        private void SubscribeGameStateEvents()
        {
            if (!gameState || _subscribedGameState == gameState)
                return;

            UnsubscribeGameStateEvents();
            _subscribedGameState = gameState;
            _subscribedGameState.OnModeChanged += HandleModeChanged;
            _subscribedGameState.OnCheckpointReached += HandleCheckpointReached;
            _subscribedGameState.OnZoneChanged += HandleZoneChanged;
            _subscribedGameState.OnRunFinished += HandleRunFinished;
        }

        private void UnsubscribeGameStateEvents()
        {
            if (!_subscribedGameState)
                return;

            _subscribedGameState.OnModeChanged -= HandleModeChanged;
            _subscribedGameState.OnCheckpointReached -= HandleCheckpointReached;
            _subscribedGameState.OnZoneChanged -= HandleZoneChanged;
            _subscribedGameState.OnRunFinished -= HandleRunFinished;
            _subscribedGameState = null;
        }

        private void SubscribeCarEvents(ArcadeCarController car)
        {
            if (_subscribedCar == car)
                return;

            UnsubscribeCarEvents();
            if (!car)
                return;

            _subscribedCar = car;
            _subscribedCar.OnGearShift += HandleGearShift;
        }

        private void UnsubscribeCarEvents()
        {
            if (!_subscribedCar)
                return;

            _subscribedCar.OnGearShift -= HandleGearShift;
            _subscribedCar = null;
        }

        private void HandleGearShift()
        {
            if (_gearBadge == null)
                return;

            _gearFlashTimer = GearFlashDuration;
            _gearFlashActive = true;
            ApplyGearFlashVisual(1f);
        }

        private void HandleModeChanged(GameMode mode)
        {
            if (_previewOverride || _hudRoot == null)
                return;

            bool isPlaying = mode == GameMode.Playing;
            _hudRoot.style.display = isPlaying ? DisplayStyle.Flex : DisplayStyle.None;

            if (isPlaying && gameState)
            {
                _lastCollisionCount = gameState.CollisionCount;
                BindCourseIfNeeded(gameState.Course);
                SubscribeCarEvents(gameState.Car);
                if (gameState.ElapsedTime < 0.5f)
                {
                    HideToastImmediate();
                    SetCurveWarning(0);
                    ClearGearFlashVisual();
                }
            }
            else
            {
                SetCurveWarning(0);
                ClearGearFlashVisual();
            }
        }

        private void HandleCheckpointReached(int index, string label)
        {
            if (!gameState)
                return;

            int total = Mathf.Max(1, gameState.TotalCheckpoints);
            int passed = Mathf.Clamp(gameState.CheckpointsPassed, index + 1, total);
            string subtitle = string.IsNullOrWhiteSpace(label) ? ZoneToTurkish(gameState.CurrentZone) : label;
            ShowToast($"KONTROL NOKTASI {passed} / {total}", subtitle, false, 2.6f);
        }

        private void HandleZoneChanged(RouteZone zone)
        {
            if (_zoneLabel != null && zone != _lastZone)
            {
                _lastZone = zone;
                _zoneLabel.text = ZoneToTurkish(zone);
            }
        }

        private void HandleRunFinished()
        {
            HideToastImmediate();
        }

        private void OnPauseClicked()
        {
            if (audioSystem)
                audioSystem.PlayUiClick();

            if (gameState && gameState.CurrentMode == GameMode.Playing)
                gameState.PauseGame();
        }

        private void BindCourseIfNeeded(CourseSpline course)
        {
            if (!course || course == _boundCourse || _minimap == null)
                return;

            _boundCourse = course;
            Vector2[] polyline = course.GetMinimapPolyline(120);
            var checkpoints = course.Checkpoints;
            var cpPositions = new List<Vector2>();
            var tickFractions = new List<float>();

            float totalLen = Mathf.Max(1f, course.TotalLength);
            if (checkpoints != null)
            {
                for (int i = 0; i < checkpoints.Count; i++)
                {
                    Vector3 pos = checkpoints[i].position;
                    cpPositions.Add(new Vector2(pos.x, pos.z));
                    tickFractions.Add(Mathf.Clamp01(checkpoints[i].distance / totalLen));
                }
            }

            _minimap.SetCourseData(polyline, cpPositions);
            BuildTicksFromFractions(tickFractions);
        }

        private void BuildTicks(int count)
        {
            if (_progressTicks == null)
                return;

            _progressTicks.Clear();
            if (count <= 1)
                return;

            for (int i = 1; i < count; i++)
            {
                var tick = new VisualElement();
                tick.pickingMode = PickingMode.Ignore;
                tick.AddToClassList("hud-progress-tick");
                tick.style.left = Length.Percent((i / (float)count) * 100f);
                _progressTicks.Add(tick);
            }
        }

        private void BuildTicksFromFractions(List<float> fractions)
        {
            if (_progressTicks == null)
                return;

            _progressTicks.Clear();
            for (int i = 0; i < fractions.Count - 1; i++)
            {
                float f = fractions[i];
                if (f <= 0.02f || f >= 0.98f)
                    continue;

                var tick = new VisualElement();
                tick.pickingMode = PickingMode.Ignore;
                tick.AddToClassList("hud-progress-tick");
                tick.style.left = Length.Percent(f * 100f);
                _progressTicks.Add(tick);
            }
        }

        private void UpdateTopStrip()
        {
            if (_progressFill != null)
                _progressFill.style.width = Length.Percent(Mathf.Clamp01(gameState.RouteProgress01) * 100f);

            int passed = gameState.CheckpointsPassed;
            int total = gameState.TotalCheckpoints;
            if (_checkpointText != null && (passed != _lastCheckpointCount || total != _lastTotalCheckpoints))
            {
                _lastCheckpointCount = passed;
                _lastTotalCheckpoints = total;
                _checkpointText.text = $"{passed} / {total}";
            }

            if (_timerText != null)
                _timerText.text = FormatTime(gameState.ElapsedTime);
        }

        private void UpdateMinimapAndEnvironment()
        {
            ArcadeCarController car = gameState.Car;
            if (_minimap != null && car)
            {
                Transform carTransform = car.transform;
                Vector2 posXZ = new Vector2(carTransform.position.x, carTransform.position.z);
                float yaw = carTransform.eulerAngles.y;
                _minimap.UpdateProgress(posXZ, yaw, gameState.RouteProgress01, gameState.CheckpointsPassed);
            }

            RouteZone zone = gameState.CurrentZone;
            if (_zoneLabel != null && zone != _lastZone)
            {
                _lastZone = zone;
                _zoneLabel.text = ZoneToTurkish(zone);
            }

            bool isSnowWeather = false;
            bool weatherSlippery = false;
            string weatherText = "Açık";

            if (weatherController)
            {
                string rawWeather = weatherController.CurrentWeather.ToString();
                weatherSlippery = weatherController.IsRoadSlippery;
                if (string.Equals(rawWeather, "Kar", StringComparison.OrdinalIgnoreCase))
                {
                    weatherText = "Kar";
                    isSnowWeather = true;
                }
                else if (string.Equals(rawWeather, "Bulutlu", StringComparison.OrdinalIgnoreCase))
                {
                    weatherText = "Bulutlu";
                }
            }

            if (dayNightController && dayNightController.IsNight && !isSnowWeather)
                weatherText = weatherText == "Bulutlu" ? "Bulutlu Gece" : "Gece";

            if (_weatherLabel != null && !string.Equals(weatherText, _lastWeatherText, StringComparison.Ordinal))
            {
                _lastWeatherText = weatherText;
                _weatherLabel.text = weatherText;
            }

            bool isSlippery = weatherSlippery || isSnowWeather || (car && car.IsSlipperySurface);
            SetVisible(_slipWarning, isSlippery);
        }

        private void UpdateAltitudeAndRemaining()
        {
            if (_altitudeText != null)
            {
                int altitudeMeters = Mathf.RoundToInt(
                    Mathf.Lerp(AltitudeBaseMeters, AltitudeSummitMeters,
                        Mathf.Clamp01(gameState.CurrentRoadSample.position.y / CourseMaxElevation)));
                if (altitudeMeters != _lastAltitudeMeters)
                {
                    _lastAltitudeMeters = altitudeMeters;
                    _altitudeText.text = $"{altitudeMeters} m";
                }
            }

            if (_remainingText != null)
            {
                float remainingMeters = 0f;
                CourseSpline course = gameState.Course;
                if (course)
                {
                    float targetDist = course.FinishDistance > 0f ? course.FinishDistance : course.TotalLength;
                    remainingMeters = Mathf.Max(0f, targetDist - gameState.CurrentRoadSample.distance);
                }

                int remainingTenths = Mathf.RoundToInt(remainingMeters * 0.01f);
                if (remainingTenths != _lastRemainingTenths)
                {
                    _lastRemainingTenths = remainingTenths;
                    _remainingText.text = string.Format(CultureInfo.InvariantCulture, "{0:0.0} km", remainingTenths * 0.1f);
                }
            }
        }

        private void UpdateCurveWarning()
        {
            if (_curveWarning == null && _curveWarningText == null)
                return;

            CourseSpline course = gameState.Course;
            if (!course)
            {
                SetCurveWarning(0);
                return;
            }

            float currentDist = gameState.CurrentRoadSample.distance;
            float maxDist = course.FinishDistance > 0f ? course.FinishDistance : course.TotalLength;
            if (currentDist >= maxDist - 35f)
            {
                SetCurveWarning(0);
                return;
            }

            // Accumulate short-step signed heading deltas to avoid 180-degree sign flips on hairpins.
            float angle45 = AccumulateTurnAngle(course, currentDist, 0f, 45f, maxDist);
            float angle85 = AccumulateTurnAngle(course, currentDist, 0f, 85f, maxDist);
            float angle35to110 = AccumulateTurnAngle(course, currentDist, 35f, 110f, maxDist);

            float selectedAngle = 0f;
            if (Mathf.Abs(angle45) >= CurveWarnEnterDeg)
                selectedAngle = angle45;
            else if (Mathf.Abs(angle85) >= CurveWarnEnterDeg)
                selectedAngle = angle85;
            else if (Mathf.Abs(angle35to110) >= CurveWarnEnterDeg)
                selectedAngle = angle35to110;
            else if (_lastCurveState != 0)
            {
                float holdAngle = Mathf.Abs(angle45) >= Mathf.Abs(angle85) ? angle45 : angle85;
                if (Mathf.Abs(angle35to110) > Mathf.Abs(holdAngle))
                    holdAngle = angle35to110;
                if (Mathf.Abs(holdAngle) >= CurveWarnExitDeg && (int)Mathf.Sign(holdAngle) == _lastCurveState)
                    selectedAngle = holdAngle;
            }

            int nextState = 0;
            if (selectedAngle >= CurveWarnExitDeg && (selectedAngle >= CurveWarnEnterDeg || _lastCurveState == 1))
                nextState = 1;
            else if (selectedAngle <= -CurveWarnExitDeg && (selectedAngle <= -CurveWarnEnterDeg || _lastCurveState == -1))
                nextState = -1;

            SetCurveWarning(nextState);
        }

        private static float AccumulateTurnAngle(CourseSpline course, float currentDist, float startOffset, float endOffset, float maxDist)
        {
            float startDist = Mathf.Min(currentDist + startOffset, maxDist);
            float endDist = Mathf.Min(currentDist + endOffset, maxDist);
            if (endDist - startDist < 1f)
                return 0f;

            Vector3 prevFwd = FlattenForward(course.SampleAtDistance(startDist).forward);
            float totalAngle = 0f;
            for (float d = startDist + CurveStepMeters; d < endDist; d += CurveStepMeters)
            {
                Vector3 nextFwd = FlattenForward(course.SampleAtDistance(d).forward);
                totalAngle += Vector3.SignedAngle(prevFwd, nextFwd, Vector3.up);
                prevFwd = nextFwd;
            }

            Vector3 endFwd = FlattenForward(course.SampleAtDistance(endDist).forward);
            totalAngle += Vector3.SignedAngle(prevFwd, endFwd, Vector3.up);
            return totalAngle;
        }

        private static Vector3 FlattenForward(Vector3 forward)
        {
            forward.y = 0f;
            return forward.sqrMagnitude > 1e-6f ? forward.normalized : Vector3.forward;
        }

        private void SetCurveWarning(int state)
        {
            if (state == _lastCurveState && _curveWarning != null &&
                ((state == 0 && _curveWarning.style.display == DisplayStyle.None) ||
                 (state != 0 && _curveWarning.style.display == DisplayStyle.Flex)))
            {
                return;
            }

            _lastCurveState = state;
            bool visible = state != 0;

            if (_curveWarningText != null && visible)
                _curveWarningText.text = state > 0 ? "SAĞ KESKİN VİRAJ" : "SOL KESKİN VİRAJ";

            if (_curveWarning != null)
            {
                _curveWarning.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
                _curveWarning.EnableInClassList("hud-hidden", !visible);
                _curveWarning.EnableInClassList("hud-curve-warning--right", state > 0);
                _curveWarning.EnableInClassList("hud-curve-warning--left", state < 0);
            }
        }

        private void UpdateTelemetry(float deltaTime)
        {
            ArcadeCarController car = gameState.Car;
            if (!car)
                return;

            float targetSpeed = Mathf.Abs(car.SpeedKmh);
            float maxRpm = car.Config ? Mathf.Max(1000f, car.Config.maxRpm) : 8000f;
            float targetRpmNorm = Mathf.Clamp01(car.EngineRpm / maxRpm);

            if (deltaTime <= 0f || Mathf.Abs(targetSpeed - _displayedSpeedKmh) > 45f)
                _displayedSpeedKmh = targetSpeed;
            else
                _displayedSpeedKmh = Mathf.Lerp(_displayedSpeedKmh, targetSpeed, 1f - Mathf.Exp(-14f * deltaTime));

            if (_displayedSpeedKmh < 0.5f && targetSpeed < 0.5f)
                _displayedSpeedKmh = 0f;

            if (deltaTime <= 0f)
                _displayedRpmNorm = targetRpmNorm;
            else
                _displayedRpmNorm = Mathf.Lerp(_displayedRpmNorm, targetRpmNorm, 1f - Mathf.Exp(-18f * deltaTime));

            ApplySpeedGearRpm(_displayedSpeedKmh, car.CurrentGear, _displayedRpmNorm);
            SetVisible(_headlightBadge, car.HeadlightsOn);
        }

        private void ApplySpeedGearRpm(float speedKmh, int gear, float rpmNorm)
        {
            int speedInt = Mathf.RoundToInt(Mathf.Abs(speedKmh));
            if (_speedValue != null && speedInt != _lastSpeedKmh)
            {
                _lastSpeedKmh = speedInt;
                _speedValue.text = speedInt.ToString();
            }

            if (_gearBadge != null && gear != _lastGear)
            {
                _lastGear = gear;
                if (gear < 0)
                {
                    _gearBadge.text = "R";
                    _gearBadge.AddToClassList("hud-gear-badge--reverse");
                }
                else if (gear == 0)
                {
                    _gearBadge.text = "N";
                    _gearBadge.RemoveFromClassList("hud-gear-badge--reverse");
                }
                else
                {
                    _gearBadge.text = $"D{gear}";
                    _gearBadge.RemoveFromClassList("hud-gear-badge--reverse");
                }
            }

            if (_rpmFill != null)
            {
                float clamped = Mathf.Clamp01(rpmNorm);
                if (Mathf.Abs(clamped - _lastRpmNorm) > 0.001f)
                {
                    _lastRpmNorm = clamped;
                    bool isRedline = clamped >= 0.88f;
                    _rpmFill.style.width = Length.Percent(clamped * 100f);
                    _rpmFill.style.backgroundColor = new StyleColor(EvaluateRpmColor(clamped));
                    _rpmFill.EnableInClassList("hud-rpm-fill--redline", isRedline);
                    _rpmFill.EnableInClassList("hud-rpm-fill--high", clamped >= 0.72f && !isRedline);
                    SetVisible(_rpmRedlineGlow, isRedline);
                    if (_gearBadge != null)
                        _gearBadge.EnableInClassList("hud-gear-badge--redline", isRedline);
                }
            }
        }

        private static Color EvaluateRpmColor(float rpmNorm)
        {
            if (rpmNorm <= 0.55f)
                return RpmLowColor;
            if (rpmNorm <= 0.80f)
                return Color.Lerp(RpmLowColor, RpmMidColor, Mathf.InverseLerp(0.55f, 0.80f, rpmNorm));
            return Color.Lerp(RpmMidColor, RpmHighColor, Mathf.InverseLerp(0.80f, 0.94f, rpmNorm));
        }

        private void UpdateGearFlash(float deltaTime)
        {
            if (!_gearFlashActive || _gearBadge == null)
                return;

            _gearFlashTimer -= deltaTime;
            if (_gearFlashTimer <= 0f)
            {
                ClearGearFlashVisual();
                return;
            }

            ApplyGearFlashVisual(Mathf.Clamp01(_gearFlashTimer / GearFlashDuration));
        }

        private void ApplyGearFlashVisual(float intensity)
        {
            if (_gearBadge == null)
                return;

            Color bg = Color.Lerp(new Color(0.110f, 0.145f, 0.188f, 1f), GearFlashBgColor, intensity);
            Color border = Color.Lerp(new Color(0.376f, 0.459f, 0.545f, 1f), GearFlashBorderColor, intensity);
            Color fg = Color.Lerp(new Color(0.957f, 0.965f, 0.973f, 1f), GearFlashTextColor, intensity);
            float scale = 1f + 0.14f * intensity;

            _gearBadge.style.backgroundColor = bg;
            _gearBadge.style.borderTopColor = border;
            _gearBadge.style.borderRightColor = border;
            _gearBadge.style.borderBottomColor = border;
            _gearBadge.style.borderLeftColor = border;
            _gearBadge.style.color = fg;
            _gearBadge.style.scale = new StyleScale(new Scale(new Vector3(scale, scale, 1f)));
        }

        private void ClearGearFlashVisual()
        {
            _gearFlashTimer = 0f;
            _gearFlashActive = false;
            if (_gearBadge == null)
                return;

            _gearBadge.style.backgroundColor = StyleKeyword.Null;
            _gearBadge.style.borderTopColor = StyleKeyword.Null;
            _gearBadge.style.borderRightColor = StyleKeyword.Null;
            _gearBadge.style.borderBottomColor = StyleKeyword.Null;
            _gearBadge.style.borderLeftColor = StyleKeyword.Null;
            _gearBadge.style.color = StyleKeyword.Null;
            _gearBadge.style.scale = StyleKeyword.Null;
        }

        private void ShowToast(string title, string subtitle, bool isWarning, float duration)
        {
            if (_toastContainer == null)
                return;

            if (_toastTitle != null)
                _toastTitle.text = title;
            if (_toastSubtitle != null)
                _toastSubtitle.text = subtitle;

            _toastContainer.EnableInClassList("hud-toast--warning", isWarning);
            if (_toastIcon != null)
                _toastIcon.EnableInClassList("hud-icon-toast--warning", isWarning);

            _toastContainer.RemoveFromClassList("hud-toast--hidden");
            _toastRemainingSeconds = duration;
        }

        private void UpdateToastTimer(float deltaTime)
        {
            if (_toastRemainingSeconds <= 0f || _toastContainer == null)
                return;

            _toastRemainingSeconds -= deltaTime;
            if (_toastRemainingSeconds <= 0f)
            {
                _toastRemainingSeconds = 0f;
                _toastContainer.AddToClassList("hud-toast--hidden");
            }
        }

        private void HideToastImmediate()
        {
            _toastRemainingSeconds = 0f;
            if (_toastContainer != null)
                _toastContainer.AddToClassList("hud-toast--hidden");
        }

        private static void SetVisible(VisualElement element, bool visible)
        {
            if (element == null)
                return;
            element.EnableInClassList("hud-hidden", !visible);
        }

        public static string FormatTime(float seconds)
        {
            float clamped = Mathf.Max(0f, seconds);
            int totalTenths = Mathf.FloorToInt(clamped * 10f);
            int tenths = totalTenths % 10;
            int totalSeconds = totalTenths / 10;
            int secs = totalSeconds % 60;
            int mins = totalSeconds / 60;
            return $"{mins:00}:{secs:00}.{tenths}";
        }

        public static string ZoneToTurkish(RouteZone zone)
        {
            switch (zone)
            {
                case RouteZone.Otoban:
                    return "Otoban";
                case RouteZone.Sehir:
                    return "Şehir";
                case RouteZone.Kopru:
                    return "Köprü";
                case RouteZone.Tunel:
                    return "Tünel";
                case RouteZone.DagEtegi:
                    return "Dağ Eteği";
                case RouteZone.VirajliDag:
                    return "Virajlı Dağ";
                case RouteZone.Zirve:
                    return "Zirve";
                default:
                    return "Otoban";
            }
        }
    }
}
