using System;
using UnityEngine;
using UnityEngine.InputSystem;
using ZirveyeDogru.Core;

namespace ZirveyeDogru.Vehicle
{
    [RequireComponent(typeof(Rigidbody))]
    public class ArcadeCarController : MonoBehaviour
    {
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int LegacyColorId = Shader.PropertyToID("_Color");
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        [SerializeField] private VehicleConfig defaultConfig;
        [SerializeField] private WheelCollider frontLeftCollider;
        [SerializeField] private WheelCollider frontRightCollider;
        [SerializeField] private WheelCollider rearLeftCollider;
        [SerializeField] private WheelCollider rearRightCollider;

        [SerializeField] private Transform frontLeftMesh;
        [SerializeField] private Transform frontRightMesh;
        [SerializeField] private Transform rearLeftMesh;
        [SerializeField] private Transform rearRightMesh;

        [SerializeField] private Transform centerOfMassOffset;
        [SerializeField] private Renderer[] bodyPaintRenderers;
        [SerializeField] private Renderer[] brakeLightRenderers;
        [SerializeField] private Renderer[] headlightRenderers;
        [SerializeField] private Light[] headlightBeams;
        [SerializeField] private GameObject[] aeroVariantObjects;

        [SerializeField] private float frontAntiRollStiffness = 9800f;
        [SerializeField] private float rearAntiRollStiffness = 8800f;
        [SerializeField] private float yawStabilityGain = 1.15f;

        private const float DrivetrainGain = 0.74f;
        private const float ReverseEngageSpeedMs = 1.5f / 3.6f; // ~1.5 km/h

        private Rigidbody _rb;
        private WheelCollider[] _allWheels;
        private VehicleConfig _config;
        private Color _currentPaintColor = new Color(0.85f, 0.23f, 0.12f, 1f);
        private MaterialPropertyBlock _mpb;

        private InputActionMap _drivingMap;
        private InputAction _throttleAction;
        private InputAction _brakeAction;
        private InputAction _steerAction;
        private InputAction _handbrakeAction;
        private InputAction _resetAction;
        private InputAction _cameraAction;
        private InputAction _headlightAction;

        private bool _externalInputActive;
        private float _extThrottle;
        private float _extBrake;
        private float _extSteer;
        private bool _extHandbrake;

        private float _rawThrottle;
        private float _rawBrake;
        private float _rawSteer;
        private bool _handbrakeHeld;
        private float _smoothedSteer;
        private float _currentRearGripScale = 1.06f;
        private float _tractionScale = 1f;
        private float _cachedWheelbase = 2.65f;

        private float _steerSensitivity = 1f;
        private float _gamepadDeadzone = 0.12f;
        private bool _autoHeadlights = true;
        private bool _nightActive;
        private bool _manualHeadlights;

        private float _surfaceGripMultiplier = 1f;
        private bool _isSlipperySurface;
        private float _shiftCooldown;
        private float _shiftTorqueCut;
        private float _collisionCooldown;
        private float _prevLateralVel;
        private bool _controlsEnabled = true;

        private CourseSpline _cachedCourse;
        private float _lastHintDistance = -1f;

        public VehicleConfig Config => _config;
        public float SpeedKmh { get; private set; }
        public float SignedSpeedMs { get; private set; }
        public float EngineRpm { get; private set; }
        public int CurrentGear { get; private set; } = 1;
        public float ThrottleInput { get; private set; }
        public float BrakeInput { get; private set; }
        public float SteerInput { get; private set; }
        public float LateralG { get; private set; }
        public float SlipIntensity { get; private set; }
        public bool HeadlightsOn { get; private set; }
        public bool IsBraking { get; private set; }
        public bool IsSlipperySurface => _isSlipperySurface;
        public int CollisionCount { get; private set; }
        public float CurrentGripMultiplier { get; private set; } = 1f;

        public bool ControlsEnabled
        {
            get => _controlsEnabled;
            set => EnableInput(value);
        }

        public WheelCollider[] AllWheels
        {
            get
            {
                if (_allWheels == null || _allWheels.Length != 4)
                {
                    _allWheels = new[] { frontLeftCollider, frontRightCollider, rearLeftCollider, rearRightCollider };
                }
                return _allWheels;
            }
        }

        public event Action<float> OnCollisionImpact;
        public event Action OnGearShift;
        public event Action OnCameraToggleRequested;

        private void Awake()
        {
            _rb = GetComponent<Rigidbody>();
            _mpb = new MaterialPropertyBlock();
            _allWheels = new[] { frontLeftCollider, frontRightCollider, rearLeftCollider, rearRightCollider };
            ConfigureRigidbody();

            SetupInputActions();

            if (defaultConfig != null)
            {
                ApplyConfig(defaultConfig);
            }
            else
            {
                ConfigureWheelColliders(42000f, 5600f, _rb.mass);
                UpdateCenterOfMass();
                CacheWheelbase();
            }

            SetHeadlights(false);
            UpdateBrakeLights(false);
        }

        private void ConfigureRigidbody()
        {
            if (_rb == null)
            {
                return;
            }
            _rb.interpolation = RigidbodyInterpolation.Interpolate;
            _rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            _rb.linearDamping = 0.015f;
            _rb.angularDamping = 0.45f;
            _rb.maxAngularVelocity = 5.5f;
        }

        private void OnEnable()
        {
            if (_drivingMap != null && _controlsEnabled)
            {
                _drivingMap.Enable();
            }
        }

        private void OnDisable()
        {
            _drivingMap?.Disable();
        }

        private void OnDestroy()
        {
            if (_resetAction != null) _resetAction.performed -= HandleResetPerformed;
            if (_cameraAction != null) _cameraAction.performed -= HandleCameraPerformed;
            if (_headlightAction != null) _headlightAction.performed -= HandleHeadlightPerformed;

            _drivingMap?.Dispose();
        }

