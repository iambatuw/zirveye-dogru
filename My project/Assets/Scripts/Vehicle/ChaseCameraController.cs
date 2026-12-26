using System;
using UnityEngine;

namespace ZirveyeDogru.Vehicle
{
    public enum CameraViewMode
    {
        Chase,
        Hood
    }

    public class ChaseCameraController : MonoBehaviour
    {
        private const float DefaultShowroomDistance = 6.9f;
        private const float DefaultShowroomHeight = 1.15f;
        private const float ShowroomTargetHeight = 0.78f;
        private const float ShowroomFrameRightShift = 1.15f;

        private const float CollisionPivotHeight = 1.15f;
        private const float CameraCollisionRadius = 0.24f;
        private const float CollisionPadding = 0.08f;
        private const float MinCollisionDistance = 2.0f;
        private const float MinGroundClearance = 0.85f;
        private const float GroundProbeAbove = 1.8f;
        private const float GroundProbeLength = 3.8f;
        private const float GroundHitMaxAboveCamera = 1.2f;
        private const float MinGroundNormalY = 0.35f;
        private const float CollisionRecoverRate = 10f;

        [SerializeField] private ArcadeCarController targetCar;
        [SerializeField] private Transform hoodAnchor;
        [SerializeField] private LayerMask collisionMask = ~0;

        [Header("Chase Rig")]
        [SerializeField] private float restChaseDistance = 5.45f;
        [SerializeField] private float maxSpeedPullback = 0.30f;
        [SerializeField] private float chaseHeightOffset = 1.92f;
        [SerializeField] private float lookAheadOffset = 9.0f;
        [SerializeField] private float lookTargetHeight = 1.15f;
        [SerializeField] private float longitudinalFollowRate = 24f;
        [SerializeField] private float lateralFollowRate = 12f;
        [SerializeField] private float verticalFollowRate = 20f;
        [SerializeField] private float rotationFollowRate = 16f;

        [Header("Field of View")]
        [SerializeField] private float chaseBaseFov = 58f;
        [SerializeField] private float chaseMaxSpeedFov = 65f;
        [SerializeField] private float fovReferenceSpeedKmh = 280f;
        [SerializeField] private float fovSmoothRate = 6.5f;
        [SerializeField] private bool dynamicFovEnabled = true;

        [Header("Hood Rig")]
        [SerializeField] private Vector3 defaultHoodLocalOffset = new Vector3(0f, 1.18f, 0.96f);
        [SerializeField] private float hoodPitchDeg = 1.5f;
        [SerializeField] private float hoodBaseFov = 60f;
        [SerializeField] private float hoodMaxSpeedFov = 66f;

        [Header("Showroom")]
        [SerializeField] private float showroomFov = 42f;

        private readonly RaycastHit[] _hitBuffer = new RaycastHit[16];

        private Camera _cam;
        private CameraViewMode _viewMode = CameraViewMode.Chase;

        private bool _hasChaseState;
        private Vector3 _currentOffset;
        private float _currentChaseDistance;
        private float _smoothedClipDistance;
        private float _currentGroundLift;

        private bool _showroomActive;
        private Transform _showroomTarget;
        private float _showroomDistance = DefaultShowroomDistance;
        private float _showroomHeight = DefaultShowroomHeight;
        private float _showroomYawDeg = 212f;
        private float _showroomAutoOrbitDegPerSec;
        private Transform _anchorOverride;
        private float _anchorFov = 54f;

        public CameraViewMode ViewMode => _viewMode;
        public bool IsShowroomActive => _showroomActive;

        private void Awake()
        {
            _cam = GetComponent<Camera>();
            if (_cam == null)
            {
                _cam = Camera.main;
            }
            _currentChaseDistance = restChaseDistance;
            _smoothedClipDistance = restChaseDistance;
        }

        private void OnEnable()
        {
            if (targetCar != null)
            {
                targetCar.OnCameraToggleRequested += ToggleCameraMode;
            }
        }

        private void OnDisable()
        {
            if (targetCar != null)
            {
                targetCar.OnCameraToggleRequested -= ToggleCameraMode;
            }
        }

