using System;
using System.Reflection;
using UnityEngine;
using UnityEngine.InputSystem;
using ZirveyeDogru.Vehicle;

namespace ZirveyeDogru.Core
{
    public enum GameMode
    {
        MainMenu,
        VehicleSelect,
        Playing,
        Paused,
        Finished
    }

    public class GameStateManager : MonoBehaviour
    {
        private const float StartDistance = 18f;
        private const float SpawnHeightOffset = 0.72f;
        private const float UpsideDownDotThreshold = 0.25f;
        private const float UpsideDownRespawnDelay = 2.0f;
        private const float FallRespawnOffset = 12f;

        private static readonly Color[] DefaultPaintPresets =
        {
            new Color(0.851f, 0.231f, 0.122f, 1f),
            new Color(0.878f, 0.604f, 0.102f, 1f),
            new Color(0.102f, 0.392f, 0.722f, 1f),
            new Color(0.078f, 0.420f, 0.298f, 1f)
        };

        [SerializeField] private CourseSpline course;
        [SerializeField] private ArcadeCarController car;
        [SerializeField] private ChaseCameraController cameraRig;
        [SerializeField] private VehicleConfig[] availableVehicles;
        [SerializeField] private Transform menuCameraAnchor;
        [SerializeField] private Transform showroomAnchor;
        [SerializeField] private ShowroomTurntable showroomTurntable;

        private GameSettings _settings;
        private InputActionMap _menuMap;
        private InputAction _pauseAction;

        private GameMode _currentMode = GameMode.MainMenu;
        private CourseSample _currentRoadSample;
        private RouteZone _currentZone = RouteZone.Otoban;
        private int _nextCheckpointIndex;
        private float _lastHintDistance = -1f;
        private float _maxProgressDistance;
        private int _selectedVehicleIndex;
        private Color _selectedPaintColor = new Color(0.851f, 0.231f, 0.122f, 1f);
        private Vector3 _spawnPosition;
        private Quaternion _spawnRotation = Quaternion.identity;
        private float _upsideDownTimer;

        private ChaseCameraController _cachedReflectionRig;
        private MethodInfo _setDynamicFovMethod;
        private PropertyInfo _dynamicFovProperty;
        private FieldInfo _baseFovField;
        private FieldInfo _maxSpeedFovField;
        private float _cachedMaxSpeedFov;
        private bool _hasCachedMaxSpeedFov;

        public GameMode CurrentMode => _currentMode;
        public CourseSpline Course => course;
        public ArcadeCarController Car => car;
        public GameSettings Settings => _settings;
        public float ElapsedTime { get; private set; }
        public float DistanceTraveled { get; private set; }
        public float RouteProgress01 { get; private set; }
        public float RemainingDistanceMeters => course != null ? Mathf.Max(0f, course.TotalLength - DistanceTraveled) : 0f;
        public float CurrentAltitudeMeters => Mathf.Lerp(120f, 1850f, Mathf.Clamp01(CurrentRoadSample.position.y / Mathf.Max(1f, course != null ? course.SummitPosition.y : 185f)));
        public float AverageSpeedKmh => ElapsedTime > 0.1f ? (DistanceTraveled / ElapsedTime) * 3.6f : 0f;
        public int CollisionCount => car != null ? car.CollisionCount : 0;
        public int CheckpointsPassed { get; private set; }
        public int TotalCheckpoints { get; private set; }
        public RouteZone CurrentZone => _currentZone;
        public CourseSample CurrentRoadSample => _currentRoadSample;
        public int SelectedVehicleIndex => _selectedVehicleIndex;
        public Color SelectedPaintColor => _selectedPaintColor;
        public VehicleConfig[] AvailableVehicles => availableVehicles;
        public Color[] PaintPresets => DefaultPaintPresets;

        public VehicleConfig SelectedVehicle
        {
            get
            {
                if (availableVehicles == null || availableVehicles.Length == 0)
                {
                    return null;
                }
                int idx = Mathf.Clamp(_selectedVehicleIndex, 0, availableVehicles.Length - 1);
                return availableVehicles[idx];
            }
        }

        public event Action<GameMode> OnModeChanged;
        public event Action<int, string> OnCheckpointReached;
        public event Action OnRunFinished;
        public event Action<RouteZone> OnZoneChanged;

