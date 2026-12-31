using UnityEngine;

namespace Infected
{
    /// <summary>
    /// Runtime loader for the imported audio clips (mirrors of Assets/Audio/SFX/*.wav under
    /// Assets/Resources/Audio/SFX/). Returns null when a clip is missing so callers can keep
    /// their SfxSynth / procedural fallback safely.
    /// </summary>
    public static class AudioAssetLibrary
    {
        public const string SfxResourceFolder = "Audio/SFX/";
        public const string ModelResourceFolder = "Art/Models/";

        public static AudioClip LoadClip(string clipName)
        {
            if (string.IsNullOrEmpty(clipName)) return null;
            return Resources.Load<AudioClip>(SfxResourceFolder + clipName);
        }

        public static GameObject LoadModel(string modelName)
        {
            if (string.IsNullOrEmpty(modelName)) return null;
            return Resources.Load<GameObject>(ModelResourceFolder + modelName);
        }
    }
}
