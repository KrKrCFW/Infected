using System;
using UnityEngine;

namespace Infected
{
    /// <summary>
    /// Scene-owned procedural SFX player. Builds the 16 clips once on first ready pass and reuses a
    /// fixed pool of 2D AudioSources; no Update, no per-frame allocation, no external assets.
    /// When GameSettings is loaded, GameSettings.SfxVolume is the single master volume: it drives
    /// AudioListener.volume, this director keeps its source master at 1.0, and mirrors the value
    /// through SfxVolumeChanged so Sfx.Volume/SfxDirector.MasterVolume stay in sync without double scaling.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SfxDirector : MonoBehaviour
    {
        public const int DefaultMaxVoices = 8;
        public const int MaxVoicesHardCap = 16;

        private const float DefaultMasterVolume = 0.7f;
        private const double MinRetriggerSeconds = 0.025;
        private const float MinPitch = 0.5f;
        private const float MaxPitch = 2.0f;
        private const string VoiceNamePrefix = "SfxVoice_";

        [SerializeField, Range(0f, 1f)] private float masterVolume = DefaultMasterVolume;
        [SerializeField, Range(1, 16)] private int maxVoices = DefaultMaxVoices;

        private AudioClip[] clips;
        // True for slots backed by SfxSynth fallback clips (owned/destroyable); false for imported WAV assets.
        private bool[] generatedClips;
        private AudioSource[] voices;
        private double[] voiceStartedAt;
        private double[] lastPlayedAt;
        private int nextVoice;
        private bool ready;
        private bool muted;
        private bool initFailed;
        private bool useGameSettingsVolume;
        private float settingsVolume = 1f;
        private bool subscribedToSettings;

        public static SfxDirector Instance { get; private set; }
        public static bool IsQuitting { get; private set; }

        /// <summary>Master SFX volume, 0..1. With GameSettings active this is GameSettings.SfxVolume (persisted).</summary>
        public float MasterVolume
        {
            get { return useGameSettingsVolume ? settingsVolume : SanitizeVolume(masterVolume); }
            set
            {
                float clamped = SanitizeVolume(value);
                if (useGameSettingsVolume)
                {
                    GameSettings.SetSfxVolume(clamped);
                    settingsVolume = Mathf.Clamp01(GameSettings.SfxVolume);
                }
                else
                {
                    masterVolume = clamped;
                }
            }
        }

        public bool Muted
        {
            get { return muted; }
            set { muted = value; }
        }

        public int MaxVoices
        {
            get { return Mathf.Clamp(maxVoices, 1, MaxVoicesHardCap); }
        }

        public int ActiveVoiceCount
        {
            get
            {
                if (voices == null) return 0;
                int count = 0;
                for (int i = 0; i < voices.Length; i++)
                {
                    AudioSource voice = voices[i];
                    if (voice != null && voice.isPlaying) count++;
                }
                return count;
            }
        }

        public bool Ready
        {
            get { return ready && clips != null && voices != null && voices.Length > 0; }
        }

        // Source-level master. With GameSettings active the listener carries the master volume, so the
        // source stays at 1.0 and the user's slider is never applied twice.
        private float SourceMasterVolume
        {
            get { return useGameSettingsVolume ? 1f : SanitizeVolume(masterVolume); }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            // Domain-reload-disabled safety: a stale wrapper from the previous Play session must never survive.
            Instance = null;
            IsQuitting = false;
        }

        private void Awake()
        {
            IsQuitting = false;
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }

            Instance = this;

            InitializeSettingsHook();
            EnsureReady();
        }

        /// <summary>
        /// Idempotent so Play() called before Awake still resolves the settings volume before building audio.
        /// </summary>
        private void InitializeSettingsHook()
        {
            if (subscribedToSettings) return;

            useGameSettingsVolume = GameSettings.Loaded;
            settingsVolume = useGameSettingsVolume ? Mathf.Clamp01(GameSettings.SfxVolume) : SanitizeVolume(masterVolume);

            GameSettings.SfxVolumeChanged -= HandleGameSettingsVolumeChanged;
            GameSettings.SfxVolumeChanged += HandleGameSettingsVolumeChanged;
            subscribedToSettings = true;
        }