        public void SetTargetCar(ArcadeCarController car)
        {
            if (targetCar != null)
            {
                targetCar.OnCameraToggleRequested -= ToggleCameraMode;
            }
            targetCar = car;
            _hasChaseState = false;
            if (isActiveAndEnabled && targetCar != null)
            {
                targetCar.OnCameraToggleRequested += ToggleCameraMode;
            }
        }

        public void ToggleCameraMode()
        {
            SetCameraMode(_viewMode == CameraViewMode.Chase ? CameraViewMode.Hood : CameraViewMode.Chase);
        }

        public void SetCameraMode(CameraViewMode mode)
        {
            _viewMode = mode;
            if (mode == CameraViewMode.Chase && targetCar != null && !_showroomActive && _anchorOverride == null)
            {
                SnapToTarget();
            }
            else
            {
                _hasChaseState = false;
            }
        }

        public void SetShowroomMode(bool active, Transform orbitTarget, float distance, float height, float yawDeg)
        {
            _showroomActive = active;
            _anchorOverride = null;
            _showroomTarget = orbitTarget;
            _showroomDistance = active ? Mathf.Max(DefaultShowroomDistance, distance) : Mathf.Max(2.5f, distance);
            _showroomHeight = active ? Mathf.Min(1.28f, Mathf.Max(0.95f, height)) : height;
            _showroomYawDeg = yawDeg;
            _showroomAutoOrbitDegPerSec = 0f;
            _hasChaseState = false;
            if (active && _showroomTarget != null)
            {
                SnapToShowroom();
            }
        }

        private void SnapToShowroom()
        {
            if (_showroomTarget == null)
            {
                return;
            }

            float dist = Mathf.Max(DefaultShowroomDistance, _showroomDistance);
            float height = Mathf.Max(DefaultShowroomHeight, _showroomHeight);
            Quaternion orbit = Quaternion.Euler(0f, _showroomYawDeg, 0f);
            Vector3 targetPos = _showroomTarget.position + Vector3.up * ShowroomTargetHeight;
            Vector3 desiredPos = targetPos + orbit * new Vector3(0f, height, -dist);
            Vector3 lookDir = (targetPos - desiredPos).normalized;
            Vector3 camRight = Vector3.Cross(Vector3.up, lookDir).normalized;
            // Shift look target left so the car frames cleanly inside the open right pane of Vehicle Select.
            Vector3 framedTarget = targetPos - camRight * ShowroomFrameRightShift;
            transform.SetPositionAndRotation(desiredPos, Quaternion.LookRotation(framedTarget - desiredPos, Vector3.up));
            if (_cam != null)
            {
                _cam.fieldOfView = showroomFov;
            }
        }

        public void SetShowroomOrbitSpeed(float degPerSec)
        {
            _showroomAutoOrbitDegPerSec = degPerSec;
        }

        public void SetAnchorOverride(Transform anchor, float fov = 54f)
        {
            _anchorOverride = anchor;
            _anchorFov = fov;
            _showroomActive = anchor != null;
            _hasChaseState = false;
        }

        public void ApplyDrawDistance(float farClipPlane)
        {
            if (_cam != null)
            {
                _cam.farClipPlane = Mathf.Clamp(farClipPlane, 250f, 1200f);
            }
        }

        public void SetDynamicFovEnabled(bool enabled)
        {
            dynamicFovEnabled = enabled;
            if (!dynamicFovEnabled && _cam != null && !_showroomActive && _anchorOverride == null)
            {
                _cam.fieldOfView = _viewMode == CameraViewMode.Hood ? hoodBaseFov : chaseBaseFov;
            }
        }

