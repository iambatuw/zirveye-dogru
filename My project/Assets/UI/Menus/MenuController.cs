using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using ZirveyeDogru.Audio;
using ZirveyeDogru.Core;
using ZirveyeDogru.Vehicle;

namespace ZirveyeDogru.UI
{
    [RequireComponent(typeof(PanelRenderer))]
    public class MenuController : MonoBehaviour
    {
        private const float SpecValueMinWidth = 86f;
        private const float SpecBarTransitionMs = 180f;
        private const float EscapeDebounceSeconds = 0.12f;

        private const float MassRefMin = 1150f;
        private const float MassRefMax = 1500f;
        private const float TorqueRefMin = 450f;
        private const float TorqueRefMax = 820f;
        private const float TopSpeedRefMin = 220f;
        private const float TopSpeedRefMax = 330f;

        private enum SpecMetric
        {
            Mass,
            Torque,
            TopSpeed
        }

        [SerializeField] private GameStateManager gameState;
        [SerializeField] private ProceduralAudioSystem audioSystem;

        private PanelRenderer _panelRenderer;
        private int _uiVersion = -1;
        private GameStateManager _subscribedGameState;

        private VisualElement _mainScreen;
        private VisualElement _vehicleScreen;
        private VisualElement _settingsScreen;
        private VisualElement _pauseScreen;
        private VisualElement _finishScreen;

        // Main menu
        private Button _btnMainStart;
        private Button _btnMainVehicles;
        private Button _btnMainSettings;
        private Button _btnMainQuit;

        // Vehicle select
        private VisualElement _vehicleList;
        private Label _specMass;
        private VisualElement _specMassFill;
        private Label _specTorque;
        private VisualElement _specTorqueFill;
        private Label _specRpm;
        private Label _specDrivetrain;
        private Label _specTopSpeed;
        private VisualElement _specTopSpeedFill;
        private Label _specGrip;
        private VisualElement _specGripFill;
        private VisualElement _paintGrid;
        private Button _btnVehicleBack;
        private Button _btnVehicleDrive;
        private readonly List<Button> _vehicleCards = new List<Button>();
        private readonly List<int> _vehicleCardIndices = new List<int>();
        private readonly List<Button> _paintButtons = new List<Button>();
        private readonly List<VehicleConfig> _builtVehicleSnapshot = new List<VehicleConfig>();
        private readonly List<Color> _builtPaintSnapshot = new List<Color>();
        private VehicleConfig[] _builtVehiclesRef;
        private Color[] _builtPaintsRef;

        // Settings shell
        private Button _btnSettingsClose;
        private Button _btnSettingsReset;
        private Button _btnSettingsBack;
        private Button _tabGraphics;
        private Button _tabAudio;
        private Button _tabControls;
        private VisualElement _paneGraphics;
        private VisualElement _paneAudio;
        private VisualElement _paneControls;

        // Settings: Graphics (existing + optional performance controls)
        private Button _btnQualityLow;
        private Button _btnQualityMed;
        private Button _btnQualityHigh;
        private Slider _sliderDrawDistance;
        private Label _valDrawDistance;
        private Toggle _toggleMotionBlur;
        private Label _valMotionBlur;
        private Toggle _toggleFullscreen;
        private Label _valFullscreen;
        private Slider _sliderRenderScale;
        private Label _valRenderScale;
        private Slider _sliderTargetFps;
        private SliderInt _sliderTargetFpsInt;
        private Label _valTargetFps;
        private Button _btnFps30;
        private Button _btnFps60;
        private Button _btnFps120;
        private Button _btnFpsUnlimited;

        // Settings: Audio
        private Slider _sliderMasterVol;
        private Label _valMasterVol;
        private Slider _sliderMusicVol;
        private Label _valMusicVol;
        private Slider _sliderSfxVol;
        private Label _valSfxVol;

        // Settings: Controls (existing + optional dynamic FOV)
        private Slider _sliderSteerSens;
        private Label _valSteerSens;
        private Slider _sliderDeadzone;
        private Label _valDeadzone;
        private Toggle _toggleAutoHeadlights;
        private Label _valAutoHeadlights;
        private Toggle _toggleDynamicFov;
        private Label _valDynamicFov;

        // Pause
        private Label _pauseZoneText;
        private Button _btnPauseResume;
        private Button _btnPauseRestart;
        private Button _btnPauseVehicles;
        private Button _btnPauseSettings;
        private Button _btnPauseMenu;

        // Finish
        private Label _finishTime;
        private Label _finishDistance;
        private Label _finishAvgSpeed;
        private Label _finishCollisions;
        private Label _finishVehicle;
        private Button _btnFinishRetry;
        private Button _btnFinishVehicle;
        private Button _btnFinishMenu;

        private bool _settingsOpen;
        private bool _suppressSettingsCallbacks;
        private bool _handlingEscapeRedirect;
        private GameMode _settingsReturnMode = GameMode.MainMenu;
        private VisualElement _settingsReturnFocus;
        private bool _previewOverride;
        private float _lastEscapeTime = -10f;
        private int _lastEscapeFrame = -1;
        private int _lastModeChangeFrame = -1;
        private int _activeTabIndex;
        private int _lastSyncedVehicleIndex = -1;
        private Color _lastSyncedPaint = Color.clear;
        private bool _hasSyncedPaint;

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

            if (_panelRenderer)
                _panelRenderer.RegisterUIReloadCallback(OnUIReload);
        }

        private void OnDisable()
        {
            if (_panelRenderer)
                _panelRenderer.UnregisterUIReloadCallback(OnUIReload);

            UnbindButtons();
            UnsubscribeGameStateEvents();
        }

        private void Update()
        {
            if (Root == null)
                return;

            if (!_previewOverride)
            {
                Keyboard keyboard = Keyboard.current;
                Gamepad gamepad = Gamepad.current;
                bool escapePressed = keyboard != null && keyboard.escapeKey.wasPressedThisFrame;
                bool gamepadBackPressed = gamepad != null && gamepad.buttonEast.wasPressedThisFrame
                    && (_settingsOpen || (gameState && gameState.CurrentMode != GameMode.Playing));

                if (escapePressed || gamepadBackPressed)
                {
                    HandleEscape();
                }
            }

            if (gameState && IsScreenVisible(_vehicleScreen))
            {
                SyncVehicleAndPaintSelection();
            }
        }

        private void OnUIReload(PanelRenderer panelRenderer, VisualElement rootElement, int version)
        {
            if (version == _uiVersion && Root != null)
                return;

            UnbindButtons();
            _uiVersion = version;
            Root = rootElement;
            if (Root == null)
                return;

            Root.RegisterCallback<NavigationCancelEvent>(OnNavigationCancel);

            QueryElements();
            BindButtons();
            BuildDynamicVehicleAndPaintLists();
            SyncSettingsFromState();
            SetSettingsTab(_activeTabIndex, false);

            if (!_previewOverride)
            {
                GameMode currentMode = gameState ? gameState.CurrentMode : GameMode.MainMenu;
                ApplyScreenVisibility(currentMode, currentMode != GameMode.Playing);
            }
        }

        public void SetPreviewScreen(string screenKey)
        {
            _previewOverride = true;
            _settingsOpen = false;
            HideAllScreens();

            switch (screenKey)
            {
                case "MainMenu":
                    ShowScreen(_mainScreen);
                    break;
                case "VehicleSelect":
                    SyncVehicleAndPaintSelection(true);
                    UpdateVehicleSpecDisplay();
                    ShowScreen(_vehicleScreen);
                    break;
                case "SettingsGraphics":
                    _settingsOpen = true;
                    SyncSettingsFromState();
                    SetSettingsTab(0, false);
                    ShowScreen(_settingsScreen);
                    break;
                case "SettingsAudio":
                    _settingsOpen = true;
                    SyncSettingsFromState();
                    SetSettingsTab(1, false);
                    ShowScreen(_settingsScreen);
                    break;
                case "SettingsControls":
                    _settingsOpen = true;
                    SyncSettingsFromState();
                    SetSettingsTab(2, false);
                    ShowScreen(_settingsScreen);
                    break;
                case "Paused":
                    UpdatePauseMetadata();
                    ShowScreen(_pauseScreen);
                    break;
                case "Finished":
                    UpdateFinishStats();
                    ShowScreen(_finishScreen);
                    break;
            }
        }

