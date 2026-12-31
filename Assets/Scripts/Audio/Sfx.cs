using UnityEngine;

namespace Infected
{
    /// <summary>
    /// Static facade for procedural one-shots. Lazily resolves the scene SfxDirector, or creates the
    /// "SfxDirector (auto)" fallback when an un-rebuilt scene has none. Safe in edit mode and batch mode:
    /// nothing is created or synthesized there.
    /// </summary>
    public static class Sfx
    {
        public const float DefaultVolume = 0.7f;

        private static SfxDirector cachedDirector;
        private static bool muted;

        /// <summary>
        /// Master SFX volume, 0..1. Getter returns the live director volume (GameSettings.SfxVolume when
        /// GameSettings is active, DefaultVolume when no director exists). Setter forwards to the director,
        /// or to GameSettings when it is loaded and no director has been resolved yet; no-op outside play mode.
        /// </summary>
        public static float Volume
        {
            get
            {
                SfxDirector director = ResolveExistingDirector();
                if (director != null) return director.MasterVolume;
                if (GameSettings.Loaded) return Mathf.Clamp01(GameSettings.SfxVolume);
                return DefaultVolume;
            }
            set
            {
                if (!Application.isPlaying || Application.isBatchMode || SfxDirector.IsQuitting) return;

                float clamped = float.IsNaN(value) || float.IsInfinity(value) ? DefaultVolume : Mathf.Clamp01(value);
                SfxDirector director = ResolveExistingDirector();
                if (director != null)
                {
                    director.MasterVolume = clamped;
                    return;
                }

                if (GameSettings.Loaded) GameSettings.SetSfxVolume(clamped);
            }
        }

        /// <summary>Hard mute; Play() returns before resolving or touching any voice.</summary>
        public static bool Muted
        {
            get { return muted; }
            set
            {
                muted = value;
                SfxDirector director = ResolveExistingDirector();
                if (director != null) director.Muted = value;
            }
        }

        /// <summary>True when a director exists and its clip cache + voice pool are built.</summary>
        public static bool Ready
        {
            get
            {
                SfxDirector director = ResolveExistingDirector();
                return director != null && director.Ready;
            }
        }

        /// <summary>Fire-and-forget 2D one-shot. Null-safe, allocation-free after init, never throws.</summary>
        public static void Play(SfxId id, float volumeScale = 1f, float pitch = 1f)
        {
            int slot = (int)id;
            if (slot < 0 || slot >= (int)SfxId.Count) return;

            if (muted || SfxDirector.IsQuitting) return;

            // Early-out on zero volume before Ensure() so a muted game never spawns the auto director.
            SfxDirector existing = ResolveExistingDirector();
            float master = existing != null
                ? existing.MasterVolume
                : (GameSettings.Loaded ? Mathf.Clamp01(GameSettings.SfxVolume) : DefaultVolume);
            if (float.IsNaN(master) || master <= 0f) return;

            SfxDirector director = Ensure();
            if (director == null) return;

            director.Play(id, volumeScale, pitch);
        }

        /// <summary>Builds the director (if needed), clips and voices now instead of on first Play.</summary>
        public static void Preload()
        {
            if (!Application.isPlaying || Application.isBatchMode || SfxDirector.IsQuitting) return;
            SfxDirector director = Ensure();
            if (director != null) director.Preload();
        }

        /// <summary>The generated clip for diagnostics/tests, or null. Does not force creation.</summary>
        public static AudioClip GetClip(SfxId id)
        {
            int slot = (int)id;
            if (slot < 0 || slot >= (int)SfxId.Count) return null;

            SfxDirector director = ResolveExistingDirector();
            return director != null ? director.GetClip(id) : null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            // Domain-reload-disabled safety: never reuse a stale director or mute flag across Play sessions.
            cachedDirector = null;
            muted = false;
        }

        private static SfxDirector ResolveExistingDirector()
        {
            if (cachedDirector != null) return cachedDirector;

            SfxDirector director = SfxDirector.Instance;
            if (director != null) cachedDirector = director;
            return director;
        }

        private static SfxDirector Ensure()
        {
            if (SfxDirector.IsQuitting) return null;

            SfxDirector director = cachedDirector;
            if (director != null) return director;

            if (!Application.isPlaying || Application.isBatchMode) return null;

            director = SfxDirector.Instance;
            if (director == null) director = UnityEngine.Object.FindObjectOfType<SfxDirector>();

            if (director == null)
            {
                GameObject host = new GameObject("SfxDirector (auto)");
                director = host.AddComponent<SfxDirector>();
            }

            if (director == null) return null;

            director.Muted = muted;
            cachedDirector = director;
            return director;
        }
    }
}
