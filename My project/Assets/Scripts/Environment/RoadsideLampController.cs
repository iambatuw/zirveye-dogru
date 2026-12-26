using UnityEngine;

namespace ZirveyeDogru.Environment
{
    public class RoadsideLampController : MonoBehaviour
    {
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        public Light[] lampLights;
        public Renderer[] bulbRenderers;
        public Color emissionColor = new Color(1.0f, 0.79f, 0.48f, 1.0f);
        public float maxLightIntensity = 1.8f;
        public float maxEmissionIntensity = 2.6f;

        private MaterialPropertyBlock _propertyBlock;

        public float CurrentFactor { get; private set; }

        private void Awake()
        {
            _propertyBlock = new MaterialPropertyBlock();
            SetLit(0f);
        }

        public void SetLit(float factor01)
        {
            CurrentFactor = Mathf.Clamp01(factor01);
            bool active = CurrentFactor > 0.01f;

            if (lampLights != null)
            {
                float intensity = maxLightIntensity * CurrentFactor;
                for (int i = 0; i < lampLights.Length; i++)
                {
                    Light lamp = lampLights[i];
                    if (lamp == null)
                        continue;

                    lamp.enabled = active;
                    lamp.intensity = intensity;
                }
            }

            if (bulbRenderers != null)
            {
                if (_propertyBlock == null)
                    _propertyBlock = new MaterialPropertyBlock();

                Color emissive = emissionColor * (maxEmissionIntensity * CurrentFactor);
                for (int i = 0; i < bulbRenderers.Length; i++)
                {
                    Renderer rend = bulbRenderers[i];
                    if (rend == null)
                        continue;

                    rend.GetPropertyBlock(_propertyBlock);
                    _propertyBlock.SetColor(EmissionColorId, emissive);
                    rend.SetPropertyBlock(_propertyBlock);
                }
            }
        }
    }
}