        private void OnDestroy()
        {
            if (subscribedToSettings)
            {
                GameSettings.SfxVolumeChanged -= HandleGameSettingsVolumeChanged;
                subscribedToSettings = false;
            }

            if (Instance == this) Instance = null;

            if (voices != null)
            {
                for (int i = 0; i < voices.Length; i++)
                {
                    if (voices[i] != null) voices[i].Stop();
                }
            }

            if (clips != null)
            {
                for (int i = 0; i < clips.Length; i++)
                {
                    AudioClip clip = clips[i];
                    if (clip == null) continue;
                    // Imported WAV assets are shared Resources assets; only destroy synth fallbacks we created.
                    if (generatedClips != null && i < generatedClips.Length && !generatedClips[i]) continue;
                    if (Application.isPlaying) Destroy(clip);
                    else DestroyImmediate(clip);
                }
            }

            clips = null;
            generatedClips = null;
            voices = null;
            voiceStartedAt = null;
            lastPlayedAt = null;
            nextVoice = 0;
            ready = false;
        }

        private void OnApplicationQuit()
        {
            IsQuitting = true;
        }

        private void OnValidate()
        {
            if (float.IsNaN(masterVolume) || float.IsInfinity(masterVolume)) masterVolume = DefaultMasterVolume;
            masterVolume = Mathf.Clamp01(masterVolume);
            maxVoices = Mathf.Clamp(maxVoices, 1, MaxVoicesHardCap);
        }

        private void HandleGameSettingsVolumeChanged(float volume)
        {
            useGameSettingsVolume = true;
            settingsVolume = SanitizeVolume(volume);
        }

        /// <summary>Fire-and-forget 2D one-shot. Never throws, never allocates after the pool is built.</summary>
        public void Play(SfxId id, float volumeScale = 1f, float pitch = 1f)
        {
            if (!ready) EnsureReady();
            if (!ready || muted) return;

            int slot = (int)id;
            if (slot < 0 || slot >= clips.Length) return;

            AudioClip clip = clips[slot];
            if (clip == null) return;

            float master = useGameSettingsVolume ? settingsVolume : SanitizeVolume(masterVolume);
            if (master <= 0f) return;

            float scale = SanitizeVolume(volumeScale);
            if (scale <= 0f) return;

            float volume = SourceMasterVolume * scale;
            if (volume <= 0f) return;

            if (AudioListener.pause) return;

            double now = Time.unscaledTimeAsDouble;
            if (now - lastPlayedAt[slot] < MinRetriggerSeconds) return;
            lastPlayedAt[slot] = now;

            int chosen = -1;
            for (int i = 0; i < voices.Length; i++)
            {
                int candidate = (nextVoice + i) % voices.Length;
                AudioSource voice = voices[candidate];
                if (voice != null && !voice.isPlaying)
                {
                    chosen = candidate;
                    break;
                }
            }

            if (chosen < 0)
            {
                chosen = 0;
                double oldest = voiceStartedAt[0];
                for (int i = 1; i < voiceStartedAt.Length; i++)
                {
                    if (voiceStartedAt[i] < oldest)
                    {
                        oldest = voiceStartedAt[i];
                        chosen = i;
                    }
                }
            }

            nextVoice = (chosen + 1) % voices.Length;

            AudioSource target = voices[chosen];
            if (target == null) return;

            if (float.IsNaN(pitch) || float.IsInfinity(pitch)) pitch = 1f;

            target.Stop();
            target.clip = clip;
            target.volume = volume;
            target.pitch = Mathf.Clamp(pitch, MinPitch, MaxPitch);
            voiceStartedAt[chosen] = now;
            target.Play();
        }

        /// <summary>Builds the clip cache and voice pool now instead of on the first Play.</summary>
        public void Preload()
        {
            EnsureReady();
        }

        /// <summary>Returns the cached clip for diagnostics/tests without building anything, or null.</summary>
        public AudioClip GetClip(SfxId id)
        {
            if (!ready || clips == null) return null;
            int slot = (int)id;
            if (slot < 0 || slot >= clips.Length) return null;
            return clips[slot];
        }

        private void EnsureReady()
        {
            if (ready || initFailed || !Application.isPlaying || Application.isBatchMode || IsQuitting) return;

            InitializeSettingsHook();

            try
            {
                EnsureClips();
                EnsureVoices();
            }
            catch (Exception exception)
            {
                initFailed = true;
                ready = false;
                Debug.LogWarning("[SfxDirector] Audio initialisation failed: " + exception.Message);
                return;
            }

            ready = clips != null && voices != null && voices.Length > 0;
        }