        private void Awake()
        {
            _settings = GameSettings.Load();
            _settings.Apply();

            if (course == null)
            {
                course = FindAnyObjectByType<CourseSpline>();
            }
            if (car == null)
            {
                car = FindAnyObjectByType<ArcadeCarController>();
            }
            if (cameraRig == null)
            {
                cameraRig = FindAnyObjectByType<ChaseCameraController>();
            }
            if (showroomTurntable == null)
            {
                showroomTurntable = FindAnyObjectByType<ShowroomTurntable>();
            }

            if (course != null)
            {
                course.RebuildCourse();
                RefreshSpawnPose();
                CourseSample startSample = course.SampleAtDistance(StartDistance);
                _currentRoadSample = startSample;
                _currentZone = startSample.zone;
                TotalCheckpoints = Mathf.Max(1, course.Checkpoints.Count - 1);
            }

            if (availableVehicles != null && availableVehicles.Length > 0 && availableVehicles[0] != null)
            {
                _selectedPaintColor = availableVehicles[0].defaultPaintColor;
            }

            SetupMenuInput();
        }

        private void Start()
        {
            ApplyCarSelection();
            ApplySettingsToScene();
            OpenMainMenu();
        }

        private void OnEnable()
        {
            _menuMap?.Enable();
        }

        private void OnDisable()
        {
            _menuMap?.Disable();
        }

        private void OnDestroy()
        {
            if (_pauseAction != null)
            {
                _pauseAction.performed -= HandlePausePerformed;
            }
            _menuMap?.Dispose();
        }

        private void SetupMenuInput()
        {
            _menuMap = new InputActionMap("Menu");
            _pauseAction = _menuMap.AddAction("Pause", InputActionType.Button);
            _pauseAction.AddBinding("<Keyboard>/escape");
            _pauseAction.AddBinding("<Gamepad>/start");
            _pauseAction.performed += HandlePausePerformed;
        }

        private void HandlePausePerformed(InputAction.CallbackContext _)
        {
            if (_currentMode == GameMode.Playing)
            {
                PauseGame();
            }
            else if (_currentMode == GameMode.Paused)
            {
                ResumeGame();
            }
        }

        private void Update()
        {
            if (_currentMode != GameMode.Playing || car == null || course == null)
            {
                return;
            }

            ElapsedTime += Time.deltaTime;
            Vector3 carPos = car.transform.position;

            CourseSample sample = course.ProjectWorldPoint(carPos, _lastHintDistance);
            _lastHintDistance = sample.distance;
            _currentRoadSample = sample;

            if (sample.distance > _maxProgressDistance)
            {
                _maxProgressDistance = sample.distance;
            }
            DistanceTraveled = Mathf.Max(0f, _maxProgressDistance - StartDistance);

            float finishDist = Mathf.Max(1f, course.FinishDistance - StartDistance);
            RouteProgress01 = Mathf.Clamp01(DistanceTraveled / finishDist);

            if (sample.zone != _currentZone)
            {
                _currentZone = sample.zone;
                OnZoneChanged?.Invoke(_currentZone);
            }

            CheckCheckpointProgress(sample.distance, carPos);

            if (Vector3.Dot(car.transform.up, Vector3.up) < UpsideDownDotThreshold)
            {
                _upsideDownTimer += Time.deltaTime;
            }
            else
            {
                _upsideDownTimer = 0f;
            }

            if (_upsideDownTimer > UpsideDownRespawnDelay || carPos.y < sample.position.y - FallRespawnOffset)
            {
                RespawnCarAtSample(sample);
            }
        }

        private void CheckCheckpointProgress(float currentDistance, Vector3 carPos)
        {
            var checkpoints = course.Checkpoints;
            int intermediateCount = Mathf.Max(0, checkpoints.Count - 1);

            while (_nextCheckpointIndex < intermediateCount)
            {
                CheckpointDef cp = checkpoints[_nextCheckpointIndex];
                if (currentDistance >= cp.distance - 2.5f)
                {
                    int reachedIdx = _nextCheckpointIndex;
                    _nextCheckpointIndex++;
                    CheckpointsPassed = Mathf.Min(_nextCheckpointIndex, TotalCheckpoints);
                    OnCheckpointReached?.Invoke(reachedIdx, cp.label);
                }
                else
                {
                    break;
                }
            }

            float summitDist = Vector3.Distance(carPos, course.SummitPosition);
            if (ElapsedTime > 0.5f && (summitDist <= 18f || RouteProgress01 >= 0.992f))
            {
                FinishRun();
            }
        }

        private void FinishRun()
        {
            if (_currentMode == GameMode.Finished)
            {
                return;
            }

            CheckpointsPassed = TotalCheckpoints;
            RouteProgress01 = 1f;
            if (course != null && course.Checkpoints.Count > 0)
            {
                int finishIdx = course.Checkpoints.Count - 1;
                OnCheckpointReached?.Invoke(finishIdx, course.Checkpoints[finishIdx].label);
            }

            SetMode(GameMode.Finished);
            OnRunFinished?.Invoke();
        }