        public void ClearPreviewOverride()
        {
            _previewOverride = false;
            _settingsOpen = false;
            GameMode mode = gameState ? gameState.CurrentMode : GameMode.MainMenu;
            ApplyScreenVisibility(mode, mode != GameMode.Playing);
        }

        private void ResolveReferences()
        {
            if (!gameState)
                gameState = FindAnyObjectByType<GameStateManager>();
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
            _subscribedGameState.OnRunFinished += HandleRunFinished;
        }

        private void UnsubscribeGameStateEvents()
        {
            if (!_subscribedGameState)
                return;

            _subscribedGameState.OnModeChanged -= HandleModeChanged;
            _subscribedGameState.OnRunFinished -= HandleRunFinished;
            _subscribedGameState = null;
        }

        private void HandleModeChanged(GameMode mode)
        {
            if (_previewOverride)
                return;

            if (_handlingEscapeRedirect)
            {
                _lastModeChangeFrame = Time.frameCount;
                _settingsOpen = false;
                ApplyScreenVisibility(mode, false);
                return;
            }

            // GameStateManager maps Escape/Start directly from Paused -> Playing; intercept when Settings is open so Escape returns to Pause.
            if (_settingsOpen && _settingsReturnMode == GameMode.Paused && mode == GameMode.Playing && IsPauseCancelInputThisFrame())
            {
                _lastEscapeFrame = Time.frameCount;
                _lastEscapeTime = Time.unscaledTime;
                _settingsOpen = false;
                VisualElement returnTarget = _settingsReturnFocus != null ? _settingsReturnFocus : _btnPauseSettings;
                _settingsReturnFocus = null;

                if (gameState)
                {
                    _handlingEscapeRedirect = true;
                    try
                    {
                        gameState.PauseGame();
                    }
                    finally
                    {
                        _handlingEscapeRedirect = false;
                    }
                }

                PlayClick();
                if (returnTarget != null)
                    FocusElement(returnTarget);
                else
                    FocusElement(GetPrimaryControlForMode(GameMode.Paused));
                return;
            }

            _lastModeChangeFrame = Time.frameCount;
            _settingsOpen = false;
            _settingsReturnFocus = null;
            ApplyScreenVisibility(mode, true);
        }

        private void HandleRunFinished()
        {
            if (_previewOverride)
                return;

            UpdateFinishStats();
        }

        private void ApplyScreenVisibility(GameMode mode, bool setFocus)
        {
            HideAllScreens();

            if (_settingsOpen)
            {
                SyncSettingsFromState();
                ShowScreen(_settingsScreen);
                if (setFocus)
                    FocusElement(FirstNonNull(GetActiveTabButton(), _btnSettingsBack, _btnSettingsClose));
                return;
            }

            switch (mode)
            {
                case GameMode.MainMenu:
                    ShowScreen(_mainScreen);
                    break;
                case GameMode.VehicleSelect:
                    SyncVehicleAndPaintSelection();
                    UpdateVehicleSpecDisplay();
                    ShowScreen(_vehicleScreen);
                    break;
                case GameMode.Paused:
                    UpdatePauseMetadata();
                    ShowScreen(_pauseScreen);
                    break;
                case GameMode.Finished:
                    UpdateFinishStats();
                    ShowScreen(_finishScreen);
                    break;
                case GameMode.Playing:
                    BlurCurrentFocus();
                    return;
            }

            if (setFocus)
                FocusElement(GetPrimaryControlForMode(mode));
        }

        private VisualElement GetPrimaryControlForMode(GameMode mode)
        {
            switch (mode)
            {
                case GameMode.MainMenu:
                    return FirstNonNull(_btnMainStart, _btnMainVehicles, _btnMainSettings, _btnMainQuit);
                case GameMode.VehicleSelect:
                    return FirstNonNull(_btnVehicleDrive, GetSelectedOrFirstVehicleCard(), _btnVehicleBack);
                case GameMode.Paused:
                    return FirstNonNull(_btnPauseResume, _btnPauseRestart, _btnPauseVehicles, _btnPauseSettings, _btnPauseMenu);
                case GameMode.Finished:
                    return FirstNonNull(_btnFinishRetry, _btnFinishVehicle, _btnFinishMenu);
                default:
                    return null;
            }
        }

        private VisualElement GetSelectedOrFirstVehicleCard()
        {
            int selectedIndex = gameState ? gameState.SelectedVehicleIndex : 0;
            for (int i = 0; i < _vehicleCards.Count && i < _vehicleCardIndices.Count; i++)
            {
                if (_vehicleCardIndices[i] == selectedIndex)
                    return _vehicleCards[i];
            }

            return _vehicleCards.Count > 0 ? _vehicleCards[0] : null;
        }

        private void HideAllScreens()
        {
            if (_mainScreen != null) _mainScreen.AddToClassList("menu-hidden");
            if (_vehicleScreen != null) _vehicleScreen.AddToClassList("menu-hidden");
            if (_settingsScreen != null) _settingsScreen.AddToClassList("menu-hidden");
            if (_pauseScreen != null) _pauseScreen.AddToClassList("menu-hidden");
            if (_finishScreen != null) _finishScreen.AddToClassList("menu-hidden");
        }

        private static void ShowScreen(VisualElement screen)
        {
            if (screen != null)
                screen.RemoveFromClassList("menu-hidden");
        }

        private static bool IsScreenVisible(VisualElement screen)
        {
            return screen != null && !screen.ClassListContains("menu-hidden");
        }

        private void BlurCurrentFocus()
        {
            if (Root?.focusController?.focusedElement is Focusable focused)
                focused.Blur();
        }

