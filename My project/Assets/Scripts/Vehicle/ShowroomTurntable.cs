using UnityEngine;

namespace ZirveyeDogru.Vehicle
{
    public class ShowroomTurntable : MonoBehaviour
    {
        [SerializeField] private float rotationSpeedDegPerSec = 11f;
        [SerializeField] private bool activeOnStart;
        [SerializeField] private Light[] accentLights;

        private Quaternion _initialRotation;
        private bool _isActive;

        public bool IsActive => _isActive;

        private void Awake()
        {
            _initialRotation = transform.localRotation;
            SetActive(activeOnStart);
        }

        private void Update()
        {
            if (!_isActive)
            {
                return;
            }

            transform.Rotate(Vector3.up, rotationSpeedDegPerSec * Time.unscaledDeltaTime, Space.Self);
        }

        public void SetActive(bool active)
        {
            _isActive = active;
            if (accentLights != null)
            {
                for (int i = 0; i < accentLights.Length; i++)
                {
                    if (accentLights[i] != null)
                    {
                        accentLights[i].enabled = active;
                    }
                }
            }
        }

        public void ResetAngle()
        {
            transform.localRotation = _initialRotation;
        }
    }
}