        public void SnapToTarget()
        {
            if (targetCar == null)
            {
                return;
            }

            if (_viewMode == CameraViewMode.Hood)
            {
                ApplyHoodPose(out float hoodTargetFov);
                if (_cam != null)
                {
                    _cam.fieldOfView = hoodTargetFov;
                }
                _hasChaseState = false;
                return;
            }

            Transform carTr = targetCar.transform;
            Vector3 flatFwd = GetFlatForward(carTr);
            float speedT = ComputeSpeedFactor(targetCar.SpeedKmh);
            float targetDist = restChaseDistance + maxSpeedPullback * speedT;
            float targetHeight = chaseHeightOffset + ComputeSlopeLift(carTr);

            _currentChaseDistance = targetDist;
            _currentOffset = -flatFwd * targetDist + Vector3.up * targetHeight;
            _currentGroundLift = 0f;

            Vector3 pivot = carTr.position + Vector3.up * CollisionPivotHeight;
            Vector3 desiredPos = carTr.position + _currentOffset;
            _smoothedClipDistance = (desiredPos - pivot).magnitude;
            Vector3 safePos = ResolveCollisionAndGround(pivot, desiredPos, 1f, true);

            Vector3 lookTarget = carTr.position + flatFwd * lookAheadOffset + Vector3.up * lookTargetHeight;
            Vector3 lookDir = lookTarget - safePos;
            Quaternion lookRot = lookDir.sqrMagnitude > 1e-4f
                ? Quaternion.LookRotation(lookDir.normalized, Vector3.up)
                : Quaternion.LookRotation(flatFwd, Vector3.up);

            transform.SetPositionAndRotation(safePos, lookRot);
            if (_cam != null)
            {
                _cam.fieldOfView = ComputeChaseFov(speedT);
            }
            _hasChaseState = true;
        }

        private void LateUpdate()
        {
            if (_anchorOverride != null)
            {
                float udt = Time.unscaledDeltaTime;
                float blend = ExpAlpha(5f, udt);
                transform.position = Vector3.Lerp(transform.position, _anchorOverride.position, blend);
                transform.rotation = Quaternion.Slerp(transform.rotation, _anchorOverride.rotation, blend);
                UpdateFov(_anchorFov, udt);
                return;
            }

            if (_showroomActive && _showroomTarget != null)
            {
                UpdateShowroomCamera(Time.unscaledDeltaTime);
                return;
            }

            if (targetCar == null)
            {
                return;
            }

            float dt = Time.deltaTime;
            if (dt <= 1e-5f)
            {
                return;
            }

            if (_viewMode == CameraViewMode.Hood)
            {
                UpdateHoodCamera(dt);
            }
            else
            {
                UpdateChaseCamera(dt);
            }
        }

        private void UpdateShowroomCamera(float dt)
        {
            _showroomYawDeg += _showroomAutoOrbitDegPerSec * dt;
            float dist = Mathf.Max(DefaultShowroomDistance, _showroomDistance);
            float height = Mathf.Max(DefaultShowroomHeight, _showroomHeight);
            Quaternion orbit = Quaternion.Euler(0f, _showroomYawDeg, 0f);
            Vector3 targetPos = _showroomTarget.position + Vector3.up * ShowroomTargetHeight;
            Vector3 desiredPos = targetPos + orbit * new Vector3(0f, height, -dist);
            Vector3 lookDir = (targetPos - desiredPos).normalized;
            Vector3 camRight = Vector3.Cross(Vector3.up, lookDir).normalized;
            Vector3 framedTarget = targetPos - camRight * ShowroomFrameRightShift;

            transform.position = Vector3.Lerp(transform.position, desiredPos, ExpAlpha(4.5f, dt));
            Quaternion lookRot = Quaternion.LookRotation(framedTarget - transform.position, Vector3.up);
            transform.rotation = Quaternion.Slerp(transform.rotation, lookRot, ExpAlpha(5.5f, dt));
            UpdateFov(showroomFov, dt);
        }

        private void UpdateHoodCamera(float dt)
        {
            ApplyHoodPose(out float targetFov);
            UpdateFov(targetFov, dt);
        }

        private void ApplyHoodPose(out float targetFov)
        {
            Transform carTr = targetCar.transform;
            Vector3 pos = hoodAnchor != null
                ? hoodAnchor.position
                : carTr.TransformPoint(defaultHoodLocalOffset);
            Quaternion rot = hoodAnchor != null
                ? hoodAnchor.rotation
                : carTr.rotation * Quaternion.Euler(hoodPitchDeg, 0f, 0f);

            transform.SetPositionAndRotation(pos, rot);
            float speedT = ComputeSpeedFactor(targetCar.SpeedKmh);
            targetFov = dynamicFovEnabled
                ? Mathf.Lerp(hoodBaseFov, hoodMaxSpeedFov, speedT)
                : hoodBaseFov;
        }