        private void SetupInputActions()
        {
            _drivingMap = new InputActionMap("Driving");

            _throttleAction = _drivingMap.AddAction("Throttle", InputActionType.Value, expectedControlLayout: "Axis");
            _throttleAction.AddBinding("<Keyboard>/w");
            _throttleAction.AddBinding("<Keyboard>/upArrow");
            _throttleAction.AddBinding("<Gamepad>/rightTrigger");

            _brakeAction = _drivingMap.AddAction("Brake", InputActionType.Value, expectedControlLayout: "Axis");
            _brakeAction.AddBinding("<Keyboard>/s");
            _brakeAction.AddBinding("<Keyboard>/downArrow");
            _brakeAction.AddBinding("<Gamepad>/leftTrigger");

            _steerAction = _drivingMap.AddAction("Steer", InputActionType.Value, expectedControlLayout: "Axis");
            _steerAction.AddCompositeBinding("1DAxis")
                .With("Negative", "<Keyboard>/a")
                .With("Positive", "<Keyboard>/d");
            _steerAction.AddCompositeBinding("1DAxis")
                .With("Negative", "<Keyboard>/leftArrow")
                .With("Positive", "<Keyboard>/rightArrow");
            _steerAction.AddBinding("<Gamepad>/leftStick/x");

            _handbrakeAction = _drivingMap.AddAction("Handbrake", InputActionType.Button);
            _handbrakeAction.AddBinding("<Keyboard>/space");
            _handbrakeAction.AddBinding("<Gamepad>/buttonSouth");

            _resetAction = _drivingMap.AddAction("Reset", InputActionType.Button);
            _resetAction.AddBinding("<Keyboard>/r");
            _resetAction.AddBinding("<Gamepad>/buttonNorth");
            _resetAction.performed += HandleResetPerformed;

            _cameraAction = _drivingMap.AddAction("CameraToggle", InputActionType.Button);
            _cameraAction.AddBinding("<Keyboard>/c");
            _cameraAction.AddBinding("<Gamepad>/rightShoulder");
            _cameraAction.performed += HandleCameraPerformed;

            _headlightAction = _drivingMap.AddAction("Headlights", InputActionType.Button);
            _headlightAction.AddBinding("<Keyboard>/l");
            _headlightAction.AddBinding("<Gamepad>/leftShoulder");
            _headlightAction.performed += HandleHeadlightPerformed;
        }

        private void HandleResetPerformed(InputAction.CallbackContext _)
        {
            if (_controlsEnabled)
            {
                ResetToRoad();
            }
        }

        private void HandleCameraPerformed(InputAction.CallbackContext _)
        {
            if (_controlsEnabled)
            {
                OnCameraToggleRequested?.Invoke();
            }
        }

        private void HandleHeadlightPerformed(InputAction.CallbackContext _)
        {
            if (_controlsEnabled)
            {
                _manualHeadlights = !HeadlightsOn;
                SetHeadlights(_manualHeadlights);
            }
        }

        private void Update()
        {
            ReadControls();
            UpdateVisualWheels();
        }

        private void FixedUpdate()
        {
            if (_rb == null || _rb.isKinematic)
            {
                return;
            }

            ReadControls();

            float dt = Time.fixedDeltaTime;
            _shiftCooldown = Mathf.Max(0f, _shiftCooldown - dt);
            _shiftTorqueCut = Mathf.Max(0f, _shiftTorqueCut - dt);
            _collisionCooldown = Mathf.Max(0f, _collisionCooldown - dt);

            Vector3 velocity = _rb.linearVelocity;
            SignedSpeedMs = Vector3.Dot(velocity, transform.forward);
            SpeedKmh = velocity.magnitude * 3.6f;

            float lateralVel = Vector3.Dot(velocity, transform.right);
            float lateralAccel = (lateralVel - _prevLateralVel) / Mathf.Max(1e-4f, dt);
            _prevLateralVel = lateralVel;
            LateralG = lateralAccel / 9.81f;

            if (!HasAllWheelColliders())
            {
                return;
            }

            ApplyGripAndFriction(dt);
            ApplySteering(dt, lateralVel);
            UpdateDrivetrainAndMotor(dt);

            float mass = _rb.mass;
            float effFrontArb = Mathf.Max(frontAntiRollStiffness, mass * 7.2f);
            float effRearArb = Mathf.Max(rearAntiRollStiffness, mass * 6.4f);
            ApplyAntiRollBar(frontLeftCollider, frontRightCollider, effFrontArb, mass);
            ApplyAntiRollBar(rearLeftCollider, rearRightCollider, effRearArb, mass);

            ApplyAerodynamicsAndStability(lateralVel, dt);
            UpdateSlipTelemetry();
            UpdateBrakeLights(IsBraking || _handbrakeHeld);
        }

        private void ReadControls()
        {
            if (!_controlsEnabled)
            {
                _rawThrottle = 0f;
                _rawBrake = 0f;
                _rawSteer = 0f;
                _handbrakeHeld = false;
                ThrottleInput = 0f;
                BrakeInput = 0f;
                SteerInput = 0f;
                return;
            }

            if (_externalInputActive)
            {
                _rawThrottle = _extThrottle;
                _rawBrake = _extBrake;
                _rawSteer = _extSteer;
                _handbrakeHeld = _extHandbrake;
                ThrottleInput = _rawThrottle;
                BrakeInput = _rawBrake;
                SteerInput = _rawSteer;
                return;
            }

            if (_drivingMap == null || !_drivingMap.enabled)
            {
                _rawThrottle = 0f;
                _rawBrake = 0f;
                _rawSteer = 0f;
                _handbrakeHeld = false;
                ThrottleInput = 0f;
                BrakeInput = 0f;
                SteerInput = 0f;
                return;
            }

            _rawThrottle = Mathf.Clamp01(_throttleAction.ReadValue<float>());
            _rawBrake = Mathf.Clamp01(_brakeAction.ReadValue<float>());
            float rawAxis = _steerAction.ReadValue<float>();
            _rawSteer = ApplyDeadzone(rawAxis, _gamepadDeadzone);
            _handbrakeHeld = _handbrakeAction.IsPressed();

            ThrottleInput = _rawThrottle;
            BrakeInput = _rawBrake;
            SteerInput = _rawSteer;
        }

        private static float ApplyDeadzone(float value, float deadzone)
        {
            float abs = Mathf.Abs(value);
            if (abs <= deadzone)
            {
                return 0f;
            }
            float rescaled = (abs - deadzone) / Mathf.Max(0.01f, 1f - deadzone);
            return Mathf.Sign(value) * Mathf.Clamp01(rescaled);
        }

