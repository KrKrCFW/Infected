using System;
using UnityEngine;

namespace Infected
{
    /// <summary>
    /// Single owner of persisted player settings. Loaded once before any scene object runs
    /// (RuntimeInitializeOnLoadMethod BeforeSceneLoad) so every consumer reads a valid value.
    /// Every setter clamps, writes the PlayerPrefs key immediately, and raises Changed only when the
    /// clamped value actually moved. PlayerPrefs.Save() is deliberately not called per slider tick:
    /// PauseMenu saves on close, ResetToDefaults saves immediately, and OnApplicationQuit flushes.
    /// </summary>
    public static class GameSettings
    {
        public const string KeyMouseSensitivity = "infected.settings.mouseSensitivity";
        public const string KeyInvertY = "infected.settings.invertY";
        public const string KeyFieldOfView = "infected.settings.fov";
        public const string KeySfxVolume = "infected.settings.sfxVolume";

        public const float DefaultMouseSensitivity = 2.1f;   // matches FirstPersonController serialized default
        public const float MinMouseSensitivity = 0.5f;
        public const float MaxMouseSensitivity = 5.0f;
        public const float MouseSensitivityStep = 0.05f;

        public const bool DefaultInvertY = false;

        public const float DefaultFieldOfView = 70f;         // matches the scene builder camera.fieldOfView
        public const float MinFieldOfView = 60f;
        public const float MaxFieldOfView = 100f;
        public const float FieldOfViewStep = 1f;

        public const float DefaultSfxVolume = 0.70f;
        public const float MinSfxVolume = 0f;
        public const float MaxSfxVolume = 1f;
        public const float SfxVolumeStep = 0.01f;

        /// <summary>Normalized mouse look sensitivity (0.5 .. 5.0). Read by FirstPersonController.</summary>
        public static float MouseSensitivity { get; private set; } = DefaultMouseSensitivity;
        /// <summary>When true, mouse-up looks down (pitch input sign flips).</summary>
        public static bool InvertY { get; private set; } = DefaultInvertY;
        /// <summary>Vertical field of view in degrees (60 .. 100). Applied to the player camera.</summary>
        public static float FieldOfView { get; private set; } = DefaultFieldOfView;
        /// <summary>Normalized SFX volume (0 .. 1). Mirrored to AudioListener.volume and raised on SfxVolumeChanged.</summary>
        public static float SfxVolume { get; private set; } = DefaultSfxVolume;
        /// <summary>True once Load() has run at least once this play session.</summary>
        public static bool Loaded { get; private set; }

        /// <summary>Fired after any value changes (setter, reset, load).</summary>
        public static event Action Changed;

        /// <summary>Fired with the new normalized volume after SFX volume changes (setter, reset, load).</summary>
        public static event Action<float> SfxVolumeChanged;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            // Domain-reload-disabled safety: wipe static state and event subscribers between Play sessions.
            Loaded = false;
            Changed = null;
            SfxVolumeChanged = null;
            MouseSensitivity = DefaultMouseSensitivity;
            InvertY = DefaultInvertY;
            FieldOfView = DefaultFieldOfView;
            SfxVolume = DefaultSfxVolume;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        public static void Load()
        {
            MouseSensitivity = ReadFloat(KeyMouseSensitivity, DefaultMouseSensitivity, MinMouseSensitivity, MaxMouseSensitivity);
            InvertY = PlayerPrefs.GetInt(KeyInvertY, DefaultInvertY ? 1 : 0) != 0;
            FieldOfView = ReadFloat(KeyFieldOfView, DefaultFieldOfView, MinFieldOfView, MaxFieldOfView);
            SfxVolume = ReadFloat(KeySfxVolume, DefaultSfxVolume, MinSfxVolume, MaxSfxVolume);
            Loaded = true;

            AudioListener.volume = SfxVolume;
            Changed?.Invoke();
            SfxVolumeChanged?.Invoke(SfxVolume);
        }

        public static void SetMouseSensitivity(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return;
            value = Mathf.Clamp(value, MinMouseSensitivity, MaxMouseSensitivity);
            if (Mathf.Approximately(value, MouseSensitivity)) return;

            MouseSensitivity = value;
            PlayerPrefs.SetFloat(KeyMouseSensitivity, value);
            Changed?.Invoke();
        }

        public static void SetInvertY(bool value)
        {
            if (value == InvertY) return;

            InvertY = value;
            PlayerPrefs.SetInt(KeyInvertY, value ? 1 : 0);
            Changed?.Invoke();
        }

        public static void SetFieldOfView(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return;
            value = Mathf.Clamp(value, MinFieldOfView, MaxFieldOfView);
            if (Mathf.Approximately(value, FieldOfView)) return;

            FieldOfView = value;
            PlayerPrefs.SetFloat(KeyFieldOfView, value);
            Changed?.Invoke();
        }

        public static void SetSfxVolume(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return;
            value = Mathf.Clamp(value, MinSfxVolume, MaxSfxVolume);
            if (Mathf.Approximately(value, SfxVolume)) return;

            SfxVolume = value;
            PlayerPrefs.SetFloat(KeySfxVolume, value);
            AudioListener.volume = value;
            Changed?.Invoke();
            SfxVolumeChanged?.Invoke(value);
        }

        /// <summary>Restores every setting to its default, writes all four keys and raises events once. Caller saves.</summary>
        public static void ResetToDefaults()
        {
            MouseSensitivity = DefaultMouseSensitivity;
            InvertY = DefaultInvertY;
            FieldOfView = DefaultFieldOfView;
            SfxVolume = DefaultSfxVolume;

            PlayerPrefs.SetFloat(KeyMouseSensitivity, DefaultMouseSensitivity);
            PlayerPrefs.SetInt(KeyInvertY, DefaultInvertY ? 1 : 0);
            PlayerPrefs.SetFloat(KeyFieldOfView, DefaultFieldOfView);
            PlayerPrefs.SetFloat(KeySfxVolume, DefaultSfxVolume);

            AudioListener.volume = SfxVolume;
            Changed?.Invoke();
            SfxVolumeChanged?.Invoke(SfxVolume);
        }

        public static void Save()
        {
            PlayerPrefs.Save();
        }

        /// <summary>Scales an AudioSource against the persisted SFX volume. Future audio managers can call this on SfxVolumeChanged.</summary>
        public static void ApplySourceVolume(AudioSource source, float baseVolume)
        {
            if (source == null) return;
            source.volume = Mathf.Clamp01(baseVolume) * SfxVolume;
        }

        private static float ReadFloat(string key, float fallback, float min, float max)
        {
            float value = PlayerPrefs.GetFloat(key, fallback);
            if (float.IsNaN(value) || float.IsInfinity(value)) value = fallback;
            return Mathf.Clamp(value, min, max);
        }
    }
}
