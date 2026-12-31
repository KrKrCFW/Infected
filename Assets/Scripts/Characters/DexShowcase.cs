using UnityEngine;

namespace Infected
{
    /// <summary>
    /// Drop-in showcase behaviour for Assets/Scenes/DexShowcase.unity. Cycles the four
    /// poses on a timer; keys 1-4 pin a pose, 0 resumes the auto cycle. Optional on the
    /// prefab; nothing else in the project depends on it.
    /// </summary>
    [RequireComponent(typeof(DexCharacterDriver))]
    public class DexShowcase : MonoBehaviour
    {
        [SerializeField] private DexCharacterDriver driver;
        [SerializeField] private bool autoCycle = true;
        [SerializeField] private float idleSeconds = 3.5f;
        [SerializeField] private float walkSeconds = 3.0f;
        [SerializeField] private float runSeconds = 2.5f;
        [SerializeField] private float workSeconds = 3.5f;

        private readonly DexCharacterDriver.DexPose[] cycle =
        {
            DexCharacterDriver.DexPose.Idle,
            DexCharacterDriver.DexPose.Walk,
            DexCharacterDriver.DexPose.Run,
            DexCharacterDriver.DexPose.Work
        };

        private int cycleIndex;
        private float timer;
        private int pinnedIndex = -1;

        private void Awake()
        {
            if (driver == null) driver = GetComponent<DexCharacterDriver>();
        }

        private void OnEnable()
        {
            cycleIndex = 0;
            timer = 0f;
            pinnedIndex = -1;
            Apply();
        }

        private void Update()
        {
            if (Input.GetKeyDown(KeyCode.Alpha0))
            {
                pinnedIndex = -1;
                timer = 0f;
                Apply();
            }

            if (ReadPoseKeys(out int keyed))
            {
                pinnedIndex = keyed;
                timer = 0f;
                Apply();
            }

            if (!autoCycle && pinnedIndex < 0) return;

            float duration = DurationFor(cycle[cycleIndex]);
            timer += Time.deltaTime;
            if (pinnedIndex < 0 && timer >= duration)
            {
                cycleIndex = (cycleIndex + 1) % cycle.Length;
                timer = 0f;
                Apply();
            }
        }

        private void Apply()
        {
            if (driver == null) return;
            DexCharacterDriver.DexPose pose = pinnedIndex >= 0 ? cycle[pinnedIndex] : cycle[cycleIndex];
            driver.DriveManual(pose);
        }

        private float DurationFor(DexCharacterDriver.DexPose pose)
        {
            switch (pose)
            {
                case DexCharacterDriver.DexPose.Walk: return Mathf.Max(0.2f, walkSeconds);
                case DexCharacterDriver.DexPose.Run: return Mathf.Max(0.2f, runSeconds);
                case DexCharacterDriver.DexPose.Work: return Mathf.Max(0.2f, workSeconds);
                default: return Mathf.Max(0.2f, idleSeconds);
            }
        }

        private static bool ReadPoseKeys(out int poseIndex)
        {
            poseIndex = -1;
            if (Input.GetKeyDown(KeyCode.Alpha1)) { poseIndex = 0; return true; }
            if (Input.GetKeyDown(KeyCode.Alpha2)) { poseIndex = 1; return true; }
            if (Input.GetKeyDown(KeyCode.Alpha3)) { poseIndex = 2; return true; }
            if (Input.GetKeyDown(KeyCode.Alpha4)) { poseIndex = 3; return true; }
            return false;
        }
    }
}