        private void ApplyGripAndFriction(float dt)
        {
            float baseGrip = _config != null ? _config.baseLateralGrip : 1.26f;
            float snowRetention = _config != null ? _config.snowGripRetention : 0.48f;

            float surfaceScale = _isSlipperySurface
                ? Mathf.Lerp(snowRetention, 1f, Mathf.Clamp01((_surfaceGripMultiplier - 0.35f) / 0.65f))
                : _surfaceGripMultiplier;
            CurrentGripMultiplier = Mathf.Clamp(surfaceScale, 0.30f, 1.25f);

            // Smooth rear grip transition on handbrake entry/exit prevents snap-whipping.
            float targetRearScale = _handbrakeHeld ? 0.52f : 1.06f;
            float rearTransitionRate = _handbrakeHeld ? 7.5f : 4.5f;
            _currentRearGripScale = Mathf.MoveTowards(_currentRearGripScale, targetRearScale, rearTransitionRate * dt);

            float carGripFactor = Mathf.Lerp(0.90f, 1.12f, Mathf.Clamp01((baseGrip - 0.95f) / 0.45f));
            float fwdStiff = Mathf.Clamp(1.42f * CurrentGripMultiplier * carGripFactor, 0.62f, 1.80f);
            float rearFwdStiff = _handbrakeHeld ? fwdStiff * 0.78f : fwdStiff;

            float frontLat = baseGrip * CurrentGripMultiplier * 1.14f;
            float rearLat = baseGrip * CurrentGripMultiplier * _currentRearGripScale;

            SetWheelFriction(frontLeftCollider, fwdStiff, frontLat);
            SetWheelFriction(frontRightCollider, fwdStiff, frontLat);
            SetWheelFriction(rearLeftCollider, rearFwdStiff, rearLat);
            SetWheelFriction(rearRightCollider, rearFwdStiff, rearLat);
        }

        private static void SetWheelFriction(WheelCollider wheel, float forwardStiffness, float sidewaysStiffness)
        {
            WheelFrictionCurve fwd = wheel.forwardFriction;
            fwd.extremumSlip = 0.20f;
            fwd.extremumValue = 1.16f;
            fwd.asymptoteSlip = 0.65f;
            fwd.asymptoteValue = 0.90f;
            fwd.stiffness = forwardStiffness;
            wheel.forwardFriction = fwd;

            WheelFrictionCurve side = wheel.sidewaysFriction;
            side.extremumSlip = 0.22f;
            side.extremumValue = 1.12f;
            side.asymptoteSlip = 0.60f;
            side.asymptoteValue = 0.90f;
            side.stiffness = sidewaysStiffness;
            wheel.sidewaysFriction = side;
        }

        private void ApplySteering(float dt, float lateralVel)
        {
            float maxAngle = _config != null ? _config.maxSteerAngle : 32f;
            float speedNorm = Mathf.Clamp01(SpeedKmh / 240f);
            // Smooth curve: full agility in tight switchbacks, steady planted authority at 200+ km/h.
            float speedLimitFactor = Mathf.Clamp(
                1f / (1f + Mathf.Pow(Mathf.Max(0f, SpeedKmh - 25f) / 95f, 1.15f)),
                0.24f, 1f);

            float sens = _externalInputActive ? 1f : _steerSensitivity;
            float targetSteer = Mathf.Clamp(_rawSteer * sens, -1f, 1f);
            bool reversingSteer = targetSteer != 0f && _smoothedSteer != 0f && Mathf.Sign(targetSteer) != Mathf.Sign(_smoothedSteer);

            float steerSpeed;
            if (targetSteer == 0f)
            {
                steerSpeed = 15f;
            }
            else if (reversingSteer)
            {
                steerSpeed = 16f * sens;
            }
            else
            {
                steerSpeed = Mathf.Lerp(12.5f, 7.0f, speedNorm) * sens;
            }

            _smoothedSteer = Mathf.MoveTowards(_smoothedSteer, targetSteer, steerSpeed * dt);

            float baseAngle = _smoothedSteer * maxAngle * speedLimitFactor;

            // Subtle automatic countersteer assist keeps drifts and hard corners controllable without stealing input.
            float counterSteerDeg = 0f;
            if (SignedSpeedMs > 5.5f)
            {
                float slipAngleDeg = Mathf.Atan2(lateralVel, SignedSpeedMs) * Mathf.Rad2Deg;
                if (Mathf.Abs(slipAngleDeg) > 4f)
                {
                    float excessSlip = Mathf.Sign(slipAngleDeg) * (Mathf.Abs(slipAngleDeg) - 4f);
                    float gain = _handbrakeHeld ? 0.62f : 0.42f;
                    float maxCounter = _handbrakeHeld ? 16f : 11f;
                    counterSteerDeg = Mathf.Clamp(excessSlip * gain, -maxCounter, maxCounter);
                }
            }

            float maxAllowed = maxAngle * Mathf.Max(speedLimitFactor, _handbrakeHeld ? 0.55f : 0.35f);
            float centerAngle = Mathf.Clamp(baseAngle + counterSteerDeg, -maxAllowed, maxAllowed);

            // Mild Ackermann differential improves turn-in bite on tight mountain hairpins.
            float leftAngle = centerAngle > 0f ? centerAngle * 0.94f : centerAngle * 1.06f;
            float rightAngle = centerAngle > 0f ? centerAngle * 1.06f : centerAngle * 0.94f;
            frontLeftCollider.steerAngle = leftAngle;
            frontRightCollider.steerAngle = rightAngle;
        }

