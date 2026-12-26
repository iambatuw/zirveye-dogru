using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace ZirveyeDogru.Core
{
    [Serializable]
    public class GameSettings
    {
        private const string PrefsKey = "ZirveyeDogru.Settings.v2";

        public int qualityIndex = 1;
        public float renderScale = 0.90f;
        public int targetFps = 60;
        public bool dynamicFovEnabled = true;
        public float drawDistance = 600f;
        public bool motionBlurEnabled = false;
        public bool fullscreen = true;
        public float masterVolume = 0.85f;
        public float musicVolume = 0.65f;
        public float sfxVolume = 0.85f;
        public float steerSensitivity = 1.0f;
        public float gamepadDeadzone = 0.12f;
        public bool autoHeadlights = true;

        public event Action OnSettingsChanged;

        public static GameSettings Load()
        {
            if (PlayerPrefs.HasKey(PrefsKey))
            {
                string json = PlayerPrefs.GetString(PrefsKey, string.Empty);
                if (!string.IsNullOrEmpty(json))
                {
                    try
                    {
                        GameSettings loaded = JsonUtility.FromJson<GameSettings>(json);
                        if (loaded != null)
                        {
                            loaded.ClampValues();
                            return loaded;
                        }
                    }
                    catch (ArgumentException)
                    {
                    }
                }
            }

            var defaults = new GameSettings();
            defaults.ClampValues();
            return defaults;
        }

        public void Save()
        {
            ClampValues();
            string json = JsonUtility.ToJson(this);
            PlayerPrefs.SetString(PrefsKey, json);
            PlayerPrefs.Save();
        }

        public void Apply()
        {
            ClampValues();

            string[] qualityNames = QualitySettings.names;
            if (qualityNames != null && qualityNames.Length > 0)
            {
                int targetQuality = Mathf.Clamp(qualityIndex, 0, qualityNames.Length - 1);
                if (QualitySettings.GetQualityLevel() != targetQuality)
                {
                    QualitySettings.SetQualityLevel(targetQuality, true);
                }
            }

            // Apply frame pacing after SetQualityLevel so the quality preset cannot overwrite vSyncCount.
#if UNITY_WEBGL && !UNITY_EDITOR
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
#else
            QualitySettings.vSyncCount = targetFps > 0 ? 0 : 1;
            Application.targetFrameRate = targetFps > 0 ? targetFps : -1;
#endif

            ApplyRenderPipelineSettings();

#if !UNITY_WEBGL || UNITY_EDITOR
            if (Screen.fullScreen != fullscreen)
            {
                Screen.fullScreen = fullscreen;
            }
#endif

            AudioListener.volume = masterVolume;

            Camera mainCam = Camera.main;
            if (mainCam != null)
            {
                mainCam.farClipPlane = drawDistance;
            }

            OnSettingsChanged?.Invoke();
        }

        private void ApplyRenderPipelineSettings()
        {
            UniversalRenderPipelineAsset urpAsset = QualitySettings.renderPipeline as UniversalRenderPipelineAsset
                ?? GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (urpAsset == null)
            {
                return;
            }

            if (!Mathf.Approximately(urpAsset.renderScale, renderScale))
            {
                urpAsset.renderScale = renderScale;
            }

            float targetShadowDistance;
            int targetCascadeCount;
            switch (qualityIndex)
            {
                case 0:
                    targetShadowDistance = 45f;
                    targetCascadeCount = 1;
                    break;
                case 2:
                    targetShadowDistance = 130f;
                    targetCascadeCount = 3;
                    break;
                default:
                    targetShadowDistance = 85f;
                    targetCascadeCount = 2;
                    break;
            }

            if (!Mathf.Approximately(urpAsset.shadowDistance, targetShadowDistance))
            {
                urpAsset.shadowDistance = targetShadowDistance;
            }
            if (urpAsset.shadowCascadeCount != targetCascadeCount)
            {
                urpAsset.shadowCascadeCount = targetCascadeCount;
            }
        }

        private void ClampValues()
        {
            qualityIndex = Mathf.Clamp(qualityIndex, 0, 2);

            if (float.IsNaN(renderScale) || float.IsInfinity(renderScale) || renderScale <= 0f)
            {
                renderScale = 0.90f;
            }
            renderScale = Mathf.Clamp(renderScale, 0.65f, 1.00f);

            if (targetFps <= 0)
            {
                targetFps = 0;
            }
            else if (targetFps < 30)
            {
                targetFps = 30;
            }
            else if (targetFps > 240)
            {
                targetFps = 240;
            }

            if (float.IsNaN(drawDistance) || float.IsInfinity(drawDistance))
            {
                drawDistance = 600f;
            }
            drawDistance = Mathf.Clamp(drawDistance, 250f, 1200f);

            masterVolume = Mathf.Clamp01(masterVolume);
            musicVolume = Mathf.Clamp01(musicVolume);
            sfxVolume = Mathf.Clamp01(sfxVolume);
            steerSensitivity = Mathf.Clamp(steerSensitivity, 0.5f, 1.8f);
            gamepadDeadzone = Mathf.Clamp(gamepadDeadzone, 0.02f, 0.35f);
        }
    }
}
