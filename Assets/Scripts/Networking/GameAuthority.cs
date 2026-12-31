using UnityEngine;

namespace Infected.Networking
{
    /// <summary>
    /// Static locator for the active authority. Defaults to a LocalGameAuthority so the seam works
    /// in single-player before any transport exists. A Netcode/Mirror/Photon adapter registers itself
    /// here on the server and on client stubs.
    /// </summary>
    public static class GameAuthority
    {
        private static readonly object Gate = new object();
        private static IGameAuthority current;

        /// <summary>Clears the cached authority so stale per-session state cannot leak across play sessions without domain reload.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            lock (Gate)
            {
                current = null;
            }
        }

        /// <summary>
        /// Active authority. Reading before anything is registered lazily creates a LocalGameAuthority.
        /// Assigning null restores the default local authority.
        /// </summary>
        public static IGameAuthority Current
        {
            get
            {
                lock (Gate)
                {
                    if (current == null) current = new LocalGameAuthority();
                    return current;
                }
            }
            set
            {
                lock (Gate)
                {
                    current = value ?? new LocalGameAuthority();
                }
            }
        }

        /// <summary>Replaces the current authority with a fresh LocalGameAuthority.</summary>
        public static void ResetToLocal()
        {
            lock (Gate)
            {
                current = new LocalGameAuthority();
            }
        }
    }
}