        private void UpdateDrivetrainAndMotor(float dt)
        {
            float idleRpm = _config != null ? _config.idleRpm : 950f;
            float maxRpm = _config != null ? _config.maxRpm : 8200f;
            float[] gears = (_config != null && _config.gearRatios != null && _config.gearRatios.Length > 0)
                ? _config.gearRatios
                : new[] { 3.35f, 2.25f, 1.62f, 1.24f, 0.98f, 0.80f };
            float finalDrive = _config != null ? _config.finalDrive : 3.55f;
            float frontBias = _config != null ? Mathf.Clamp01(_config.frontDriveBias) : 0f;
            float maxBrake = _config != null ? _config.brakeTorque : 4200f;
            float topSpeed = _config != null ? _config.topSpeedKmh : 278f;

            bool wantsReverse = _rawBrake > 0.12f && _rawThrottle < 0.1f
                && SignedSpeedMs <= ReverseEngageSpeedMs && SpeedKmh < 6f;
            bool brakingForward = _rawBrake > 0.05f && SignedSpeedMs > ReverseEngageSpeedMs;
            bool brakingReverse = _rawThrottle > 0.05f && SignedSpeedMs < -0.55f;

            if (wantsReverse)
            {
                if (CurrentGear != -1)
                {
                    CurrentGear = -1;
                    _shiftCooldown = 0.18f;
                    OnGearShift?.Invoke();
                }
            }
            else if (_rawThrottle > 0.08f && CurrentGear == -1 && SignedSpeedMs >= -0.60f)
            {
                CurrentGear = 1;
                _shiftCooldown = 0.18f;
                OnGearShift?.Invoke();
            }

            float driveRadius = EstimateDrivenWheelRadius(frontBias);
            float roadWheelRpm = Mathf.Abs(SignedSpeedMs) / (2f * Mathf.PI * driveRadius) * 60f;
            float avgDriveWheelRpm = EstimateDrivenWheelRpm(frontBias);

            float activeRatio = CurrentGear == -1
                ? gears[0]
                : gears[Mathf.Clamp(CurrentGear - 1, 0, gears.Length - 1)];

            float speedBasedRpm = roadWheelRpm * activeRatio * finalDrive;
            float wheelBasedRpm = Mathf.Abs(avgDriveWheelRpm) * activeRatio * finalDrive;
            float blendedRpm = Mathf.Lerp(speedBasedRpm, wheelBasedRpm, 0.45f);
            float targetRpm = Mathf.Clamp(Mathf.Max(idleRpm, blendedRpm), idleRpm, maxRpm * 1.02f);

            if (CurrentGear >= 1 && _rawThrottle > 0.08f && SignedSpeedMs < 5.5f)
            {
                float launchRpm = idleRpm + _rawThrottle * Mathf.Min(3800f, (maxRpm - idleRpm) * 0.56f);
                targetRpm = Mathf.Max(targetRpm, launchRpm);
            }
            else if (CurrentGear == -1 && _rawBrake > 0.08f && -SignedSpeedMs < 4f)
            {
                targetRpm = Mathf.Max(targetRpm, idleRpm + _rawBrake * 2600f);
            }

            EngineRpm = Mathf.Lerp(EngineRpm, targetRpm, Mathf.Clamp01(dt * 16f));

            // Smart shift logic anchored on road speed prevents bouncing on redline in D1/D2 and gear hunting.
            if (CurrentGear >= 1 && _shiftCooldown <= 0f)
            {
                bool roadWantsUpshift = speedBasedRpm >= maxRpm * 0.90f && SignedSpeedMs > 3.5f;
                bool revLimitRescue = wheelBasedRpm >= maxRpm * 0.95f && SignedSpeedMs > 6.0f && speedBasedRpm >= maxRpm * 0.68f;

                if ((roadWantsUpshift || revLimitRescue) && CurrentGear < gears.Length)
                {
                    CurrentGear++;
                    _shiftCooldown = 0.18f;
                    _shiftTorqueCut = 0.055f;
                    OnGearShift?.Invoke();
                }
                else if (CurrentGear > 1 && !_handbrakeHeld && SignedSpeedMs < topSpeed / 3.6f * 0.88f)
                {
                    float prevRatio = gears[CurrentGear - 2];
                    float projectedPrevRpm = roadWheelRpm * prevRatio * finalDrive;
                    bool normalDownshift = speedBasedRpm <= maxRpm * 0.50f && projectedPrevRpm <= maxRpm * 0.78f;
                    bool kickdown = _rawThrottle > 0.85f && speedBasedRpm <= maxRpm * 0.58f && projectedPrevRpm <= maxRpm * 0.74f;
                    if (normalDownshift || kickdown)
                    {
                        CurrentGear--;
                        _shiftCooldown = 0.22f;
                        OnGearShift?.Invoke();
                    }
                }
            }

            float engineTorque = _config != null ? _config.EvaluateTorqueNm(EngineRpm) : 620f;
            float totalWheelTorque = 0f;
            float baseBrakeFront = 0f;
            float baseBrakeRear = 0f;

            if (brakingForward || brakingReverse)
            {
                IsBraking = true;
                float pedal = brakingForward ? _rawBrake : _rawThrottle;
                baseBrakeFront = maxBrake * pedal * 0.88f;
                baseBrakeRear = maxBrake * pedal * 0.66f;
            }
            else if (CurrentGear == -1 && _rawBrake > 0.05f)
            {
                IsBraking = false;
                float revSpeedKmh = Mathf.Max(0f, -SignedSpeedMs * 3.6f);
                float revFactor = Mathf.Clamp01(1f - revSpeedKmh / 54f);
                totalWheelTorque = -engineTorque * gears[0] * finalDrive * 0.52f * _rawBrake * revFactor;
            }
            else if (_rawThrottle > 0.02f)
            {
                IsBraking = false;
                float speedLimitFade = Mathf.Clamp01((topSpeed + 6f - SpeedKmh) / 18f);
                float shiftCut = _shiftTorqueCut > 0f ? 0.58f : 1f;
                float tractionTarget = ComputeTractionControlScale(frontBias);
                _tractionScale = Mathf.Lerp(_tractionScale, tractionTarget, Mathf.Clamp01(dt * 18f));
                // Punchy arcade-sim drivetrain gain delivers 0-100 km/h in ~3.6-4.5s and brisk 10% mountain climbs.
                totalWheelTorque = engineTorque * activeRatio * finalDrive * DrivetrainGain
                    * _rawThrottle * speedLimitFade * shiftCut * _tractionScale;
            }
            else
            {
                IsBraking = false;
                _tractionScale = 1f;
                // Gentle idle hill-hold stops backward creep when parked on mountain grades.
                if (!_handbrakeHeld && SpeedKmh < 1.2f && _controlsEnabled)
                {
                    baseBrakeFront = maxBrake * 0.25f;
                    baseBrakeRear = maxBrake * 0.25f;
                }
            }

            float flBrake = IsBraking ? ApplyAbs(frontLeftCollider, baseBrakeFront) : baseBrakeFront;
            float frBrake = IsBraking ? ApplyAbs(frontRightCollider, baseBrakeFront) : baseBrakeFront;
            float rlBrake = IsBraking ? ApplyAbs(rearLeftCollider, baseBrakeRear) : baseBrakeRear;
            float rrBrake = IsBraking ? ApplyAbs(rearRightCollider, baseBrakeRear) : baseBrakeRear;

            if (_handbrakeHeld)
            {
                float handbrakeTorque = maxBrake * 0.95f;
                rlBrake = Mathf.Max(rlBrake, handbrakeTorque);
                rrBrake = Mathf.Max(rrBrake, handbrakeTorque);
            }

            if (!_controlsEnabled)
            {
                totalWheelTorque = 0f;
                flBrake = frBrake = rlBrake = rrBrake = maxBrake * 0.72f;
            }

            float frontTorque = totalWheelTorque * frontBias * 0.5f;
            float rearTorque = totalWheelTorque * (1f - frontBias) * 0.5f;

            frontLeftCollider.motorTorque = frontTorque;
            frontRightCollider.motorTorque = frontTorque;
            rearLeftCollider.motorTorque = rearTorque;
            rearRightCollider.motorTorque = rearTorque;

            frontLeftCollider.brakeTorque = flBrake;
            frontRightCollider.brakeTorque = frBrake;
            rearLeftCollider.brakeTorque = rlBrake;
            rearRightCollider.brakeTorque = rrBrake;
        }

