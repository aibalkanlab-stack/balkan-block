using System;
using UnityEngine;

namespace BalkanBlock.Core
{
    [Serializable]
    public sealed class SettingsModel
    {
        public float Sensitivity = 1f;
        public float Volume = 0.75f;
        public float FieldOfView = 78f;
        public int QualityLevel = 1;
        public bool InvertY;
        public bool ShowFps = true;
        public bool ReduceMotion;
        public int FrameLimit = 120;

        public void Clamp()
        {
            Sensitivity = Mathf.Clamp(Sensitivity, 0.2f, 3f);
            Volume = Mathf.Clamp01(Volume);
            FieldOfView = Mathf.Clamp(FieldOfView, 65f, 105f);
            QualityLevel = Mathf.Clamp(QualityLevel, 0, 2);
            FrameLimit = Mathf.Clamp(FrameLimit, 0, 240);
        }
    }

    public static class SettingsStore
    {
        private const string Key = "balkanblock.settings.v1";

        public static SettingsModel Load()
        {
            SettingsModel settings = new SettingsModel();
            try
            {
                string json = PlayerPrefs.GetString(Key, string.Empty);
                if (!string.IsNullOrEmpty(json))
                {
                    JsonUtility.FromJsonOverwrite(json, settings);
                }
            }
            catch (Exception exception)
            {
                Debug.LogWarning($"Podesavanja nisu procitana: {exception.Message}");
            }

            settings.Clamp();
            return settings;
        }

        public static void Save(SettingsModel settings)
        {
            settings.Clamp();
            PlayerPrefs.SetString(Key, JsonUtility.ToJson(settings));
            PlayerPrefs.Save();
        }

        public static void Apply(SettingsModel settings)
        {
            settings.Clamp();
            AudioListener.volume = settings.Volume;
            int qualityLevel = settings.QualityLevel switch
            {
                0 => 0,
                1 => 3,
                _ => 4
            };
            if (Application.platform == RuntimePlatform.WebGLPlayer)
            {
                qualityLevel = Mathf.Min(qualityLevel, 3);
            }

            QualitySettings.SetQualityLevel(qualityLevel, true);
            QualitySettings.vSyncCount = 0;
            QualitySettings.antiAliasing = settings.QualityLevel == 2 && Application.platform != RuntimePlatform.WebGLPlayer
                ? 4
                : settings.QualityLevel == 1 ? 2 : 0;
            Application.targetFrameRate = settings.FrameLimit <= 0 ? -1 : settings.FrameLimit;
        }
    }
}