        private void UpdateChaseCamera(float dt)
        {
            if (!_hasChaseState)
            {
                SnapToTarget();
                return;
            }

            float clampedDt = Mathf.Min(dt, 0.1f);
            Transform carTr = targetCar.transform;
            Vector3 carPos = carTr.position;
            Vector3 flatFwd = GetFlatForward(carTr);
            Vector3 flatRight = Vector3.Cross(Vector3.up, flatFwd).normalized;

            float speedT = ComputeSpeedFactor(targetCar.SpeedKmh);
            float targetDist = restChaseDistance + maxSpeedPullback * speedT;
            float targetHeight = chaseHeightOffset + ComputeSlopeLift(carTr);

            float longAlpha = ExpAlpha(longitudinalFollowRate, clampedDt);
            float latAlpha = ExpAlpha(lateralFollowRate, clampedDt);
            float vertAlpha = ExpAlpha(verticalFollowRate, clampedDt);

            _currentChaseDistance = Mathf.Lerp(_currentChaseDistance, targetDist, longAlpha);

            // Track offset in the car's flat yaw frame (not world position) so hard acceleration produces zero rubber-band lag.
            float relLong = Vector3.Dot(_currentOffset, flatFwd);
            float relLat = Vector3.Dot(_currentOffset, flatRight);
            float relVert = _currentOffset.y;

            if (relLong > 0f && Mathf.Abs(relLat) < 0.05f)
            {
                relLat = 0.05f;
            }

            relLong = Mathf.Lerp(relLong, -_currentChaseDistance, longAlpha);
            relLat = Mathf.Lerp(relLat, 0f, latAlpha);
            relVert = Mathf.Lerp(relVert, targetHeight, vertAlpha);

            Vector3 horizOffset = flatFwd * relLong + flatRight * relLat;
            float horizLen = horizOffset.magnitude;
            if (horizLen > 1e-4f)
            {
                horizOffset = (horizOffset / horizLen) * _currentChaseDistance;
            }
            else
            {
                horizOffset = -flatFwd * _currentChaseDistance;
            }

            _currentOffset = horizOffset + Vector3.up * relVert;
            Vector3 pivot = carPos + Vector3.up * CollisionPivotHeight;
            Vector3 desiredPos = carPos + _currentOffset;
            Vector3 safePos = ResolveCollisionAndGround(pivot, desiredPos, clampedDt, false);

            transform.position = safePos;

            Vector3 lookTarget = carPos + flatFwd * lookAheadOffset + Vector3.up * lookTargetHeight;
            Vector3 lookDir = lookTarget - safePos;
            if (lookDir.sqrMagnitude > 1e-4f)
            {
                Quaternion desiredRot = Quaternion.LookRotation(lookDir.normalized, Vector3.up);
                transform.rotation = Quaternion.Slerp(transform.rotation, desiredRot, ExpAlpha(rotationFollowRate, clampedDt));
            }

            UpdateFov(ComputeChaseFov(speedT), clampedDt);
        }