        private float ComputeTractionControlScale(float frontBias)
        {
            if (_handbrakeHeld || SpeedKmh < 2f)
            {
                return 1f;
            }

            float maxFwdSlip = 0f;
            if (frontBias > 0.05f)
            {
                maxFwdSlip = Mathf.Max(maxFwdSlip, GetAbsForwardSlip(frontLeftCollider));
                maxFwdSlip = Mathf.Max(maxFwdSlip, GetAbsForwardSlip(frontRightCollider));
            }
            if (frontBias < 0.95f)
            {
                maxFwdSlip = Mathf.Max(maxFwdSlip, GetAbsForwardSlip(rearLeftCollider));
                maxFwdSlip = Mathf.Max(maxFwdSlip, GetAbsForwardSlip(rearRightCollider));
            }

            bool slippery = CurrentGripMultiplier < 0.70f;
            float slipStart = slippery ? 0.46f : 0.34f;
            float slipFull = slippery ? 1.05f : 0.90f;
            float minScale = slippery ? 0.58f : 0.54f;

            if (maxFwdSlip <= slipStart)
            {
                return 1f;
            }
            return Mathf.Lerp(1f, minScale, Mathf.InverseLerp(slipStart, slipFull, maxFwdSlip));
        }

        private static float ApplyAbs(WheelCollider wheel, float desiredBrakeTorque)
        {
            if (desiredBrakeTorque <= 0f || wheel == null || !wheel.GetGroundHit(out WheelHit hit))
            {
                return desiredBrakeTorque;
            }
            float absSlip = Mathf.Abs(hit.forwardSlip);
            if (absSlip <= 0.30f)
            {
                return desiredBrakeTorque;
            }
            float factor = Mathf.Lerp(1f, 0.38f, Mathf.InverseLerp(0.30f, 0.85f, absSlip));
            return desiredBrakeTorque * factor;
        }

        private static float GetAbsForwardSlip(WheelCollider wheel)
        {
            return (wheel != null && wheel.GetGroundHit(out WheelHit hit)) ? Mathf.Abs(hit.forwardSlip) : 0f;
        }

        private float EstimateDrivenWheelRadius(float frontBias)
        {
            float rearR = (rearLeftCollider.radius + rearRightCollider.radius) * 0.5f;
            float frontR = (frontLeftCollider.radius + frontRightCollider.radius) * 0.5f;
            return Mathf.Max(0.20f, Mathf.Lerp(rearR, frontR, frontBias));
        }

        private float EstimateDrivenWheelRpm(float frontBias)
        {
            float rearAvg = (rearLeftCollider.rpm + rearRightCollider.rpm) * 0.5f;
            float frontAvg = (frontLeftCollider.rpm + frontRightCollider.rpm) * 0.5f;
            return Mathf.Lerp(rearAvg, frontAvg, frontBias);
        }

        private void ApplyAntiRollBar(WheelCollider leftWheel, WheelCollider rightWheel, float stiffness, float mass)
        {
            float travelL = 1f;
            float travelR = 1f;

            bool groundedL = leftWheel.GetGroundHit(out WheelHit hitL);
            if (groundedL)
            {
                travelL = Mathf.Clamp01((-leftWheel.transform.InverseTransformPoint(hitL.point).y - leftWheel.radius)
                    / Mathf.Max(0.01f, leftWheel.suspensionDistance));
            }

            bool groundedR = rightWheel.GetGroundHit(out WheelHit hitR);
            if (groundedR)
            {
                travelR = Mathf.Clamp01((-rightWheel.transform.InverseTransformPoint(hitR.point).y - rightWheel.radius)
                    / Mathf.Max(0.01f, rightWheel.suspensionDistance));
            }

            float maxForce = mass * 12f;
            float antiRollForce = Mathf.Clamp((travelL - travelR) * stiffness, -maxForce, maxForce);
            if (groundedL)
            {
                _rb.AddForceAtPosition(leftWheel.transform.up * -antiRollForce, leftWheel.transform.position);
            }
            if (groundedR)
            {
                _rb.AddForceAtPosition(rightWheel.transform.up * antiRollForce, rightWheel.transform.position);
            }
        }