        public void StartRace()
        {
            RefreshSpawnPose();
            ResetRaceState();
            ApplySettingsToScene();
            ApplyCarSelection();
            if (car != null)
            {
                car.TeleportTo(_spawnPosition, _spawnRotation);
                car.ResetRunStats();
            }
            if (showroomTurntable != null)
            {
                showroomTurntable.SetActive(false);
            }
            if (cameraRig != null)
            {
                cameraRig.SetShowroomMode(false, null, 6.2f, 2.45f, 0f);
                cameraRig.SetCameraMode(CameraViewMode.Chase);
                cameraRig.SnapToTarget();
            }
            SetMode(GameMode.Playing);
        }

        public void RestartRace()
        {
            StartRace();
        }

        public void PauseGame()
        {
            if (_currentMode == GameMode.Playing)
            {
                SetMode(GameMode.Paused);
            }
        }

        public void ResumeGame()
        {
            if (_currentMode == GameMode.Paused)
            {
                SetMode(GameMode.Playing);
            }
        }

        public void OpenVehicleSelect()
        {
            _upsideDownTimer = 0f;
            RefreshSpawnPose();
            if (showroomTurntable != null)
            {
                showroomTurntable.ResetAngle();
                showroomTurntable.SetActive(true);
            }
            PositionCarForShowroom();
            if (cameraRig != null && (car != null || showroomAnchor != null))
            {
                Transform orbitTarget = showroomAnchor != null ? showroomAnchor : car.transform;
                cameraRig.SetShowroomMode(true, orbitTarget, 6.6f, 1.75f, 148f);
                cameraRig.SetShowroomOrbitSpeed(8f);
            }
            SetMode(GameMode.VehicleSelect);
        }

        public void OpenMainMenu()
        {
            Time.timeScale = 1f;
            _upsideDownTimer = 0f;
            RefreshSpawnPose();
            if (car != null)
            {
                car.TeleportTo(_spawnPosition, _spawnRotation);
                ApplyCarSelection();
            }
            if (showroomTurntable != null)
            {
                showroomTurntable.SetActive(false);
            }
            if (cameraRig != null)
            {
                if (menuCameraAnchor != null)
                {
                    cameraRig.SetAnchorOverride(menuCameraAnchor, 50f);
                }
                else if (car != null)
                {
                    cameraRig.SetShowroomMode(true, car.transform, 7.6f, 2.15f, 206f);
                    cameraRig.SetShowroomOrbitSpeed(2.5f);
                }
            }
            SetMode(GameMode.MainMenu);
        }

        public void SelectVehicle(int index)
        {
            if (availableVehicles == null || availableVehicles.Length == 0)
            {
                return;
            }
            _selectedVehicleIndex = Mathf.Clamp(index, 0, availableVehicles.Length - 1);
            VehicleConfig cfg = SelectedVehicle;
            if (cfg != null)
            {
                _selectedPaintColor = cfg.defaultPaintColor;
            }
            ApplyCarSelection();
        }

        public void SelectPaint(int paintIndex)
        {
            if (DefaultPaintPresets.Length == 0)
            {
                return;
            }
            int idx = Mathf.Clamp(paintIndex, 0, DefaultPaintPresets.Length - 1);
            SelectPaintColor(DefaultPaintPresets[idx]);
        }

        public void SelectPaintColor(Color color)
        {
            _selectedPaintColor = color;
            if (car != null)
            {
                car.SetPaintColor(_selectedPaintColor);
            }
        }

        public void QuitGame()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        public void ForceFinishForTest()
        {
            FinishRun();
        }

        public void ApplyAndSaveSettings()
        {
            if (_settings == null)
            {
                _settings = GameSettings.Load();
            }
            _settings.Apply();
            _settings.Save();
            ApplySettingsToScene();
        }

        private void ApplySettingsToScene()
        {
            if (_settings == null)
            {
                return;
            }
            if (cameraRig != null)
            {
                cameraRig.ApplyDrawDistance(_settings.drawDistance);
                ApplyDynamicFovSetting(cameraRig, _settings.dynamicFovEnabled);
            }
            if (car != null)
            {
                car.ApplyInputSettings(_settings.steerSensitivity, _settings.gamepadDeadzone, _settings.autoHeadlights);
            }
        }