        private void QueryElements()
        {
            _mainScreen = Root.Q<VisualElement>("screen-main-menu");
            _vehicleScreen = Root.Q<VisualElement>("screen-vehicle-select");
            _settingsScreen = Root.Q<VisualElement>("screen-settings");
            _pauseScreen = Root.Q<VisualElement>("screen-pause");
            _finishScreen = Root.Q<VisualElement>("screen-finished");

            _btnMainStart = Root.Q<Button>("btn-main-start");
            _btnMainVehicles = Root.Q<Button>("btn-main-vehicles");
            _btnMainSettings = Root.Q<Button>("btn-main-settings");
            _btnMainQuit = Root.Q<Button>("btn-main-quit");

            _vehicleList = Root.Q<VisualElement>("vehicle-list");
            _specMass = Root.Q<Label>("spec-mass");
            _specTorque = Root.Q<Label>("spec-torque");
            _specRpm = Root.Q<Label>("spec-rpm");
            _specDrivetrain = Root.Q<Label>("spec-drivetrain");
            _specTopSpeed = Root.Q<Label>("spec-topspeed");
            _specGrip = Root.Q<Label>("spec-grip");
            _specGripFill = Root.Q<VisualElement>("spec-grip-fill");
            _paintGrid = Root.Q<VisualElement>("paint-grid");
            _btnVehicleBack = Root.Q<Button>("btn-vehicle-back");
            _btnVehicleDrive = Root.Q<Button>("btn-vehicle-drive");

            EnsureSpecNormalizationBars();

            _btnSettingsClose = Root.Q<Button>("btn-settings-close");
            _btnSettingsReset = Root.Q<Button>("btn-settings-reset");
            _btnSettingsBack = Root.Q<Button>("btn-settings-back");
            _tabGraphics = Root.Q<Button>("tab-graphics");
            _tabAudio = Root.Q<Button>("tab-audio");
            _tabControls = Root.Q<Button>("tab-controls");
            _paneGraphics = Root.Q<VisualElement>("pane-graphics");
            _paneAudio = Root.Q<VisualElement>("pane-audio");
            _paneControls = Root.Q<VisualElement>("pane-controls");

            _btnQualityLow = Root.Q<Button>("btn-quality-low");
            _btnQualityMed = Root.Q<Button>("btn-quality-med");
            _btnQualityHigh = Root.Q<Button>("btn-quality-high");
            _sliderDrawDistance = Root.Q<Slider>("slider-draw-distance");
            _valDrawDistance = Root.Q<Label>("val-draw-distance");
            _toggleMotionBlur = Root.Q<Toggle>("toggle-motion-blur");
            _valMotionBlur = Root.Q<Label>("val-motion-blur");
            _toggleFullscreen = Root.Q<Toggle>("toggle-fullscreen");
            _valFullscreen = Root.Q<Label>("val-fullscreen");

            // Optional performance controls (null-safe if absent from UXML)
            _sliderRenderScale = Root.Q<Slider>("slider-render-scale");
            _valRenderScale = Root.Q<Label>("val-render-scale");
            _sliderTargetFps = Root.Q<Slider>("slider-target-fps");
            _sliderTargetFpsInt = _sliderTargetFps == null ? Root.Q<SliderInt>("slider-target-fps") : null;
            _valTargetFps = Root.Q<Label>("val-target-fps");
            _btnFps30 = Root.Q<Button>("btn-fps-30");
            _btnFps60 = Root.Q<Button>("btn-fps-60");
            _btnFps120 = Root.Q<Button>("btn-fps-120");
            _btnFpsUnlimited = Root.Q<Button>("btn-fps-unlimited") ?? Root.Q<Button>("btn-fps-0");

            _sliderMasterVol = Root.Q<Slider>("slider-master-vol");
            _valMasterVol = Root.Q<Label>("val-master-vol");
            _sliderMusicVol = Root.Q<Slider>("slider-music-vol");
            _valMusicVol = Root.Q<Label>("val-music-vol");
            _sliderSfxVol = Root.Q<Slider>("slider-sfx-vol");
            _valSfxVol = Root.Q<Label>("val-sfx-vol");

            _sliderSteerSens = Root.Q<Slider>("slider-steer-sens");
            _valSteerSens = Root.Q<Label>("val-steer-sens");
            _sliderDeadzone = Root.Q<Slider>("slider-deadzone");
            _valDeadzone = Root.Q<Label>("val-deadzone");
            _toggleAutoHeadlights = Root.Q<Toggle>("toggle-auto-headlights");
            _valAutoHeadlights = Root.Q<Label>("val-auto-headlights");
            _toggleDynamicFov = Root.Q<Toggle>("toggle-dynamic-fov");
            _valDynamicFov = Root.Q<Label>("val-dynamic-fov");

            _pauseZoneText = Root.Q<Label>("pause-zone-text");
            _btnPauseResume = Root.Q<Button>("btn-pause-resume");
            _btnPauseRestart = Root.Q<Button>("btn-pause-restart");
            _btnPauseVehicles = Root.Q<Button>("btn-pause-vehicles");
            _btnPauseSettings = Root.Q<Button>("btn-pause-settings");
            _btnPauseMenu = Root.Q<Button>("btn-pause-menu");

            _finishTime = Root.Q<Label>("finish-time");
            _finishDistance = Root.Q<Label>("finish-distance");
            _finishAvgSpeed = Root.Q<Label>("finish-avgspeed");
            _finishCollisions = Root.Q<Label>("finish-collisions");
            _finishVehicle = Root.Q<Label>("finish-vehicle");
            _btnFinishRetry = Root.Q<Button>("btn-finish-retry");
            _btnFinishVehicle = Root.Q<Button>("btn-finish-vehicle");
            _btnFinishMenu = Root.Q<Button>("btn-finish-menu");
        }

        private void EnsureSpecNormalizationBars()
        {
            _specMassFill = MountSpecBar(_specMass, "spec-mass-fill", new Color(0.608f, 0.690f, 0.769f, 1f));
            _specTorqueFill = MountSpecBar(_specTorque, "spec-torque-fill", new Color(0.949f, 0.416f, 0.188f, 1f));
            _specTopSpeedFill = MountSpecBar(_specTopSpeed, "spec-topspeed-fill", new Color(1.000f, 0.522f, 0.278f, 1f));
            _specGripFill = MountSpecBar(_specGrip, "spec-grip-fill", new Color(0.298f, 0.769f, 0.604f, 1f));
        }

        private VisualElement MountSpecBar(Label valueLabel, string fillName, Color fillColor)
        {
            VisualElement existingFill = Root.Q<VisualElement>(fillName);
            if (existingFill != null)
            {
                StyleSpecBarFill(existingFill, fillColor);
                if (valueLabel != null)
                {
                    valueLabel.AddToClassList("spec-value--compact");
                    valueLabel.style.minWidth = SpecValueMinWidth;
                }
                return existingFill;
            }

            if (valueLabel == null)
                return null;

            valueLabel.AddToClassList("spec-value--compact");
            valueLabel.style.minWidth = SpecValueMinWidth;

            VisualElement parent = valueLabel.parent;
            if (parent == null)
                return null;

            if (parent.ClassListContains("grip-bar-wrap"))
            {
                VisualElement siblingFill = parent.Q<VisualElement>(fillName);
                if (siblingFill != null)
                {
                    StyleSpecBarFill(siblingFill, fillColor);
                    return siblingFill;
                }
            }

            int insertIndex = parent.IndexOf(valueLabel);
            var wrap = new VisualElement { pickingMode = PickingMode.Ignore };
            wrap.AddToClassList("grip-bar-wrap");

            var track = new VisualElement { pickingMode = PickingMode.Ignore };
            track.AddToClassList("grip-bar-track");

            var fill = new VisualElement { name = fillName, pickingMode = PickingMode.Ignore };
            fill.AddToClassList("grip-bar-fill");
            StyleSpecBarFill(fill, fillColor);

            track.Add(fill);
            parent.Remove(valueLabel);
            wrap.Add(track);
            wrap.Add(valueLabel);
            parent.Insert(Mathf.Clamp(insertIndex, 0, parent.childCount), wrap);

            return fill;
        }

        private static void StyleSpecBarFill(VisualElement fill, Color color)
        {
            fill.style.backgroundColor = color;
            fill.style.transitionProperty = new StyleList<StylePropertyName>(new List<StylePropertyName>
            {
                new StylePropertyName("width"),
                new StylePropertyName("background-color")
            });
            fill.style.transitionDuration = new StyleList<TimeValue>(new List<TimeValue>
            {
                new TimeValue(SpecBarTransitionMs, TimeUnit.Millisecond),
                new TimeValue(SpecBarTransitionMs, TimeUnit.Millisecond)
            });
            fill.style.transitionTimingFunction = new StyleList<EasingFunction>(new List<EasingFunction>
            {
                new EasingFunction(EasingMode.EaseOut),
                new EasingFunction(EasingMode.EaseOut)
            });
        }

