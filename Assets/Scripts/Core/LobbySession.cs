using UnityEngine;
using UnityEngine.SceneManagement;

namespace Infected
{
    /// <summary>
    /// Session-scoped choices made in the waiting lobby that must survive the scene load into the school.
    /// Pure static state: nothing here touches round rules; the school scene reads it once when roles are dealt.
    /// </summary>
    public static class LobbySession
    {
        public const string LobbySceneName = "WaitingLobby";
        public const string SchoolSceneName = "SchoolPrototype";
        public const int ExpectedPlayers = 6;

        /// <summary>
        /// True when the player picked "Infected: You" in the lobby. The reveal deals CursedImposter to the
        /// local player instead of a bot. False (default) keeps the approved rule: one bot imposter, local stays Healthy.
        /// </summary>
        public static bool PreferLocalInfected { get; set; }

        /// <summary>True when the school scene was entered through the lobby (false when SchoolPrototype is played directly).</summary>
        public static bool LaunchedFromLobby { get; set; }

        /// <summary>Number of baked student cast sets (base + alternate reserve outfits) in both scenes.</summary>
        public const int CastSetCount = 2;

        /// <summary>
        /// Rotates once per lobby session so returning to the lobby swaps the reserve student outfits.
        /// The school scene reads the same value so a deployed session keeps the cast it showed in the lobby.
        /// </summary>
        public static int CastRotation { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            PreferLocalInfected = false;
            LaunchedFromLobby = false;
            CastRotation = 0;
        }

        /// <summary>Starts the round: loads the school main map, where the round-flow director deploys everyone.</summary>
        public static void DeployToSchool()
        {
            LaunchedFromLobby = true;
            Time.timeScale = 1f;
            AudioListener.pause = false;
            SceneManager.LoadScene(SchoolSceneName, LoadSceneMode.Single);
        }

        /// <summary>Leaves the round and returns to the waiting lobby (used by the pause menu).</summary>
        public static void ReturnToLobby()
        {
            LaunchedFromLobby = false;
            CastRotation = (CastRotation + 1) % CastSetCount;
            Time.timeScale = 1f;
            AudioListener.pause = false;
            PauseMenu.ForceResumeIfOpen();
            SceneManager.LoadScene(LobbySceneName, LoadSceneMode.Single);
        }
    }
}