        /// <summary>
        /// Imported WAV clip name (under Resources/Audio/SFX/) for each SfxId slot that has a real
        /// asset; null keeps the SfxSynth procedural clip. Enum order is unchanged.
        /// </summary>
        private static string ImportedClipName(SfxId id)
        {
            switch (id)
            {
                case SfxId.TaskComplete: return "SFX_TaskComplete";
                case SfxId.ContaminationStab: return "SFX_Contamination";
                case SfxId.HoldTick: return "SFX_HoldTick";
                case SfxId.HoldComplete: return "SFX_HoldComplete";
                case SfxId.UiOpen: return "SFX_UiOpen";
                case SfxId.UiClose: return "SFX_UiClose";
                case SfxId.WireConnect: return "SFX_WireConnect";
                case SfxId.ErrorBuzz: return "SFX_ErrorBuzz";
                case SfxId.VentEnter: return "SFX_VentEnter";
                case SfxId.VentTravel: return "SFX_VentTravel";
                case SfxId.VentExit: return "SFX_VentExit";
                case SfxId.ItemPickup: return "SFX_ItemPickup";
                case SfxId.RoleSwitch: return "SFX_RoleSwitch";
                case SfxId.WinStinger: return "SFX_WinStinger";
                case SfxId.LoseStinger: return "SFX_LoseStinger";
                case SfxId.FlashlightClick: return "SFX_FlashlightClick";
                default: return null;
            }
        }

        private void EnsureClips()
        {
            if (clips != null) return;

            int count = (int)SfxId.Count;
            AudioClip[] built = new AudioClip[count];
            bool[] generated = new bool[count];
            int importedCount = 0;
            int fallbackCount = 0;

            for (int i = 0; i < count; i++)
            {
                SfxId id = (SfxId)i;
                string resourceName = ImportedClipName(id);
                AudioClip imported = resourceName != null ? AudioAssetLibrary.LoadClip(resourceName) : null;
                if (imported != null)
                {
                    built[i] = imported;
                    generated[i] = false;
                    importedCount++;
                    continue;
                }

                // SfxSynth is only the safe fallback when the real WAV failed to load or has no slot.
                try
                {
                    built[i] = SfxSynth.Create(id);
                    generated[i] = built[i] != null;
                    if (built[i] == null)
                    {
                        Debug.LogWarning("[SfxDirector] Failed to synthesize fallback clip " + id + ".");
                    }
                    else
                    {
                        fallbackCount++;
                    }
                }
                catch (Exception exception)
                {
                    built[i] = null;
                    generated[i] = false;
                    Debug.LogWarning("[SfxDirector] Failed to synthesize fallback clip " + id + ": " + exception.Message);
                }
            }

            clips = built;
            generatedClips = generated;
            if (importedCount > 0)
            {
                Debug.Log("[SfxDirector] Loaded " + importedCount + " imported WAV clip(s); " + fallbackCount + " SfxSynth fallback(s).");
            }
            lastPlayedAt = new double[count];
            for (int i = 0; i < count; i++) lastPlayedAt[i] = double.NegativeInfinity;
        }

        private void EnsureVoices()
        {
            if (voices != null) return;

            int count = MaxVoices;
            AudioSource[] builtVoices = new AudioSource[count];
            double[] builtStartedAt = new double[count];

            for (int i = 0; i < count; i++)
            {
                GameObject child = new GameObject(VoiceNamePrefix + i);
                child.transform.SetParent(transform, false);

                AudioSource source = child.AddComponent<AudioSource>();
                source.playOnAwake = false;
                source.loop = false;
                source.spatialBlend = 0f;
                source.reverbZoneMix = 0f;
                source.dopplerLevel = 0f;
                source.priority = 128;
                source.volume = 1f;
                source.pitch = 1f;
                source.clip = null;
                source.ignoreListenerPause = false;
                source.bypassListenerEffects = false;
                source.bypassReverbZones = true;

                builtVoices[i] = source;
                builtStartedAt[i] = double.NegativeInfinity;
            }

            voices = builtVoices;
            voiceStartedAt = builtStartedAt;
            nextVoice = 0;
        }

        private static float SanitizeVolume(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return 0f;
            return Mathf.Clamp01(value);
        }
    }
}
