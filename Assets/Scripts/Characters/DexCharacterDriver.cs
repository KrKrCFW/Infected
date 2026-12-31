using UnityEngine;

namespace Infected
{
    /// <summary>
    /// Drives the Dex character Animator from motion or from explicit pose requests.
    /// Works on the Dex prefab out of the box: when driveFromTransform is on, planar
    /// velocity of this transform selects Idle / Walk / Run, and SetWorking(true)
    /// selects the Work loop. Callers with their own locomotion (e.g. a CharacterController
    /// or bot navigator) can turn driveFromTransform off and call DriveManual each frame.
    /// Requires Dex.controller (parameters: MoveSpeed float, Working bool).
    /// </summary>
    [DisallowMultipleComponent]
    public class DexCharacterDriver : MonoBehaviour
    {
        public enum DexPose
        {
            Idle = 0,
            Walk = 1,
            Run = 2,
            Work = 3
        }

        private static readonly int MoveSpeedId = Animator.StringToHash("MoveSpeed");
        private static readonly int WorkingId = Animator.StringToHash("Working");

        [Header("Animator wiring")]
        [SerializeField] private Animator animator;
        [SerializeField] private string moveSpeedParameter = "MoveSpeed";
        [SerializeField] private string workingParameter = "Working";

        [Header("Locomotion thresholds (m/s)")]
        [SerializeField] private float walkThreshold = 0.12f;
        [SerializeField] private float runThreshold = 3.0f;
        [SerializeField] private float parameterDamping = 14f;

        [Header("Drive mode")]
        [Tooltip("Read planar velocity from this transform. Turn off when an external controller supplies speed via DriveManual.")]
        [SerializeField] private bool driveFromTransform = true;

        private int moveSpeedId;
        private int workingId;
        private Vector3 lastPosition;
        private bool hasLastPosition;
        private bool working;
        private bool hasManualPose;
        private float manualSpeed;
        private bool manualWorking;
        private float smoothedSpeed;
        private float smoothedWorking;

        public Animator Animator => animator;
        public bool Working => driveFromTransform ? working : manualWorking;
        public float PlanarSpeed => driveFromTransform ? smoothedSpeed : manualSpeed;
        public float WalkThreshold => walkThreshold;
        public float RunThreshold => runThreshold;

        private void Awake()
        {
            if (animator == null) animator = GetComponent<Animator>();
            moveSpeedId = string.IsNullOrEmpty(moveSpeedParameter) ? MoveSpeedId : Animator.StringToHash(moveSpeedParameter);
            workingId = string.IsNullOrEmpty(workingParameter) ? WorkingId : Animator.StringToHash(workingParameter);
            lastPosition = transform.position;
            hasLastPosition = true;
        }

        private void OnEnable()
        {
            lastPosition = transform.position;
            hasLastPosition = true;
            smoothedSpeed = 0f;
            smoothedWorking = manualWorking ? 1f : 0f;
        }

        private void Update()
        {
            if (animator == null) return;

            if (hasManualPose)
            {
                smoothedSpeed = manualSpeed;
                smoothedWorking = manualWorking ? 1f : 0f;
                animator.SetFloat(moveSpeedId, smoothedSpeed);
                animator.SetBool(workingId, manualWorking);
                lastPosition = transform.position;
                return;
            }

            if (!driveFromTransform) return;
            if (!hasLastPosition)
            {
                lastPosition = transform.position;
                hasLastPosition = true;
            }

            float dt = Mathf.Max(Time.deltaTime, 0.0001f);
            Vector3 delta = transform.position - lastPosition;
            delta.y = 0f;
            float targetSpeed = delta.magnitude / dt;
            lastPosition = transform.position;

            float blend = 1f - Mathf.Exp(-Mathf.Max(0.01f, parameterDamping) * Mathf.Min(dt, 0.333f));
            smoothedSpeed = Mathf.Lerp(smoothedSpeed, targetSpeed, blend);
            smoothedWorking = Mathf.Lerp(smoothedWorking, working ? 1f : 0f, blend);

            // A moving character always leaves the work loop; standing still returns to Idle.
            if (smoothedSpeed > walkThreshold && working)
            {
                working = false;
                smoothedWorking = 0f;
            }

            animator.SetFloat(moveSpeedId, smoothedSpeed);
            animator.SetBool(workingId, working && smoothedSpeed <= walkThreshold);
        }

        /// <summary>Latch the work loop on/off while the character stands at a station.</summary>
        public void SetWorking(bool value)
        {
            working = value;
            if (value && animator != null) animator.SetBool(workingId, true);
        }

        /// <summary>
        /// Explicit pose control for showcases, cutscenes and scripted bots. Ignores transform
        /// velocity until ResumeAutoDrive is called. Speed selects Walk below runThreshold, Run above.
        /// </summary>
        public void DriveManual(DexPose pose)
        {
            switch (pose)
            {
                case DexPose.Idle:
                    DriveManual(0f, false);
                    break;
                case DexPose.Walk:
                    DriveManual(Mathf.Max(walkThreshold + 0.2f, 1.6f), false);
                    break;
                case DexPose.Run:
                    DriveManual(Mathf.Max(runThreshold + 1.2f, 4.4f), false);
                    break;
                default:
                    DriveManual(0f, true);
                    break;
            }
        }

        public void DriveManual(float planarSpeed, bool work)
        {
            hasManualPose = true;
            manualSpeed = Mathf.Max(0f, planarSpeed);
            manualWorking = work && manualSpeed <= walkThreshold;
        }

        /// <summary>Hand control back to transform-velocity tracking.</summary>
        public void ResumeAutoDrive()
        {
            hasManualPose = false;
            lastPosition = transform.position;
            hasLastPosition = true;
        }
    }
}
