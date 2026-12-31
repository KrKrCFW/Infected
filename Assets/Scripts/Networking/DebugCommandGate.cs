namespace Infected.Networking
{
    /// <summary>
    /// Central gate for debug / cheat hotkeys (F1 phase skip, F2 role cycle, F3 state overlay,
    /// F5 round reset, F9 proximity dummy). Keeps them working in the local dev build (Unity Editor or
    /// a DEVELOPMENT_BUILD) and lets a future transport adapter switch them off the moment a real
    /// multiplayer session starts, and strips them entirely from shipping player builds.
    ///
    /// Every gameplay hotkey site checks <see cref="AllowDebugHotkeys"/> instead of reaching for Input
    /// unconditionally, so disabling multiplayer cheats is one flag (or a build-flag) instead of a sweep.
    /// </summary>
    public static class DebugCommandGate
    {
        private static bool networkedSession;

        /// <summary>
        /// Set true by a Netcode/Mirror/Photon host or client adapter when a real networked session is
        /// live. While true, debug hotkeys are suppressed even in an Editor/dev build.
        /// </summary>
        public static bool NetworkedSession
        {
            get => networkedSession;
            set => networkedSession = value;
        }

        // Static flags survive a domain-reload-less editor session; reset to the offline default on
        // subsystem registration so a stopped multiplayer session can never leave hotkeys disabled.
        [UnityEngine.RuntimeInitializeOnLoadMethod(UnityEngine.RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            networkedSession = false;
        }

        /// <summary>
        /// True when debug hotkeys are permitted: not in a networked session AND built for the editor or a
        /// development build. Shipping player builds always return false, so the cheat keys cannot leak into
        /// a public multiplayer release.
        /// </summary>
        public static bool AllowDebugHotkeys
        {
            get
            {
                if (networkedSession) return false;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                return true;
#else
                return false;
#endif
            }
        }
    }
}