        private Vector3 ResolveCollisionAndGround(Vector3 pivot, Vector3 desiredPos, float dt, bool snap)
        {
            Vector3 toDesired = desiredPos - pivot;
            float fullDist = toDesired.magnitude;
            if (fullDist < 0.05f)
            {
                return desiredPos;
            }

            Vector3 dir = toDesired / fullDist;
            float obstacleDist = fullDist;
            int hitCount = Physics.SphereCastNonAlloc(
                pivot,
                CameraCollisionRadius,
                dir,
                _hitBuffer,
                fullDist,
                collisionMask,
                QueryTriggerInteraction.Ignore);

            for (int i = 0; i < hitCount; i++)
            {
                RaycastHit hit = _hitBuffer[i];
                if (IsIgnoredCollider(hit.collider))
                {
                    continue;
                }
                // Unity reports zero distance and zero point when the cast starts overlapping a collider.
                if (hit.distance <= 0.001f && hit.point == Vector3.zero)
                {
                    continue;
                }
                if (hit.distance < obstacleDist)
                {
                    obstacleDist = hit.distance;
                }
            }

            float targetClipDist = obstacleDist < fullDist
                ? Mathf.Max(MinCollisionDistance, obstacleDist - CollisionPadding)
                : fullDist;
            targetClipDist = Mathf.Min(targetClipDist, fullDist);

            if (snap || targetClipDist < _smoothedClipDistance)
            {
                _smoothedClipDistance = targetClipDist;
            }
            else
            {
                _smoothedClipDistance = Mathf.Lerp(_smoothedClipDistance, targetClipDist, ExpAlpha(CollisionRecoverRate, dt));
            }
            _smoothedClipDistance = Mathf.Min(_smoothedClipDistance, fullDist);

            Vector3 resolvedPos = pivot + dir * _smoothedClipDistance;

            Vector3 groundOrigin = resolvedPos + Vector3.up * GroundProbeAbove;
            int groundHits = Physics.RaycastNonAlloc(
                groundOrigin,
                Vector3.down,
                _hitBuffer,
                GroundProbeLength,
                collisionMask,
                QueryTriggerInteraction.Ignore);

            bool foundGround = false;
            float highestGroundY = float.NegativeInfinity;
            for (int i = 0; i < groundHits; i++)
            {
                RaycastHit hit = _hitBuffer[i];
                if (IsIgnoredCollider(hit.collider))
                {
                    continue;
                }
                if (hit.normal.y < MinGroundNormalY || hit.point.y > resolvedPos.y + GroundHitMaxAboveCamera)
                {
                    continue;
                }
                if (hit.point.y > highestGroundY)
                {
                    highestGroundY = hit.point.y;
                    foundGround = true;
                }
            }

            float requiredLift = foundGround
                ? Mathf.Max(0f, (highestGroundY + MinGroundClearance) - resolvedPos.y)
                : 0f;

            if (snap || requiredLift > _currentGroundLift)
            {
                _currentGroundLift = requiredLift;
            }
            else
            {
                _currentGroundLift = Mathf.Lerp(_currentGroundLift, requiredLift, ExpAlpha(CollisionRecoverRate, dt));
            }

            resolvedPos.y += _currentGroundLift;
            return resolvedPos;
        }

        private bool IsIgnoredCollider(Collider col)
        {
            if (col == null || col.isTrigger)
            {
                return true;
            }
            if (targetCar != null && col.transform.IsChildOf(targetCar.transform))
            {
                return true;
            }

            string objName = col.name;
            return objName.IndexOf("Guardrail", StringComparison.OrdinalIgnoreCase) >= 0
                || objName.IndexOf("Barrier", StringComparison.OrdinalIgnoreCase) >= 0
                || objName.IndexOf("Bariyer", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private float ComputeSpeedFactor(float speedKmh)
        {
            float t = Mathf.Clamp01(speedKmh / Mathf.Max(1f, fovReferenceSpeedKmh));
            return t * t * (3f - 2f * t);
        }

        private float ComputeChaseFov(float speedT)
        {
            return dynamicFovEnabled
                ? Mathf.Lerp(chaseBaseFov, chaseMaxSpeedFov, speedT)
                : chaseBaseFov;
        }

        private static float ComputeSlopeLift(Transform carTr)
        {
            return Mathf.Clamp(-carTr.forward.y * 2.2f, -0.25f, 0.85f);
        }

        private static Vector3 GetFlatForward(Transform carTr)
        {
            Vector3 flatFwd = Vector3.ProjectOnPlane(carTr.forward, Vector3.up);
            return flatFwd.sqrMagnitude > 1e-4f ? flatFwd.normalized : Vector3.forward;
        }

        private static float ExpAlpha(float rate, float dt)
        {
            return 1f - Mathf.Exp(-rate * dt);
        }

        private void UpdateFov(float targetFov, float dt)
        {
            if (_cam == null)
            {
                return;
            }
            _cam.fieldOfView = Mathf.Lerp(_cam.fieldOfView, targetFov, ExpAlpha(fovSmoothRate, dt));
        }
    }
}