        private void BindButtons()
        {
            if (_btnMainStart != null) _btnMainStart.clicked += OnMainStart;
            if (_btnMainVehicles != null) _btnMainVehicles.clicked += OnOpenVehicleSelect;
            if (_btnMainSettings != null) _btnMainSettings.clicked += OnOpenSettingsFromMain;
            if (_btnMainQuit != null) _btnMainQuit.clicked += OnQuit;

            if (_btnVehicleBack != null) _btnVehicleBack.clicked += OnVehicleBack;
            if (_btnVehicleDrive != null) _btnVehicleDrive.clicked += OnVehicleDrive;

            if (_btnSettingsClose != null) _btnSettingsClose.clicked += CloseSettings;
            if (_btnSettingsBack != null) _btnSettingsBack.clicked += CloseSettings;
            if (_btnSettingsReset != null) _btnSettingsReset.clicked += ResetSettingsToDefaults;
            if (_tabGraphics != null) _tabGraphics.clicked += OnTabGraphics;
            if (_tabAudio != null) _tabAudio.clicked += OnTabAudio;
            if (_tabControls != null) _tabControls.clicked += OnTabControls;

            if (_btnQualityLow != null) _btnQualityLow.clicked += OnQualityLow;
            if (_btnQualityMed != null) _btnQualityMed.clicked += OnQualityMed;
            if (_btnQualityHigh != null) _btnQualityHigh.clicked += OnQualityHigh;

            if (_sliderDrawDistance != null) _sliderDrawDistance.RegisterValueChangedCallback(OnDrawDistanceChanged);
            if (_toggleMotionBlur != null) _toggleMotionBlur.RegisterValueChangedCallback(OnMotionBlurChanged);
            if (_toggleFullscreen != null) _toggleFullscreen.RegisterValueChangedCallback(OnFullscreenChanged);
            if (_sliderRenderScale != null) _sliderRenderScale.RegisterValueChangedCallback(OnRenderScaleChanged);
            if (_sliderTargetFps != null) _sliderTargetFps.RegisterValueChangedCallback(OnTargetFpsSliderChanged);
            if (_sliderTargetFpsInt != null) _sliderTargetFpsInt.RegisterValueChangedCallback(OnTargetFpsSliderIntChanged);
            if (_btnFps30 != null) _btnFps30.clicked += OnFps30;
            if (_btnFps60 != null) _btnFps60.clicked += OnFps60;
            if (_btnFps120 != null) _btnFps120.clicked += OnFps120;
            if (_btnFpsUnlimited != null) _btnFpsUnlimited.clicked += OnFpsUnlimited;

            if (_sliderMasterVol != null) _sliderMasterVol.RegisterValueChangedCallback(OnMasterVolumeChanged);
            if (_sliderMusicVol != null) _sliderMusicVol.RegisterValueChangedCallback(OnMusicVolumeChanged);
            if (_sliderSfxVol != null) _sliderSfxVol.RegisterValueChangedCallback(OnSfxVolumeChanged);
            if (_sliderSteerSens != null) _sliderSteerSens.RegisterValueChangedCallback(OnSteerSensChanged);
            if (_sliderDeadzone != null) _sliderDeadzone.RegisterValueChangedCallback(OnDeadzoneChanged);
            if (_toggleAutoHeadlights != null) _toggleAutoHeadlights.RegisterValueChangedCallback(OnAutoHeadlightsChanged);
            if (_toggleDynamicFov != null) _toggleDynamicFov.RegisterValueChangedCallback(OnDynamicFovChanged);

            if (_btnPauseResume != null) _btnPauseResume.clicked += OnPauseResume;
            if (_btnPauseRestart != null) _btnPauseRestart.clicked += OnRestart;
            if (_btnPauseVehicles != null) _btnPauseVehicles.clicked += OnOpenVehicleSelect;
            if (_btnPauseSettings != null) _btnPauseSettings.clicked += OnOpenSettingsFromPause;
            if (_btnPauseMenu != null) _btnPauseMenu.clicked += OnReturnMainMenu;

            if (_btnFinishRetry != null) _btnFinishRetry.clicked += OnRestart;
            if (_btnFinishVehicle != null) _btnFinishVehicle.clicked += OnOpenVehicleSelect;
            if (_btnFinishMenu != null) _btnFinishMenu.clicked += OnReturnMainMenu;
        }

        private void UnbindButtons()
        {
            if (Root != null)
                Root.UnregisterCallback<NavigationCancelEvent>(OnNavigationCancel);

            if (_btnMainStart != null) _btnMainStart.clicked -= OnMainStart;
            if (_btnMainVehicles != null) _btnMainVehicles.clicked -= OnOpenVehicleSelect;
            if (_btnMainSettings != null) _btnMainSettings.clicked -= OnOpenSettingsFromMain;
            if (_btnMainQuit != null) _btnMainQuit.clicked -= OnQuit;

            if (_btnVehicleBack != null) _btnVehicleBack.clicked -= OnVehicleBack;
            if (_btnVehicleDrive != null) _btnVehicleDrive.clicked -= OnVehicleDrive;

            if (_btnSettingsClose != null) _btnSettingsClose.clicked -= CloseSettings;
            if (_btnSettingsBack != null) _btnSettingsBack.clicked -= CloseSettings;
            if (_btnSettingsReset != null) _btnSettingsReset.clicked -= ResetSettingsToDefaults;
            if (_tabGraphics != null) _tabGraphics.clicked -= OnTabGraphics;
            if (_tabAudio != null) _tabAudio.clicked -= OnTabAudio;
            if (_tabControls != null) _tabControls.clicked -= OnTabControls;

            if (_btnQualityLow != null) _btnQualityLow.clicked -= OnQualityLow;
            if (_btnQualityMed != null) _btnQualityMed.clicked -= OnQualityMed;
            if (_btnQualityHigh != null) _btnQualityHigh.clicked -= OnQualityHigh;

            if (_sliderDrawDistance != null) _sliderDrawDistance.UnregisterValueChangedCallback(OnDrawDistanceChanged);
            if (_toggleMotionBlur != null) _toggleMotionBlur.UnregisterValueChangedCallback(OnMotionBlurChanged);
            if (_toggleFullscreen != null) _toggleFullscreen.UnregisterValueChangedCallback(OnFullscreenChanged);
            if (_sliderRenderScale != null) _sliderRenderScale.UnregisterValueChangedCallback(OnRenderScaleChanged);
            if (_sliderTargetFps != null) _sliderTargetFps.UnregisterValueChangedCallback(OnTargetFpsSliderChanged);
            if (_sliderTargetFpsInt != null) _sliderTargetFpsInt.UnregisterValueChangedCallback(OnTargetFpsSliderIntChanged);
            if (_btnFps30 != null) _btnFps30.clicked -= OnFps30;
            if (_btnFps60 != null) _btnFps60.clicked -= OnFps60;
            if (_btnFps120 != null) _btnFps120.clicked -= OnFps120;
            if (_btnFpsUnlimited != null) _btnFpsUnlimited.clicked -= OnFpsUnlimited;

            if (_sliderMasterVol != null) _sliderMasterVol.UnregisterValueChangedCallback(OnMasterVolumeChanged);
            if (_sliderMusicVol != null) _sliderMusicVol.UnregisterValueChangedCallback(OnMusicVolumeChanged);
            if (_sliderSfxVol != null) _sliderSfxVol.UnregisterValueChangedCallback(OnSfxVolumeChanged);
            if (_sliderSteerSens != null) _sliderSteerSens.UnregisterValueChangedCallback(OnSteerSensChanged);
            if (_sliderDeadzone != null) _sliderDeadzone.UnregisterValueChangedCallback(OnDeadzoneChanged);
            if (_toggleAutoHeadlights != null) _toggleAutoHeadlights.UnregisterValueChangedCallback(OnAutoHeadlightsChanged);
            if (_toggleDynamicFov != null) _toggleDynamicFov.UnregisterValueChangedCallback(OnDynamicFovChanged);

            if (_btnPauseResume != null) _btnPauseResume.clicked -= OnPauseResume;
            if (_btnPauseRestart != null) _btnPauseRestart.clicked -= OnRestart;
            if (_btnPauseVehicles != null) _btnPauseVehicles.clicked -= OnOpenVehicleSelect;
            if (_btnPauseSettings != null) _btnPauseSettings.clicked -= OnOpenSettingsFromPause;
            if (_btnPauseMenu != null) _btnPauseMenu.clicked -= OnReturnMainMenu;

            if (_btnFinishRetry != null) _btnFinishRetry.clicked -= OnRestart;
            if (_btnFinishVehicle != null) _btnFinishVehicle.clicked -= OnOpenVehicleSelect;
            if (_btnFinishMenu != null) _btnFinishMenu.clicked -= OnReturnMainMenu;
        }

        private void OnNavigationCancel(NavigationCancelEvent evt)
        {
            if (!_previewOverride)
                HandleEscape();

            evt.StopPropagation();
        }

        private void HandleEscape()
        {
            if (_lastEscapeFrame == Time.frameCount || (Time.unscaledTime - _lastEscapeTime < EscapeDebounceSeconds))
                return;

            _lastEscapeFrame = Time.frameCount;
            _lastEscapeTime = Time.unscaledTime;

            if (_settingsOpen)
            {
                CloseSettings();
                return;
            }

            if (!gameState)
                return;

            switch (gameState.CurrentMode)
            {
                case GameMode.Playing:
                    if (_lastModeChangeFrame == Time.frameCount)
                        return;
                    PlayClick();
                    gameState.PauseGame();
                    break;
                case GameMode.Paused:
                    if (_lastModeChangeFrame == Time.frameCount)
                        return;
                    PlayClick();
                    gameState.ResumeGame();
                    break;
                case GameMode.VehicleSelect:
                    PlayClick();
                    gameState.OpenMainMenu();
                    break;
            }
        }