        private void ApplyAerodynamicsAndStability(float lateralVel, float dt)
        {
            float speedMs = _rb.linearVelocity.magnitude;
            bool anyGrounded = frontLeftCollider.isGrounded || frontRightCollider.isGrounded
                || rearLeftCollider.isGrounded || rearRightCollider.isGrounded;

            float downforceCoeff = _config != null ? _config.downforceCoefficient : 1.35f;
            float downforce = Mathf.Min(11000f, downforceCoeff * 1.25f * speedMs * speedMs);
            _rb.AddForce(-transform.up * (anyGrounded ? downforce : downforce * 0.35f), ForceMode.Force);

            // Mild quadratic aero drag mainly felt at high speeds (>150 km/h).
            if (speedMs > 10f)
            {
                float dragForce = 0.22f * speedMs * speedMs;
                _rb.AddForce(-_rb.linearVelocity.normalized * dragForce, ForceMode.Force);
            }

            // Anti-flip: self-righting torque if tilted beyond ~26 degrees (never interferes with 10% mountain grades).
            float upDot = Vector3.Dot(transform.up, Vector3.up);
            if (upDot < 0.90f)
            {
                Vector3 rightingAxis = Vector3.Cross(transform.up, Vector3.up);
                float severity = Mathf.InverseLerp(0.90f, 0.55f, upDot);
                _rb.AddTorque(rightingAxis * (severity * 14f), ForceMode.Acceleration);
            }

            // Clamp pitch/roll/yaw angular velocity so bumps and scrapes never spin or flip the car.
            Vector3 localAngVel = transform.InverseTransformDirection(_rb.angularVelocity);
            float maxTiltRate = anyGrounded ? 1.6f : 1.9f;
            localAngVel.x = Mathf.Clamp(localAngVel.x * (anyGrounded ? 1f : 0.97f), -maxTiltRate, maxTiltRate);
            localAngVel.z = Mathf.Clamp(localAngVel.z * (anyGrounded ? 1f : 0.97f), -maxTiltRate, maxTiltRate);
            localAngVel.y = Mathf.Clamp(localAngVel.y, -2.8f, 2.8f);
            _rb.angularVelocity = transform.TransformDirection(localAngVel);

            if (!anyGrounded || speedMs < 3.5f)
            {
                return;
            }

            float avgSteerRad = (frontLeftCollider.steerAngle + frontRightCollider.steerAngle) * 0.5f * Mathf.Deg2Rad;
            float desiredYaw = Mathf.Clamp(SignedSpeedMs * Mathf.Tan(avgSteerRad) / Mathf.Max(1.8f, _cachedWheelbase), -2.4f, 2.4f);
            float yawError = localAngVel.y - desiredYaw;

            float assistScale = _handbrakeHeld ? 0.35f : Mathf.Lerp(0.65f, 1.0f, CurrentGripMultiplier);
            float effYawGain = Mathf.Max(yawStabilityGain, 1.1f);

            // Damp unwanted excess yaw/spinout strongly without fighting intentional turn-in.
            bool opposingTurn = Mathf.Abs(desiredYaw) > 0.05f && Mathf.Sign(localAngVel.y) != Mathf.Sign(desiredYaw);
            bool excessYaw = Mathf.Abs(localAngVel.y) > Mathf.Abs(desiredYaw) + 0.12f;
            if (opposingTurn || excessYaw || Mathf.Abs(_rawSteer) < 0.05f)
            {
                float correctiveYaw = -yawError * effYawGain * assistScale * 2.1f;
                _rb.AddTorque(transform.up * Mathf.Clamp(correctiveYaw, -6f, 6f), ForceMode.Acceleration);
            }
            else if (!_handbrakeHeld && SignedSpeedMs > 5f && Mathf.Abs(_rawSteer) > 0.15f)
            {
                // Gentle turn-in yaw assist gives crisp, nimble Forza-style front-end bite in hairpins.
                float turnAssist = (desiredYaw - localAngVel.y) * assistScale * 0.65f;
                _rb.AddTorque(transform.up * Mathf.Clamp(turnAssist, -2.2f, 2.2f), ForceMode.Acceleration);
            }

            // Smooth lateral grip helper stops random sideways sliding when not handbraking.
            if (!_handbrakeHeld && Mathf.Abs(lateralVel) > 0.4f && speedMs > 6f)
            {
                float excessLat = Mathf.Sign(lateralVel) * (Mathf.Abs(lateralVel) - 0.4f);
                float latStabilize = -excessLat * 1.45f * assistScale;
                _rb.AddForce(transform.right * Mathf.Clamp(latStabilize, -10f, 10f), ForceMode.Acceleration);
            }

            // Prevent sudden vertical bunny-hops while moving fast over cresting road segments.
            if (_rb.linearVelocity.y > 0f)
            {
                float maxClimbVel = Mathf.Max(0f, SignedSpeedMs) * 0.30f + 2.2f;
                if (_rb.linearVelocity.y > maxClimbVel)
                {
                    Vector3 v = _rb.linearVelocity;
                    v.y = Mathf.MoveTowards(v.y, maxClimbVel, dt * 18f);
                    _rb.linearVelocity = v;
                }
            }
        }

        private void UpdateSlipTelemetry()
        {
            float maxSlip = 0f;
            WheelCollider[] wheels = AllWheels;
            for (int i = 0; i < wheels.Length; i++)
            {
                if (wheels[i] != null && wheels[i].GetGroundHit(out WheelHit hit))
                {
                    float slip = Mathf.Max(Mathf.Abs(hit.sidewaysSlip) * 1.4f, Mathf.Abs(hit.forwardSlip) * 0.7f);
                    if (slip > maxSlip)
                    {
                        maxSlip = slip;
                    }
                }
            }
            SlipIntensity = Mathf.Clamp01(maxSlip);
        }

        private void UpdateVisualWheels()
        {
            SyncWheelPose(frontLeftCollider, frontLeftMesh);
            SyncWheelPose(frontRightCollider, frontRightMesh);
            SyncWheelPose(rearLeftCollider, rearLeftMesh);
            SyncWheelPose(rearRightCollider, rearRightMesh);
        }

        private static void SyncWheelPose(WheelCollider collider, Transform mesh)
        {
            if (collider == null || mesh == null)
            {
                return;
            }
            collider.GetWorldPose(out Vector3 pos, out Quaternion rot);
            mesh.SetPositionAndRotation(pos, rot);
        }

        private bool HasAllWheelColliders()
        {
            return frontLeftCollider != null && frontRightCollider != null
                && rearLeftCollider != null && rearRightCollider != null;
        }

        private void OnCollisionEnter(Collision collision)
        {
            DampWallCollision(collision, true);

            if (_collisionCooldown > 0f)
            {
                return;
            }

            float impact = collision.relativeVelocity.magnitude;
            if (impact < 2.0f)
            {
                return;
            }

            _collisionCooldown = 0.35f;
            CollisionCount++;
            OnCollisionImpact?.Invoke(impact);
        }

        private void OnCollisionStay(Collision collision)
        {
            DampWallCollision(collision, false);
        }

