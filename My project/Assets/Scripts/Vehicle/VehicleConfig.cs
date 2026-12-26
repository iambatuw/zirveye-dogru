using UnityEngine;

namespace ZirveyeDogru.Vehicle
{
    [CreateAssetMenu(menuName = "ZirveyeDogru/Vehicle Config")]
    public class VehicleConfig : ScriptableObject
    {
        public string vehicleId = "alpin_gt";
        public string displayName = "Alpin GT";
        public string drivetrainLabel = "RWD";
        public string aeroVariant = "gt";
        public string summary = "Dengeli arka itişli grand tourer.";

        public float massKg = 1380f;
        public float peakTorqueNm = 620f;
        public float maxRpm = 8200f;
        public float idleRpm = 950f;
        public float topSpeedKmh = 278f;
        public float[] gearRatios = { 3.35f, 2.25f, 1.62f, 1.24f, 0.98f, 0.80f };
        public float finalDrive = 3.55f;
        public float frontDriveBias = 0f;

        public float baseLateralGrip = 1.26f;
        public float snowGripRetention = 0.48f;
        public float maxSteerAngle = 32f;
        public float downforceCoefficient = 1.35f;
        public float suspensionSpring = 42000f;
        public float suspensionDamper = 5600f;
        public float brakeTorque = 4200f;

        public Color defaultPaintColor = new Color(0.85f, 0.23f, 0.12f, 1f);

        public AnimationCurve torqueCurve = new AnimationCurve(
            new Keyframe(0.00f, 0.58f),
            new Keyframe(0.20f, 0.80f),
            new Keyframe(0.45f, 0.96f),
            new Keyframe(0.70f, 1.00f),
            new Keyframe(0.90f, 0.92f),
            new Keyframe(1.00f, 0.82f));

        public float EvaluateTorqueNm(float rpm)
        {
            float range = Mathf.Max(1f, maxRpm - idleRpm);
            float normalized = Mathf.Clamp01((rpm - idleRpm) / range);

            float factor;
            if (torqueCurve != null && torqueCurve.length > 0)
            {
                factor = Mathf.Max(0.48f, torqueCurve.Evaluate(normalized));
            }
            else
            {
                float peakDist = normalized - 0.70f;
                factor = Mathf.Clamp(1f - peakDist * peakDist * 0.95f, 0.58f, 1f);
            }

            return peakTorqueNm * factor;
        }
    }
}