        private void ApplyDynamicFovSetting(ChaseCameraController rig, bool enabled)
        {
            if (rig != _cachedReflectionRig)
            {
                _cachedReflectionRig = rig;
                _hasCachedMaxSpeedFov = false;
                Type rigType = rig.GetType();
                _setDynamicFovMethod = rigType.GetMethod(
                    "SetDynamicFovEnabled",
                    BindingFlags.Instance | BindingFlags.Public,
                    null,
                    new[] { typeof(bool) },
                    null);
                _dynamicFovProperty = _setDynamicFovMethod == null
                    ? rigType.GetProperty("DynamicFovEnabled", BindingFlags.Instance | BindingFlags.Public)
                    : null;
                if (_setDynamicFovMethod == null && (_dynamicFovProperty == null || !_dynamicFovProperty.CanWrite || _dynamicFovProperty.PropertyType != typeof(bool)))
                {
                    _dynamicFovProperty = null;
                    _baseFovField = rigType.GetField("baseFov", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    _maxSpeedFovField = rigType.GetField("maxSpeedFov", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                }
                else
                {
                    _baseFovField = null;
                    _maxSpeedFovField = null;
                }
            }

            if (_setDynamicFovMethod != null)
            {
                _setDynamicFovMethod.Invoke(rig, new object[] { enabled });
            }
            else if (_dynamicFovProperty != null)
            {
                _dynamicFovProperty.SetValue(rig, enabled);
            }
            else if (_baseFovField != null && _maxSpeedFovField != null)
            {
                if (!_hasCachedMaxSpeedFov)
                {
                    _cachedMaxSpeedFov = (float)_maxSpeedFovField.GetValue(rig);
                    _hasCachedMaxSpeedFov = true;
                }
                float baseFov = (float)_baseFovField.GetValue(rig);
                _maxSpeedFovField.SetValue(rig, enabled ? _cachedMaxSpeedFov : baseFov);
            }
        }

        private void RefreshSpawnPose()
        {
            if (course == null)
            {
                return;
            }
            CourseSample startSample = course.SampleAtDistance(StartDistance);
            _spawnPosition = startSample.position + startSample.up * SpawnHeightOffset;
            Vector3 flatFwd = Vector3.ProjectOnPlane(startSample.forward, Vector3.up);
            if (flatFwd.sqrMagnitude < 1e-4f)
            {
                flatFwd = Vector3.forward;
            }
            _spawnRotation = Quaternion.LookRotation(flatFwd.normalized, Vector3.up);
        }

        private void RespawnCarAtSample(CourseSample sample)
        {
            _upsideDownTimer = 0f;
            if (car == null)
            {
                return;
            }
            Vector3 flatFwd = Vector3.ProjectOnPlane(sample.forward, Vector3.up);
            if (flatFwd.sqrMagnitude < 1e-4f)
            {
                flatFwd = Vector3.forward;
            }
            car.TeleportTo(sample.position + sample.up * SpawnHeightOffset, Quaternion.LookRotation(flatFwd.normalized, Vector3.up));
            if (cameraRig != null)
            {
                cameraRig.SnapToTarget();
            }
        }

        private void ApplyCarSelection()
        {
            if (car == null)
            {
                return;
            }
            VehicleConfig cfg = SelectedVehicle;
            if (cfg != null)
            {
                car.ApplyConfig(cfg, _selectedPaintColor);
            }
            else
            {
                car.SetPaintColor(_selectedPaintColor);
            }
        }

        private void PositionCarForShowroom()
        {
            if (car == null)
            {
                return;
            }
            if (showroomAnchor != null)
            {
                car.TeleportTo(showroomAnchor.position, showroomAnchor.rotation);
            }
            else
            {
                car.TeleportTo(_spawnPosition, _spawnRotation);
            }
        }

        private void ResetRaceState()
        {
            ElapsedTime = 0f;
            DistanceTraveled = 0f;
            RouteProgress01 = 0f;
            CheckpointsPassed = 0;
            _nextCheckpointIndex = 0;
            _lastHintDistance = -1f;
            _maxProgressDistance = StartDistance;
            _upsideDownTimer = 0f;

            if (course != null && course.Samples.Count > 0)
            {
                _currentRoadSample = course.SampleAtDistance(StartDistance);
                RouteZone newZone = _currentRoadSample.zone;
                if (newZone != _currentZone)
                {
                    _currentZone = newZone;
                    OnZoneChanged?.Invoke(_currentZone);
                }
            }
        }

        private void SetMode(GameMode nextMode)
        {
            _currentMode = nextMode;
            Time.timeScale = nextMode == GameMode.Paused ? 0f : 1f;

            if (car != null)
            {
                car.EnableInput(nextMode == GameMode.Playing);
            }

            OnModeChanged?.Invoke(nextMode);
        }
    }
}