        private void DampWallCollision(Collision collision, bool isEnter)
        {
            if (_rb == null || _rb.isKinematic || collision.contactCount == 0)
            {
                return;
            }

            Vector3 wallNormalSum = Vector3.zero;
            int wallContacts = 0;
            for (int i = 0; i < collision.contactCount; i++)
            {
                Vector3 n = collision.GetContact(i).normal;
                if (Mathf.Abs(n.y) < 0.58f)
                {
                    wallNormalSum += n;
                    wallContacts++;
                }
            }

            if (wallContacts == 0)
            {
                return;
            }

            Vector3 flatNormal = Vector3.ProjectOnPlane(wallNormalSum, Vector3.up);
            if (flatNormal.sqrMagnitude < 1e-4f)
            {
                return;
            }
            flatNormal.Normalize();

            Vector3 v = _rb.linearVelocity;
            float normalVel = Vector3.Dot(v, flatNormal);

            // Prevent pinball bounces and guardrail launches while keeping scrapes sliding smoothly forward.
            if (isEnter && normalVel > 1.0f)
            {
                v -= flatNormal * (normalVel * 0.65f);
            }
            else if (normalVel < 0f)
            {
                v -= flatNormal * (normalVel * (isEnter ? 0.85f : 0.70f));
            }

            float maxExpectedUp = Mathf.Max(0f, SignedSpeedMs) * 0.28f + 1.2f;
            if (v.y > maxExpectedUp)
            {
                v.y = maxExpectedUp;
            }

            float forwardAlign = Mathf.Abs(Vector3.Dot(transform.forward, flatNormal));
            if (!isEnter && forwardAlign < 0.70f)
            {
                Vector3 planar = new Vector3(v.x, 0f, v.z);
                float planarMag = planar.magnitude;
                if (planarMag > 2f)
                {
                    planar *= 0.992f;
                    v.x = planar.x;
                    v.z = planar.z;
                }
                if (planarMag > 3f && _rawSteer != 0f && normalVel <= 0.1f)
                {
                    v += flatNormal * 0.18f;
                }
            }

            _rb.linearVelocity = v;

            Vector3 localAng = transform.InverseTransformDirection(_rb.angularVelocity);
            localAng.x *= isEnter ? 0.35f : 0.60f;
            localAng.z *= isEnter ? 0.35f : 0.60f;
            localAng.y *= isEnter ? 0.55f : 0.75f;
            _rb.angularVelocity = transform.TransformDirection(localAng);
        }

        public void ApplyConfig(VehicleConfig config, Color? paintOverride = null)
        {
            if (config == null)
            {
                return;
            }

            _config = config;
            if (_rb == null)
            {
                _rb = GetComponent<Rigidbody>();
            }
            ConfigureWheelColliders(config.suspensionSpring, config.suspensionDamper, config.massKg);
            CacheWheelbase();
            if (_rb != null)
            {
                _rb.mass = config.massKg;
                ConfigureRigidbody();
                UpdateCenterOfMass();
            }

            ApplyAeroVariant(config.aeroVariant);
            SetPaintColor(paintOverride ?? config.defaultPaintColor);
        }

        private void ConfigureWheelColliders(float configSpring, float configDamper, float massKg)
        {
            float safeMass = Mathf.Max(800f, massKg);
            float springVal = Mathf.Max(configSpring, safeMass * 28f);
            float criticalDamper = 2f * Mathf.Sqrt(springVal * (safeMass * 0.25f));
            float damperVal = Mathf.Max(configDamper, criticalDamper * 0.72f);

            WheelCollider[] wheels = AllWheels;
            for (int i = 0; i < wheels.Length; i++)
            {
                WheelCollider w = wheels[i];
                if (w == null) continue;
                JointSpring spring = w.suspensionSpring;
                spring.spring = springVal;
                spring.damper = damperVal;
                spring.targetPosition = 0.48f;
                w.suspensionSpring = spring;
                w.wheelDampingRate = 0.25f;
                w.forceAppPointDistance = Mathf.Clamp(w.radius * 0.50f, 0.10f, 0.20f);
            }
        }

        private void CacheWheelbase()
        {
            if (!HasAllWheelColliders())
            {
                _cachedWheelbase = 2.65f;
                return;
            }
            Vector3 frontMid = (transform.InverseTransformPoint(frontLeftCollider.transform.position)
                + transform.InverseTransformPoint(frontRightCollider.transform.position)) * 0.5f;
            Vector3 rearMid = (transform.InverseTransformPoint(rearLeftCollider.transform.position)
                + transform.InverseTransformPoint(rearRightCollider.transform.position)) * 0.5f;
            _cachedWheelbase = Mathf.Clamp(Mathf.Abs(frontMid.z - rearMid.z), 1.8f, 4.2f);
        }

        private void UpdateCenterOfMass()
        {
            if (_rb == null)
            {
                return;
            }

            bool hasWheels = HasAllWheelColliders();
            float restHubY = 0.34f;
            float wheelCenterZ = 0.12f;

            if (hasWheels)
            {
                WheelCollider[] wheels = AllWheels;
                float hubSum = 0f;
                float zSum = 0f;
                for (int i = 0; i < wheels.Length; i++)
                {
                    Vector3 localPos = transform.InverseTransformPoint(wheels[i].transform.position);
                    float restY = localPos.y - wheels[i].suspensionDistance * (1f - wheels[i].suspensionSpring.targetPosition);
                    hubSum += restY;
                    zSum += localPos.z;
                }
                restHubY = hubSum * 0.25f;
                wheelCenterZ = zSum * 0.25f;
            }

            if (centerOfMassOffset != null)
            {
                Vector3 custom = transform.InverseTransformPoint(centerOfMassOffset.position);
                if (hasWheels)
                {
                    custom.y = Mathf.Min(custom.y, restHubY + 0.02f);
                }
                _rb.centerOfMass = custom;
            }
            else
            {
                _rb.centerOfMass = new Vector3(0f, restHubY - 0.04f, wheelCenterZ + 0.12f);
            }
        }

        private void ApplyAeroVariant(string variant)
        {
            if (aeroVariantObjects == null)
            {
                return;
            }

            string key = string.IsNullOrEmpty(variant) ? string.Empty : variant.ToLowerInvariant();
            for (int i = 0; i < aeroVariantObjects.Length; i++)
            {
                GameObject obj = aeroVariantObjects[i];
                if (obj == null) continue;
                string objName = obj.name.ToLowerInvariant();
                bool match = !string.IsNullOrEmpty(key) && objName.Contains(key);
                obj.SetActive(match);
            }
        }

        public void SetPaintColor(Color color)
        {
            _currentPaintColor = color;
            if (_mpb == null)
            {
                _mpb = new MaterialPropertyBlock();
            }

            Renderer[] targets = bodyPaintRenderers;
            if (targets == null || targets.Length == 0)
            {
                targets = GetComponentsInChildren<Renderer>(true);
            }

            for (int i = 0; i < targets.Length; i++)
            {
                Renderer r = targets[i];
                if (r == null) continue;

                Material[] mats = r.sharedMaterials;
                for (int m = 0; m < mats.Length; m++)
                {
                    if (mats[m] == null) continue;
                    string matName = mats[m].name;
                    if (bodyPaintRenderers != null && bodyPaintRenderers.Length > 0 && mats.Length == 1)
                    {
                        ApplyPaintPropertyBlock(r, m, _currentPaintColor);
                    }
                    else if (matName.Contains("MAT_Araba_Boya") || matName.Contains("Boya"))
                    {
                        ApplyPaintPropertyBlock(r, m, _currentPaintColor);
                    }
                }
            }
        }

