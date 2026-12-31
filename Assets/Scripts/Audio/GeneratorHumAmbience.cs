using UnityEngine;
using UnityEngine.SceneManagement;

namespace Infected
{
    /// <summary>
    /// Seamless 3D generator hum loop parented to the Maintenance FuelGeneratorTask. Auto-attaches
    /// after every scene load when a FuelGeneratorTask exists (school scene); inert in batch mode and
    /// whenever the AMB_GeneratorHum clip is missing from Resources (no synth fallback needed).
    /// </summary>
    public sealed class GeneratorHumAmbience : MonoBehaviour
    {
        private const string ClipName = "AMB_GeneratorHum";
        private const float LoopVolume = 0.55f;
        private const float MinDistance = 1.2f;
        private const float MaxDistance = 12f;

        private AudioSource source;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Init()
        {
            SceneManager.sceneLoaded -= HandleSceneLoaded;
            SceneManager.sceneLoaded += HandleSceneLoaded;
            if (!Application.isPlaying || Application.isBatchMode) return;
            AttachIfNeeded();
        }

        private static void HandleSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (!Application.isPlaying || Application.isBatchMode) return;
            AttachIfNeeded();
        }

        private static void AttachIfNeeded()
        {
            FuelGeneratorTask generator = FindObjectOfType<FuelGeneratorTask>();
            if (generator == null) return;
            if (generator.GetComponentInChildren<GeneratorHumAmbience>(true) != null) return;

            AudioClip clip = AudioAssetLibrary.LoadClip(ClipName);
            if (clip == null)
            {
                Debug.LogWarning("[GeneratorHumAmbience] Missing Resources/Audio/SFX/" + ClipName + ".wav; loop skipped.");
                return;
            }

            GameObject go = new GameObject("GeneratorHumAmbience");
            go.transform.SetParent(generator.transform, false);
            go.transform.localPosition = new Vector3(0f, 0.9f, 0f);
            AudioSource src = go.AddComponent<AudioSource>();
            src.clip = clip;
            src.loop = true;
            src.playOnAwake = false;
            src.spatialBlend = 1f;
            src.rolloffMode = AudioRolloffMode.Linear;
            src.minDistance = MinDistance;
            src.maxDistance = MaxDistance;
            src.volume = LoopVolume;
            src.dopplerLevel = 0f;
            src.spread = 45f;
            src.priority = 160;
            go.AddComponent<GeneratorHumAmbience>().source = src;
            src.Play();
        }

        private void OnDestroy()
        {
            if (source != null) source.Stop();
        }
    }
}