        private static bool IsPauseCancelInputThisFrame()
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard != null && keyboard.escapeKey.wasPressedThisFrame)
                return true;

            Gamepad gamepad = Gamepad.current;
            return gamepad != null && gamepad.startButton.wasPressedThisFrame;
        }

        private void OnMainStart()
        {
            PlaySelect();
            if (gameState)
                gameState.StartRace();
        }

        private void OnOpenVehicleSelect()
        {
            PlayClick();
            if (gameState)
                gameState.OpenVehicleSelect();
        }

        private void OnOpenSettingsFromMain()
        {
            _settingsReturnMode = GameMode.MainMenu;
            _settingsReturnFocus = _btnMainSettings;
            OpenSettings();
        }

        private void OnOpenSettingsFromPause()
        {
            _settingsReturnMode = GameMode.Paused;
            _settingsReturnFocus = _btnPauseSettings;
            OpenSettings();
        }

        private void OpenSettings()
        {
            PlayClick();
            if (gameState)
                _settingsReturnMode = gameState.CurrentMode;
            _settingsOpen = true;
            HideAllScreens();
            SyncSettingsFromState();
            SetSettingsTab(_activeTabIndex, false);
            ShowScreen(_settingsScreen);
            FocusElement(FirstNonNull(GetActiveTabButton(), _btnSettingsBack, _btnSettingsClose));
        }

        private void CloseSettings()
        {
            PlayClick();
            _settingsOpen = false;
            GameMode mode = gameState ? gameState.CurrentMode : GameMode.MainMenu;
            VisualElement returnTarget = _settingsReturnFocus;
            _settingsReturnFocus = null;

            bool canRestoreReturnFocus = returnTarget != null
                && ((mode == GameMode.Paused && returnTarget == _btnPauseSettings)
                    || (mode == GameMode.MainMenu && returnTarget == _btnMainSettings));

            ApplyScreenVisibility(mode, !canRestoreReturnFocus);
            if (canRestoreReturnFocus)
                FocusElement(returnTarget);
        }

        private void OnQuit()
        {
            PlayClick();
            if (gameState)
                gameState.QuitGame();
        }

        private void OnVehicleBack()
        {
            PlayClick();
            if (gameState)
                gameState.OpenMainMenu();
        }

        private void OnVehicleDrive()
        {
            PlaySelect();
            if (gameState)
                gameState.StartRace();
        }

        private void OnPauseResume()
        {
            PlayClick();
            if (gameState)
                gameState.ResumeGame();
        }

        private void OnRestart()
        {
            PlaySelect();
            if (gameState)
                gameState.RestartRace();
        }

        private void OnReturnMainMenu()
        {
            PlayClick();
            if (gameState)
                gameState.OpenMainMenu();
        }

        private void OnTabGraphics() => SetSettingsTab(0, true);
        private void OnTabAudio() => SetSettingsTab(1, true);
        private void OnTabControls() => SetSettingsTab(2, true);

        private void SetSettingsTab(int index, bool playSound)
        {
            _activeTabIndex = Mathf.Clamp(index, 0, 2);
            if (playSound)
                PlayClick();

            if (_tabGraphics != null) _tabGraphics.EnableInClassList("tab-btn--active", _activeTabIndex == 0);
            if (_tabAudio != null) _tabAudio.EnableInClassList("tab-btn--active", _activeTabIndex == 1);
            if (_tabControls != null) _tabControls.EnableInClassList("tab-btn--active", _activeTabIndex == 2);

            if (_paneGraphics != null) _paneGraphics.EnableInClassList("menu-hidden", _activeTabIndex != 0);
            if (_paneAudio != null) _paneAudio.EnableInClassList("menu-hidden", _activeTabIndex != 1);
            if (_paneControls != null) _paneControls.EnableInClassList("menu-hidden", _activeTabIndex != 2);
        }

        private VisualElement GetActiveTabButton()
        {
            switch (_activeTabIndex)
            {
                case 1: return _tabAudio;
                case 2: return _tabControls;
                default: return _tabGraphics;
            }
        }

        private void OnQualityLow() => SetQualityIndex(0);
        private void OnQualityMed() => SetQualityIndex(1);
        private void OnQualityHigh() => SetQualityIndex(2);

        private void SetQualityIndex(int idx)
        {
            PlaySelect();
            UpdateQualityButtons(idx);
            if (gameState && gameState.Settings != null)
            {
                gameState.Settings.qualityIndex = idx;
                gameState.ApplyAndSaveSettings();
            }
        }

        private void UpdateQualityButtons(int idx)
        {
            if (_btnQualityLow != null) _btnQualityLow.EnableInClassList("seg-btn--active", idx == 0);
            if (_btnQualityMed != null) _btnQualityMed.EnableInClassList("seg-btn--active", idx == 1);
            if (_btnQualityHigh != null) _btnQualityHigh.EnableInClassList("seg-btn--active", idx == 2);
        }

        private void OnDrawDistanceChanged(ChangeEvent<float> evt)
        {
            int meters = Mathf.RoundToInt(evt.newValue);
            if (_valDrawDistance != null)
                _valDrawDistance.text = $"{meters} m";

            if (_suppressSettingsCallbacks || !gameState || gameState.Settings == null)
                return;

            gameState.Settings.drawDistance = meters;
            gameState.ApplyAndSaveSettings();
        }

        private void OnMotionBlurChanged(ChangeEvent<bool> evt)
        {
            if (_valMotionBlur != null)
                _valMotionBlur.text = evt.newValue ? "Açık" : "Kapalı";

            if (_suppressSettingsCallbacks || !gameState || gameState.Settings == null)
                return;

            PlayClick();
            gameState.Settings.motionBlurEnabled = evt.newValue;
            gameState.ApplyAndSaveSettings();
        }

        private void OnFullscreenChanged(ChangeEvent<bool> evt)
        {
            if (_valFullscreen != null)
                _valFullscreen.text = evt.newValue ? "Açık" : "Kapalı";

            if (_suppressSettingsCallbacks || !gameState || gameState.Settings == null)
                return;

            PlayClick();
            gameState.Settings.fullscreen = evt.newValue;
            gameState.ApplyAndSaveSettings();
        }

        private void OnRenderScaleChanged(ChangeEvent<float> evt)
        {
            if (_valRenderScale != null)
                _valRenderScale.text = $"%{Mathf.RoundToInt(evt.newValue * 100f)}";

            if (_suppressSettingsCallbacks || !gameState || gameState.Settings == null)
                return;

            gameState.Settings.renderScale = evt.newValue;
            gameState.ApplyAndSaveSettings();
        }

        private void OnFps30() => SetTargetFps(30, true);
        private void OnFps60() => SetTargetFps(60, true);
        private void OnFps120() => SetTargetFps(120, true);
        private void OnFpsUnlimited() => SetTargetFps(0, true);

        private void OnTargetFpsSliderChanged(ChangeEvent<float> evt)
        {
            SetTargetFps(Mathf.RoundToInt(evt.newValue), false);
        }

        private void OnTargetFpsSliderIntChanged(ChangeEvent<int> evt)
        {
            SetTargetFps(evt.newValue, false);
        }

        private void SetTargetFps(int fps, bool fromButton)
        {
            int normalized = fps <= 0 ? 0 : fps;
            if (_valTargetFps != null)
                _valTargetFps.text = FormatTargetFps(normalized);

            UpdateFpsButtons(normalized);

            if (_suppressSettingsCallbacks || !gameState || gameState.Settings == null)
                return;

            if (fromButton)
            {
                PlaySelect();
                if (_sliderTargetFps != null)
                    _sliderTargetFps.SetValueWithoutNotify(normalized);
                if (_sliderTargetFpsInt != null)
                    _sliderTargetFpsInt.SetValueWithoutNotify(normalized);
            }

            gameState.Settings.targetFps = normalized;
            gameState.ApplyAndSaveSettings();
        }

        private void UpdateFpsButtons(int fps)
        {
            if (_btnFps30 != null) _btnFps30.EnableInClassList("seg-btn--active", fps == 30);
            if (_btnFps60 != null) _btnFps60.EnableInClassList("seg-btn--active", fps == 60);
            if (_btnFps120 != null) _btnFps120.EnableInClassList("seg-btn--active", fps == 120);
            if (_btnFpsUnlimited != null) _btnFpsUnlimited.EnableInClassList("seg-btn--active", fps <= 0);
        }

        private void OnMasterVolumeChanged(ChangeEvent<float> evt)
        {
            if (_valMasterVol != null)
                _valMasterVol.text = $"%{Mathf.RoundToInt(evt.newValue * 100f)}";

            if (_suppressSettingsCallbacks || !gameState || gameState.Settings == null)
                return;

            gameState.Settings.masterVolume = evt.newValue;
            ApplyVolumesLive();
            gameState.ApplyAndSaveSettings();
        }

        private void OnMusicVolumeChanged(ChangeEvent<float> evt)
        {
            if (_valMusicVol != null)
                _valMusicVol.text = $"%{Mathf.RoundToInt(evt.newValue * 100f)}";

            if (_suppressSettingsCallbacks || !gameState || gameState.Settings == null)
                return;

            gameState.Settings.musicVolume = evt.newValue;
            ApplyVolumesLive();
            gameState.ApplyAndSaveSettings();
        }

        private void OnSfxVolumeChanged(ChangeEvent<float> evt)
        {
            if (_valSfxVol != null)
                _valSfxVol.text = $"%{Mathf.RoundToInt(evt.newValue * 100f)}";

            if (_suppressSettingsCallbacks || !gameState || gameState.Settings == null)
                return;

            gameState.Settings.sfxVolume = evt.newValue;
            ApplyVolumesLive();
            gameState.ApplyAndSaveSettings();
        }

        private void OnSteerSensChanged(ChangeEvent<float> evt)
        {
            if (_valSteerSens != null)
                _valSteerSens.text = evt.newValue.ToString("0.00", CultureInfo.InvariantCulture);

            if (_suppressSettingsCallbacks || !gameState || gameState.Settings == null)
                return;

            gameState.Settings.steerSensitivity = evt.newValue;
            gameState.ApplyAndSaveSettings();
        }

        private void OnDeadzoneChanged(ChangeEvent<float> evt)
        {
            if (_valDeadzone != null)
                _valDeadzone.text = evt.newValue.ToString("0.00", CultureInfo.InvariantCulture);

            if (_suppressSettingsCallbacks || !gameState || gameState.Settings == null)
                return;

            gameState.Settings.gamepadDeadzone = evt.newValue;
            gameState.ApplyAndSaveSettings();
        }

        private void OnAutoHeadlightsChanged(ChangeEvent<bool> evt)
        {
            if (_valAutoHeadlights != null)
                _valAutoHeadlights.text = evt.newValue ? "Açık" : "Kapalı";

            if (_suppressSettingsCallbacks || !gameState || gameState.Settings == null)
                return;

            PlayClick();
            gameState.Settings.autoHeadlights = evt.newValue;
            gameState.ApplyAndSaveSettings();
        }

        private void OnDynamicFovChanged(ChangeEvent<bool> evt)
        {
            if (_valDynamicFov != null)
                _valDynamicFov.text = evt.newValue ? "Açık" : "Kapalı";

            if (_suppressSettingsCallbacks || !gameState || gameState.Settings == null)
                return;

            PlayClick();
            gameState.Settings.dynamicFovEnabled = evt.newValue;
            gameState.ApplyAndSaveSettings();
        }

        private void ResetSettingsToDefaults()
        {
            PlaySelect();
            if (!gameState || gameState.Settings == null)
                return;

            var defaults = new GameSettings();
            GameSettings s = gameState.Settings;
            s.qualityIndex = defaults.qualityIndex;
            s.drawDistance = defaults.drawDistance;
            s.motionBlurEnabled = defaults.motionBlurEnabled;
            s.fullscreen = defaults.fullscreen;
            s.renderScale = defaults.renderScale;
            s.targetFps = defaults.targetFps;
            s.dynamicFovEnabled = defaults.dynamicFovEnabled;
            s.masterVolume = defaults.masterVolume;
            s.musicVolume = defaults.musicVolume;
            s.sfxVolume = defaults.sfxVolume;
            s.steerSensitivity = defaults.steerSensitivity;
            s.gamepadDeadzone = defaults.gamepadDeadzone;
            s.autoHeadlights = defaults.autoHeadlights;

            SyncSettingsFromState();
            ApplyVolumesLive();
            gameState.ApplyAndSaveSettings();
        }

        private void ApplyVolumesLive()
        {
            if (audioSystem && gameState && gameState.Settings != null)
            {
                audioSystem.ApplyVolumes(
                    gameState.Settings.masterVolume,
                    gameState.Settings.musicVolume,
                    gameState.Settings.sfxVolume);
            }
        }

        private void SyncSettingsFromState()
        {
            _suppressSettingsCallbacks = true;
            try
            {
                GameSettings s = gameState ? gameState.Settings : null;
                int quality = s != null ? Mathf.Clamp(s.qualityIndex, 0, 2) : 2;
                float drawDist = s != null ? Mathf.Clamp(s.drawDistance, 250f, 1200f) : 600f;
                bool motionBlur = s == null || s.motionBlurEnabled;
                bool fullscreen = s == null || s.fullscreen;
                float renderScale = s != null ? s.renderScale : 1f;
                int targetFps = s != null ? (s.targetFps <= 0 ? 0 : s.targetFps) : 60;
                bool dynamicFov = s == null || s.dynamicFovEnabled;
                float master = s != null ? Mathf.Clamp01(s.masterVolume) : 0.85f;
                float music = s != null ? Mathf.Clamp01(s.musicVolume) : 0.65f;
                float sfx = s != null ? Mathf.Clamp01(s.sfxVolume) : 0.85f;
                float steer = s != null ? Mathf.Clamp(s.steerSensitivity, 0.5f, 1.8f) : 1.0f;
                float deadzone = s != null ? Mathf.Clamp(s.gamepadDeadzone, 0.02f, 0.35f) : 0.12f;
                bool autoLights = s == null || s.autoHeadlights;

                UpdateQualityButtons(quality);

                if (_sliderDrawDistance != null) _sliderDrawDistance.SetValueWithoutNotify(drawDist);
                if (_valDrawDistance != null) _valDrawDistance.text = $"{Mathf.RoundToInt(drawDist)} m";

                if (_toggleMotionBlur != null) _toggleMotionBlur.SetValueWithoutNotify(motionBlur);
                if (_valMotionBlur != null) _valMotionBlur.text = motionBlur ? "Açık" : "Kapalı";

                if (_toggleFullscreen != null) _toggleFullscreen.SetValueWithoutNotify(fullscreen);
                if (_valFullscreen != null) _valFullscreen.text = fullscreen ? "Açık" : "Kapalı";

                if (_sliderRenderScale != null)
                {
                    float minScale = _sliderRenderScale.highValue > _sliderRenderScale.lowValue ? _sliderRenderScale.lowValue : 0.5f;
                    float maxScale = _sliderRenderScale.highValue > _sliderRenderScale.lowValue ? _sliderRenderScale.highValue : 1.0f;
                    renderScale = Mathf.Clamp(renderScale, minScale, maxScale);
                    _sliderRenderScale.SetValueWithoutNotify(renderScale);
                }
                if (_valRenderScale != null) _valRenderScale.text = $"%{Mathf.RoundToInt(renderScale * 100f)}";

                if (_sliderTargetFps != null)
                {
                    float fpsValue = _sliderTargetFps.highValue > _sliderTargetFps.lowValue
                        ? Mathf.Clamp(targetFps, _sliderTargetFps.lowValue, _sliderTargetFps.highValue)
                        : targetFps;
                    _sliderTargetFps.SetValueWithoutNotify(fpsValue);
                }
                if (_sliderTargetFpsInt != null)
                {
                    int fpsValue = _sliderTargetFpsInt.highValue > _sliderTargetFpsInt.lowValue
                        ? Mathf.Clamp(targetFps, _sliderTargetFpsInt.lowValue, _sliderTargetFpsInt.highValue)
                        : targetFps;
                    _sliderTargetFpsInt.SetValueWithoutNotify(fpsValue);
                }
                if (_valTargetFps != null) _valTargetFps.text = FormatTargetFps(targetFps);
                UpdateFpsButtons(targetFps);

                if (_sliderMasterVol != null) _sliderMasterVol.SetValueWithoutNotify(master);
                if (_valMasterVol != null) _valMasterVol.text = $"%{Mathf.RoundToInt(master * 100f)}";

                if (_sliderMusicVol != null) _sliderMusicVol.SetValueWithoutNotify(music);
                if (_valMusicVol != null) _valMusicVol.text = $"%{Mathf.RoundToInt(music * 100f)}";

                if (_sliderSfxVol != null) _sliderSfxVol.SetValueWithoutNotify(sfx);
                if (_valSfxVol != null) _valSfxVol.text = $"%{Mathf.RoundToInt(sfx * 100f)}";

                if (_sliderSteerSens != null) _sliderSteerSens.SetValueWithoutNotify(steer);
                if (_valSteerSens != null) _valSteerSens.text = steer.ToString("0.00", CultureInfo.InvariantCulture);

                if (_sliderDeadzone != null) _sliderDeadzone.SetValueWithoutNotify(deadzone);
                if (_valDeadzone != null) _valDeadzone.text = deadzone.ToString("0.00", CultureInfo.InvariantCulture);

                if (_toggleAutoHeadlights != null) _toggleAutoHeadlights.SetValueWithoutNotify(autoLights);
                if (_valAutoHeadlights != null) _valAutoHeadlights.text = autoLights ? "Açık" : "Kapalı";

                if (_toggleDynamicFov != null) _toggleDynamicFov.SetValueWithoutNotify(dynamicFov);
                if (_valDynamicFov != null) _valDynamicFov.text = dynamicFov ? "Açık" : "Kapalı";
            }
            finally
            {
                _suppressSettingsCallbacks = false;
            }
        }

        private bool IsVehicleOrPaintCatalogChanged(VehicleConfig[] vehicles, Color[] presets)
        {
            if (_builtVehiclesRef != vehicles || _builtPaintsRef != presets)
                return true;

            int vLen = vehicles != null ? vehicles.Length : 0;
            if (_builtVehicleSnapshot.Count != vLen)
                return true;

            for (int i = 0; i < vLen; i++)
            {
                if (_builtVehicleSnapshot[i] != vehicles[i])
                    return true;
            }

            if (presets != null && presets.Length > 0)
            {
                if (_builtPaintSnapshot.Count != presets.Length)
                    return true;

                for (int i = 0; i < presets.Length; i++)
                {
                    if (!ColorsExact(_builtPaintSnapshot[i], presets[i]))
                        return true;
                }
            }
            else if (_builtPaintSnapshot.Count == 0)
            {
                return true;
            }

            return false;
        }

        private void SyncVehicleAndPaintSelection(bool forceRebuild = false)
        {
            VehicleConfig[] vehicles = gameState ? gameState.AvailableVehicles : null;
            Color[] presets = gameState ? gameState.PaintPresets : null;

            if (forceRebuild || IsVehicleOrPaintCatalogChanged(vehicles, presets))
            {
                BuildDynamicVehicleAndPaintLists();
                return;
            }

            int selectedIndex = gameState ? gameState.SelectedVehicleIndex : 0;
            Color activePaint = gameState ? gameState.SelectedPaintColor : Color.white;
            bool vehicleChanged = selectedIndex != _lastSyncedVehicleIndex;
            bool paintChanged = !_hasSyncedPaint || !ColorsExact(activePaint, _lastSyncedPaint);

            if (!vehicleChanged && !paintChanged)
                return;

            _lastSyncedVehicleIndex = selectedIndex;
            _lastSyncedPaint = activePaint;
            _hasSyncedPaint = true;

            ApplyVehicleCardSelectionHighlight(selectedIndex);
            ApplyPaintSelectionHighlight(activePaint);

            if (vehicleChanged)
                UpdateVehicleSpecDisplay();
        }

        private void BuildDynamicVehicleAndPaintLists()
        {
            VehicleConfig[] vehicles = gameState ? gameState.AvailableVehicles : null;
            Color[] presets = gameState ? gameState.PaintPresets : null;
            int selectedIndex = gameState ? gameState.SelectedVehicleIndex : 0;
            Color activeColor = gameState ? gameState.SelectedPaintColor : Color.white;

            _builtVehiclesRef = vehicles;
            _builtPaintsRef = presets;
            _builtVehicleSnapshot.Clear();
            _builtPaintSnapshot.Clear();

            if (vehicles != null)
            {
                for (int i = 0; i < vehicles.Length; i++)
                    _builtVehicleSnapshot.Add(vehicles[i]);
            }

            if (_vehicleList != null)
            {
                _vehicleList.Clear();
                _vehicleCards.Clear();
                _vehicleCardIndices.Clear();

                bool addedAny = false;
                if (vehicles != null && vehicles.Length > 0)
                {
                    for (int i = 0; i < vehicles.Length; i++)
                    {
                        VehicleConfig cfg = vehicles[i];
                        if (!cfg)
                            continue;

                        addedAny = true;
                        int capturedIndex = i;
                        var card = new Button(() => SelectVehicle(capturedIndex))
                        {
                            focusable = true
                        };
                        card.AddToClassList("vehicle-card");
                        card.EnableInClassList("vehicle-card--selected", i == selectedIndex);

                        var topRow = new VisualElement { pickingMode = PickingMode.Ignore };
                        topRow.AddToClassList("vehicle-card-top");

                        var nameLbl = new Label(cfg.displayName) { pickingMode = PickingMode.Ignore };
                        nameLbl.AddToClassList("vehicle-card-name");

                        var badgeRow = new VisualElement { pickingMode = PickingMode.Ignore };
                        badgeRow.AddToClassList("vehicle-card-badges");

                        var driveLbl = new Label(cfg.drivetrainLabel) { pickingMode = PickingMode.Ignore };
                        driveLbl.AddToClassList("vehicle-card-drive");

                        var checkIcon = new VisualElement { pickingMode = PickingMode.Ignore };
                        checkIcon.AddToClassList("vehicle-card-check");

                        badgeRow.Add(driveLbl);
                        badgeRow.Add(checkIcon);
                        topRow.Add(nameLbl);
                        topRow.Add(badgeRow);

                        var summaryLbl = new Label(cfg.summary) { pickingMode = PickingMode.Ignore };
                        summaryLbl.AddToClassList("vehicle-card-summary");

                        card.Add(topRow);
                        card.Add(summaryLbl);

                        _vehicleList.Add(card);
                        _vehicleCards.Add(card);
                        _vehicleCardIndices.Add(capturedIndex);
                    }
                }

                if (!addedAny)
                {
                    var emptyLabel = new Label("Henüz kayıtlı araç verisi bulunamadı.");
                    emptyLabel.AddToClassList("panel-subtitle");
                    _vehicleList.Add(emptyLabel);
                }
            }

            Color[] effectivePresets = (presets != null && presets.Length > 0)
                ? presets
                : new[]
                {
                    new Color(0.851f, 0.231f, 0.122f, 1f),
                    new Color(0.878f, 0.604f, 0.102f, 1f),
                    new Color(0.102f, 0.392f, 0.722f, 1f),
                    new Color(0.078f, 0.420f, 0.298f, 1f)
                };

            for (int i = 0; i < effectivePresets.Length; i++)
                _builtPaintSnapshot.Add(effectivePresets[i]);

            if (_paintGrid != null)
            {
                _paintGrid.Clear();
                _paintButtons.Clear();

                for (int i = 0; i < effectivePresets.Length; i++)
                {
                    int capturedIndex = i;
                    Color swatchColor = effectivePresets[i];

                    var btn = new Button(() => SelectPaint(capturedIndex))
                    {
                        focusable = true
                    };
                    btn.AddToClassList("paint-btn");
                    btn.EnableInClassList("paint-btn--selected", ColorsClose(swatchColor, activeColor));

                    var swatch = new VisualElement { pickingMode = PickingMode.Ignore };
                    swatch.AddToClassList("paint-swatch");
                    swatch.style.backgroundColor = swatchColor;

                    var check = new VisualElement { pickingMode = PickingMode.Ignore };
                    check.AddToClassList("paint-swatch-check");
                    float luminance = 0.2126f * swatchColor.r + 0.7152f * swatchColor.g + 0.0722f * swatchColor.b;
                    check.style.unityBackgroundImageTintColor = luminance > 0.55f
                        ? new Color(0.071f, 0.094f, 0.125f, 1f)
                        : new Color(0.957f, 0.965f, 0.973f, 1f);
                    swatch.Add(check);

                    var lbl = new Label(ResolvePaintName(swatchColor, i)) { pickingMode = PickingMode.Ignore };
                    lbl.AddToClassList("paint-btn-label");

                    btn.Add(swatch);
                    btn.Add(lbl);

                    _paintGrid.Add(btn);
                    _paintButtons.Add(btn);
                }
            }

            _lastSyncedVehicleIndex = selectedIndex;
            _lastSyncedPaint = activeColor;
            _hasSyncedPaint = true;

            ApplyVehicleCardSelectionHighlight(selectedIndex);
            ApplyPaintSelectionHighlight(activeColor);
            UpdateVehicleSpecDisplay();
        }

        private void SelectVehicle(int index)
        {
            PlaySelect();
            if (gameState)
            {
                gameState.SelectVehicle(index);
                SyncVehicleAndPaintSelection();
                return;
            }

            ApplyVehicleCardSelectionHighlight(index);
        }

        private void SelectPaint(int index)
        {
            PlayClick();
            if (gameState)
            {
                gameState.SelectPaint(index);
                SyncVehicleAndPaintSelection();
                return;
            }

            for (int i = 0; i < _paintButtons.Count; i++)
                _paintButtons[i].EnableInClassList("paint-btn--selected", i == index);
        }

        private void ApplyVehicleCardSelectionHighlight(int selectedIndex)
        {
            for (int i = 0; i < _vehicleCards.Count && i < _vehicleCardIndices.Count; i++)
                _vehicleCards[i].EnableInClassList("vehicle-card--selected", _vehicleCardIndices[i] == selectedIndex);
        }

        private void ApplyPaintSelectionHighlight(Color activeColor)
        {
            for (int i = 0; i < _paintButtons.Count && i < _builtPaintSnapshot.Count; i++)
                _paintButtons[i].EnableInClassList("paint-btn--selected", ColorsClose(_builtPaintSnapshot[i], activeColor));
        }

        private void UpdateVehicleSpecDisplay()
        {
            VehicleConfig cfg = gameState ? gameState.SelectedVehicle : null;
            if (!cfg)
                return;

            if (_specMass != null) _specMass.text = $"{Mathf.RoundToInt(cfg.massKg)} kg";
            if (_specTorque != null) _specTorque.text = $"{Mathf.RoundToInt(cfg.peakTorqueNm)} Nm";
            if (_specRpm != null) _specRpm.text = $"{Mathf.RoundToInt(cfg.maxRpm)} dev/dk";
            if (_specDrivetrain != null) _specDrivetrain.text = cfg.drivetrainLabel;
            if (_specTopSpeed != null) _specTopSpeed.text = $"{Mathf.RoundToInt(cfg.topSpeedKmh)} km/s";

            if (_specMassFill != null)
            {
                float massNorm = NormalizeMetric(cfg.massKg, MassRefMin, MassRefMax, SpecMetric.Mass);
                _specMassFill.style.width = Length.Percent(massNorm * 100f);
            }

            if (_specTorqueFill != null)
            {
                float torqueNorm = NormalizeMetric(cfg.peakTorqueNm, TorqueRefMin, TorqueRefMax, SpecMetric.Torque);
                _specTorqueFill.style.width = Length.Percent(torqueNorm * 100f);
            }

            if (_specTopSpeedFill != null)
            {
                float speedNorm = NormalizeMetric(cfg.topSpeedKmh, TopSpeedRefMin, TopSpeedRefMax, SpecMetric.TopSpeed);
                _specTopSpeedFill.style.width = Length.Percent(speedNorm * 100f);
            }

            float grip01 = Mathf.Clamp01(cfg.snowGripRetention);
            if (_specGrip != null) _specGrip.text = $"%{Mathf.RoundToInt(grip01 * 100f)}";
            if (_specGripFill != null)
            {
                _specGripFill.style.width = Length.Percent(grip01 * 100f);
                _specGripFill.style.backgroundColor = grip01 < 0.42f
                    ? new Color(0.941f, 0.761f, 0.227f, 1f)
                    : new Color(0.298f, 0.769f, 0.604f, 1f);
            }
        }

        private float NormalizeMetric(float value, float refMin, float refMax, SpecMetric metric)
        {
            float min = refMin;
            float max = refMax;

            VehicleConfig[] vehicles = gameState ? gameState.AvailableVehicles : null;
            if (vehicles != null)
            {
                for (int i = 0; i < vehicles.Length; i++)
                {
                    VehicleConfig v = vehicles[i];
                    if (!v)
                        continue;

                    float sample = ReadSpecMetric(v, metric);
                    if (sample < min) min = sample;
                    if (sample > max) max = sample;
                }
            }

            if (max <= min)
                return 0.5f;

            return Mathf.Clamp(Mathf.InverseLerp(min, max, value), 0.08f, 1f);
        }

        private static float ReadSpecMetric(VehicleConfig cfg, SpecMetric metric)
        {
            switch (metric)
            {
                case SpecMetric.Mass: return cfg.massKg;
                case SpecMetric.Torque: return cfg.peakTorqueNm;
                default: return cfg.topSpeedKmh;
            }
        }

        private void UpdatePauseMetadata()
        {
            if (_pauseZoneText != null && gameState)
                _pauseZoneText.text = $"Bölge: {HUDController.ZoneToTurkish(gameState.CurrentZone)}";
        }

        private void UpdateFinishStats()
        {
            if (!gameState)
                return;

            if (_finishTime != null)
                _finishTime.text = HUDController.FormatTime(gameState.ElapsedTime);

            float km = gameState.DistanceTraveled / 1000f;
            if (_finishDistance != null)
                _finishDistance.text = $"{km.ToString("0.00", CultureInfo.InvariantCulture)} km";

            if (_finishAvgSpeed != null)
                _finishAvgSpeed.text = $"{Mathf.RoundToInt(gameState.AverageSpeedKmh)} km/s";

            if (_finishCollisions != null)
                _finishCollisions.text = gameState.CollisionCount.ToString();

            if (_finishVehicle != null)
            {
                string carName = gameState.SelectedVehicle ? gameState.SelectedVehicle.displayName : "Bilinmiyor";
                _finishVehicle.text = carName;
            }
        }

        private void PlayClick()
        {
            if (audioSystem)
                audioSystem.PlayUiClick();
        }

        private void PlaySelect()
        {
            if (audioSystem)
                audioSystem.PlayUiSelect();
        }

        private static VisualElement FirstNonNull(params VisualElement[] candidates)
        {
            for (int i = 0; i < candidates.Length; i++)
            {
                if (candidates[i] != null)
                    return candidates[i];
            }
            return null;
        }

        private static void FocusElement(VisualElement element)
        {
            if (element == null || !element.focusable)
                return;

            element.schedule.Execute(() =>
            {
                if (element.panel == null)
                    return;

                VisualElement current = element;
                while (current != null)
                {
                    if (current.ClassListContains("menu-hidden"))
                        return;
                    current = current.parent;
                }

                element.Focus();
            });
        }

        private static string FormatTargetFps(int fps)
        {
            return fps <= 0 ? "Sınırsız" : $"{fps} FPS";
        }

        private static bool ColorsExact(Color a, Color b)
        {
            float dr = a.r - b.r;
            float dg = a.g - b.g;
            float db = a.b - b.b;
            return (dr * dr + dg * dg + db * db) < 0.000001f;
        }

        private static bool ColorsClose(Color a, Color b)
        {
            float dr = a.r - b.r;
            float dg = a.g - b.g;
            float db = a.b - b.b;
            return (dr * dr + dg * dg + db * db) < 0.008f;
        }

        private static string ResolvePaintName(Color color, int index)
        {
            Color kizilApex = new Color(0.851f, 0.231f, 0.122f);
            Color gunesOkra = new Color(0.878f, 0.604f, 0.102f);
            Color egeKobalt = new Color(0.102f, 0.392f, 0.722f);
            Color camZumrut = new Color(0.078f, 0.420f, 0.298f);

            if (ColorsClose(color, kizilApex)) return "Kızıl Apex";
            if (ColorsClose(color, gunesOkra)) return "Güneş Okra";
            if (ColorsClose(color, egeKobalt)) return "Ege Kobalt";
            if (ColorsClose(color, camZumrut)) return "Çam Zümrüt";
            return $"Boya {index + 1}";
        }
    }
}