        private void ApplyPaintPropertyBlock(Renderer r, int materialIndex, Color color)
        {
            r.GetPropertyBlock(_mpb, materialIndex);
            _mpb.SetColor(BaseColorId, color);
            _mpb.SetColor(LegacyColorId, color);
            r.SetPropertyBlock(_mpb, materialIndex);
        }

        public void SetSurfaceGripMultiplier(float multiplier, bool isSlippery)
        {
            _surfaceGripMultiplier = Mathf.Clamp(multiplier, 0.25f, 1.25f);
            _isSlipperySurface = isSlippery;
        }

        public void SetHeadlights(bool on)
        {
            HeadlightsOn = on;
            if (headlightBeams != null)
            {
                for (int i = 0; i < headlightBeams.Length; i++)
                {
                    if (headlightBeams[i] != null)
                    {
                        headlightBeams[i].enabled = on;
                    }
                }
            }

            SetEmissionOnRenderers(headlightRenderers, on ? new Color(3.2f, 3.0f, 2.5f) : Color.black);
        }

        public void SetAutoNightHeadlights(bool nightActive)
        {
            _nightActive = nightActive;
            if (_autoHeadlights)
            {
                SetHeadlights(nightActive || _manualHeadlights);
            }
        }

        public void ApplyInputSettings(float steerSensitivity, float gamepadDeadzone, bool autoHeadlights)
        {
            _steerSensitivity = Mathf.Clamp(steerSensitivity, 0.5f, 1.8f);
            _gamepadDeadzone = Mathf.Clamp(gamepadDeadzone, 0.02f, 0.35f);
            _autoHeadlights = autoHeadlights;

            if (_autoHeadlights && _nightActive)
            {
                SetHeadlights(true);
            }
        }

        private void UpdateBrakeLights(bool braking)
        {
            Color col = braking
                ? new Color(3.8f, 0.22f, 0.14f)
                : (HeadlightsOn ? new Color(1.4f, 0.10f, 0.06f) : new Color(0.55f, 0.05f, 0.03f));
            SetEmissionOnRenderers(brakeLightRenderers, col);
        }

        private void SetEmissionOnRenderers(Renderer[] renderers, Color emission)
        {
            if (renderers == null)
            {
                return;
            }
            if (_mpb == null)
            {
                _mpb = new MaterialPropertyBlock();
            }

            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r == null) continue;
                r.GetPropertyBlock(_mpb);
                _mpb.SetColor(EmissionColorId, emission);
                r.SetPropertyBlock(_mpb);
            }
        }

        public void TeleportTo(Vector3 pos, Quaternion rot)
        {
            if (_rb == null)
            {
                _rb = GetComponent<Rigidbody>();
            }

            transform.SetPositionAndRotation(pos, rot);
            if (_rb != null)
            {
                _rb.position = pos;
                _rb.rotation = rot;
                if (!_rb.isKinematic)
                {
                    _rb.linearVelocity = Vector3.zero;
                    _rb.angularVelocity = Vector3.zero;
                }
            }

            WheelCollider[] wheels = AllWheels;
            for (int i = 0; i < wheels.Length; i++)
            {
                if (wheels[i] == null) continue;
                wheels[i].motorTorque = 0f;
                wheels[i].brakeTorque = 0f;
                wheels[i].steerAngle = 0f;
            }

            _smoothedSteer = 0f;
            _currentRearGripScale = 1.06f;
            _tractionScale = 1f;
            _prevLateralVel = 0f;
            CurrentGear = 1;
            EngineRpm = _config != null ? _config.idleRpm : 950f;
            SpeedKmh = 0f;
            SignedSpeedMs = 0f;
            LateralG = 0f;
            SlipIntensity = 0f;
            Physics.SyncTransforms();
            UpdateVisualWheels();
        }

        public void ResetToRoad()
        {
            if (_cachedCourse == null)
            {
                _cachedCourse = FindAnyObjectByType<CourseSpline>();
            }
            if (_cachedCourse == null)
            {
                Vector3 upPos = transform.position + Vector3.up * 1.2f;
                Vector3 flatFwd = Vector3.ProjectOnPlane(transform.forward, Vector3.up);
                Quaternion rot = flatFwd.sqrMagnitude > 1e-4f
                    ? Quaternion.LookRotation(flatFwd.normalized, Vector3.up)
                    : Quaternion.identity;
                TeleportTo(upPos, rot);
                return;
            }

            CourseSample sample = _cachedCourse.ProjectWorldPoint(transform.position, _lastHintDistance);
            _lastHintDistance = sample.distance;
            Vector3 flatSampleFwd = Vector3.ProjectOnPlane(sample.forward, Vector3.up);
            Quaternion roadRot = flatSampleFwd.sqrMagnitude > 1e-4f
                ? Quaternion.LookRotation(flatSampleFwd.normalized, Vector3.up)
                : Quaternion.identity;
            TeleportTo(sample.position + sample.up * 0.9f, roadRot);
        }

        public void ResetRunStats()
        {
            CollisionCount = 0;
            CurrentGear = 1;
            EngineRpm = _config != null ? _config.idleRpm : 950f;
            _lastHintDistance = -1f;
            _collisionCooldown = 0f;
            _manualHeadlights = false;
            SetHeadlights(_autoHeadlights && _nightActive);
        }

        public void SetExternalInput(bool active, float throttle, float brake, float steer, bool handbrake)
        {
            _externalInputActive = active;
            if (active)
            {
                _extThrottle = Mathf.Clamp01(throttle);
                _extBrake = Mathf.Clamp01(brake);
                _extSteer = Mathf.Clamp(steer, -1f, 1f);
                _extHandbrake = handbrake;
            }
            else
            {
                _extThrottle = 0f;
                _extBrake = 0f;
                _extSteer = 0f;
                _extHandbrake = false;
            }
        }

        public void EnableInput(bool enabled)
        {
            _controlsEnabled = enabled;
            if (_drivingMap == null)
            {
                return;
            }

            if (enabled && isActiveAndEnabled)
            {
                _drivingMap.Enable();
            }
            else
            {
                _drivingMap.Disable();
                _rawThrottle = 0f;
                _rawBrake = 0f;
                _rawSteer = 0f;
                _handbrakeHeld = false;
                ThrottleInput = 0f;
                BrakeInput = 0f;
                SteerInput = 0f;
            }
        }
    }
}
