using System;
using Infected.Networking;
using UnityEngine;
using UnityEngine.Rendering;

namespace Infected
{
    /// <summary>Lighting and atmosphere values blended while a phase is active.</summary>
    [Serializable]
    public class PhaseLighting
    {
        public Color sunColor = Color.white;
        public float sunIntensity = 1f;
        public Vector3 sunEuler = new Vector3(50f, -30f, 0f);
        public Color moonColor = new Color(0.55f, 0.65f, 1f);
        [Tooltip("Moon intensity multiplier against MoonLight's authored intensity.")]
        public float moonIntensity = 0f;
        [Tooltip("Directional moonlight euler angle (pitch down, yaw). Streams through the east wing glazing at night.")]
        public Vector3 moonEuler = new Vector3(30f, -62f, 0f);
        public Color ambientColor = new Color(0.35f, 0.37f, 0.42f);
        public Color fogColor = new Color(0.4f, 0.42f, 0.48f);
        public float fogDensity = 0.01f;
        [Tooltip("Exterior sky / camera clear colour so windows and the open courtyard show the time of day.")]
        public Color skyColor = new Color(0.03f, 0.04f, 0.08f);
    }

    /// <summary>
    /// Global 7-day cycle: 7 days x (Morning, Day, Dusk, Night, Meeting).
    /// Drives lighting/fog and exposes timers for the HUD. Never stores player-specific state.
    /// Debug: F1 skips the current phase.
    /// </summary>
    public class DayCycleManager : MonoBehaviour
    {
        public const int PhaseCount = 5;
        public const int DaysInCycle = 7;

        /// <summary>Fallback durations in seconds: Morning, Day, Dusk, Night, Meeting.</summary>
        public static readonly float[] DefaultPhaseDurations = { 30f, 90f, 30f, 60f, 20f };

        private static readonly GamePhase[] PhaseOrder =
        {
            GamePhase.Morning,
            GamePhase.Day,
            GamePhase.Dusk,
            GamePhase.Night,
            GamePhase.Meeting
        };

        private const float MaxCycleDeltaTime = 0.25f;
        private const float SunShadowCutoff = 0.06f;
        private const float DefaultBlendSpeed = 1.6f;
        private const float DefaultMoonBaseIntensity = 0.3f;
        private const float ColorEpsilon = 0.0005f;
        private const float ValueEpsilon = 0.0005f;
        private const float DensityEpsilon = 0.00001f;
        private const float EulerEpsilon = 0.02f;

        public static DayCycleManager Instance { get; private set; }

        [Header("Cycle")]
        [SerializeField] private int currentDay = 1;
        [SerializeField] private GamePhase currentPhase = GamePhase.Morning;
        [SerializeField] private bool autoAdvance = true;
        [SerializeField] private bool loopCycle = true;

        [Tooltip("Durations in seconds: Morning, Day, Dusk, Night, Meeting.")]
        [SerializeField] private float[] phaseDurations = { 30f, 90f, 30f, 60f, 20f };

        [Header("Debug")]
        [SerializeField] private KeyCode debugSkipPhaseKey = KeyCode.F1;
        [SerializeField] private bool enableDebugSkip = true;

        [Header("Lighting (optional references)")]
        [SerializeField] private Light sunLight;
        [SerializeField] private Light moonLight;
        [Tooltip("Optional. If null, Lighting arrives from GameManager's DayCycle reference.")]
        [SerializeField] private bool driveRenderSettings = true;
        [SerializeField] private float lightingBlendSpeed = 1.6f;

        [Tooltip("One profile per phase, in order: Morning, Day, Dusk, Night, Meeting.")]
        [SerializeField] private PhaseLighting[] lightingProfiles = new PhaseLighting[0];

        public int CurrentDay => currentDay;
        public int DaysInCycleCount => DaysInCycle;
        public GamePhase CurrentPhase => currentPhase;
        public bool AutoAdvance { get => autoAdvance; set => autoAdvance = value; }
        public bool LoopCycle => loopCycle;
        public bool CycleFinished { get; private set; }
        /// <summary>True while the cycle is on its pristine Day 1 Morning (no restart needed).</summary>
        public bool IsAtRoundStart => currentDay == 1 && currentPhase == GamePhase.Morning && !CycleFinished;
        public float PhaseTimeRemaining { get; private set; }
        public float PhaseDuration => GetPhaseDuration(currentPhase);
        public float PhaseProgress => PhaseDuration <= 0f ? 1f : Mathf.Clamp01(1f - PhaseTimeRemaining / PhaseDuration);

        /// <summary>(previousPhase, newPhase) — state is already updated when this fires.</summary>
        public event Action<GamePhase, GamePhase> PhaseChanged;
        /// <summary>(previousDay, newDay) — state is already updated when this fires.</summary>
        public event Action<int, int> DayChanged;
        /// <summary>
        /// (lastDay) — fired when Day 7 Meeting finishes. Non-looping: CycleFinished is true before this fires.
        /// Looping: fired last, after DayChanged(7, 1) and PhaseChanged(Meeting, Morning).
        /// </summary>
        public event Action<int> CycleCompleted;

        // Blended lighting state.
        private PhaseLighting currentLighting = new PhaseLighting();
        private readonly PhaseLighting fallbackProfile = new PhaseLighting();
        private float moonBaseIntensity = DefaultMoonBaseIntensity;

        // Transition guards.
        private bool isAdvancing;
        private bool restartQueued;
        // Networked client replica flag: mirrors host state; local timer decrements but never advances phases.
        private bool networkReplica;

        // Lighting application cache (avoid touching lights / RenderSettings when unchanged).
        private bool lightingSettled;
        private LightShadows sunDefaultShadows = LightShadows.Soft;
        private Light appliedSunLight;
        private Light appliedMoonLight;
        private bool sunApplied;
        private bool moonApplied;
        private bool renderGlobalsApplied;
        private bool appliedDriveRenderSettings;
        private Color appliedSunColor;
        private float appliedSunIntensity;
        private Vector3 appliedSunEuler;
        private LightShadows appliedSunShadows;
        private Color appliedMoonColor;
        private float appliedMoonIntensity;
        private Vector3 appliedMoonEuler;
        private Color appliedAmbientColor;
        private Color appliedFogColor;
        private float appliedFogDensity;
        private Camera skyCamera;
        private Color appliedSkyColor;
        private bool skyApplied;

        private static bool IsRoundOver => GameManager.Instance != null && GameManager.Instance.IsRoundOver;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Debug.LogWarning("[DayCycleManager] Duplicate DayCycleManager detected; disabling this component.", this);
                enabled = false;
                return;
            }
            Instance = this;

            currentDay = Mathf.Clamp(currentDay, 1, DaysInCycle);
            if (!TryGetPhaseIndex(currentPhase, out _))
            {
                Debug.LogWarning($"[DayCycleManager] Invalid serialized phase {(int)currentPhase}; resetting to Morning.", this);
                currentPhase = GamePhase.Morning;
            }

            EnsureDurations();
            EnsureLightingProfiles();
            if (!IsFinite(lightingBlendSpeed) || lightingBlendSpeed <= 0f) lightingBlendSpeed = DefaultBlendSpeed;

            PhaseTimeRemaining = GetPhaseDuration(currentPhase);

            if (sunLight != null) sunDefaultShadows = sunLight.shadows;
            if (moonLight != null)
            {
                float authoredMoon = moonLight.intensity;
                moonBaseIntensity = IsFinite(authoredMoon) ? Mathf.Max(0.01f, authoredMoon) : DefaultMoonBaseIntensity;
            }

            SnapLighting();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void Update()
        {
            bool skipped = false;
            // Debug F1 phase skip: gated so it cannot fire in a networked session or a shipping build.
            if (enableDebugSkip && DebugCommandGate.AllowDebugHotkeys && !PauseMenu.IsPaused && RoundFlowDirector.AbilitiesUnlocked && Input.GetKeyDown(debugSkipPhaseKey) && !CycleFinished && !IsRoundOver && !PlayerControlLock.IsAnyLockHeld())
            {
                // Route the debug skip through the authority so it exercises the same seam as F2/F5.
                GameAuthority.Current.AdvancePhase();
                skipped = true;
            }

            if (!skipped && autoAdvance && !CycleFinished && !IsRoundOver)
            {
                float deltaTime = Mathf.Min(Time.deltaTime, MaxCycleDeltaTime);
                PhaseTimeRemaining -= deltaTime;
                if (PhaseTimeRemaining <= 0f)
                {
                    AdvancePhase();
                }
            }
            else if (!skipped && networkReplica && !CycleFinished && !IsRoundOver)
            {
                // Networked client replica: count down for the HUD, but the host owns phase transitions.
                float deltaTime = Mathf.Min(Time.deltaTime, MaxCycleDeltaTime);
                PhaseTimeRemaining = Mathf.Max(0f, PhaseTimeRemaining - deltaTime);
            }

            UpdateLighting(Time.deltaTime);
        }

        /// <summary>
        /// Skips to the next phase (or next day after Meeting). Safe to call from UI buttons too.
        /// All state is committed before any event fires; re-entrant or post-completion calls are ignored.
        /// </summary>
        public void AdvancePhase()
        {
            if (isAdvancing || CycleFinished || IsRoundOver) return;
            // The opening flow holds the clock until the infected reveal.
            if (RoundFlowDirector.OpeningInProgress) return;

            if (!TryGetPhaseIndex(currentPhase, out int index))
            {
                // Self-heal a corrupted phase instead of jumping forward from Morning.
                isAdvancing = true;
                try
                {
                    GamePhase invalid = currentPhase;
                    SetPhaseState(GamePhase.Morning);
                    Debug.LogWarning($"[DayCycleManager] Invalid current phase {(int)invalid}; resetting to Morning.", this);
                    PhaseChanged?.Invoke(invalid, GamePhase.Morning);
                }
                finally
                {
                    isAdvancing = false;
                }
                ProcessQueuedRestart();
                return;
            }

            isAdvancing = true;
            try
            {
                if (index < PhaseOrder.Length - 1)
                {
                    CommitPhase(PhaseOrder[index + 1]);
                }
                else
                {
                    // Meeting finished: advance the day, loop, or complete the cycle.
                    int previousDay = currentDay;
                    bool completedCycle = previousDay >= DaysInCycle;

                    if (completedCycle && !loopCycle)
                    {
                        CycleFinished = true;
                        PhaseTimeRemaining = 0f;
                        CycleCompleted?.Invoke(previousDay);
                    }
                    else
                    {
                        GamePhase previousPhase = currentPhase;
                        currentDay = completedCycle ? 1 : previousDay + 1;
                        SetPhaseState(GamePhase.Morning);

                        DayChanged?.Invoke(previousDay, currentDay);
                        PhaseChanged?.Invoke(previousPhase, GamePhase.Morning);
                        if (completedCycle)
                        {
                            CycleCompleted?.Invoke(previousDay);
                        }
                    }
                }
            }
            finally
            {
                isAdvancing = false;
            }

            ProcessQueuedRestart();
        }

        /// <summary>
        /// Networked client replica: applies the host's authoritative day / phase / remaining time /
        /// cycle-finished flag. Disables local auto-advance so the host alone decides phase transitions;
        /// raises DayChanged/PhaseChanged so HUD and lighting follow normally. Lighting profile values are untouched.
        /// </summary>
        public void ApplyNetworkState(int day, GamePhase phase, float remaining, bool cycleFinished)
        {
            networkReplica = true;
            autoAdvance = false;

            int clampedDay = Mathf.Clamp(day, 1, DaysInCycle);
            if (!TryGetPhaseIndex(phase, out _)) phase = GamePhase.Morning;
            float clampedRemaining = float.IsNaN(remaining) || float.IsInfinity(remaining) ? 0f : Mathf.Max(0f, remaining);

            int oldDay = currentDay;
            GamePhase oldPhase = currentPhase;
            bool dayChanged = clampedDay != oldDay;
            bool phaseChanged = phase != oldPhase;
            bool finishedChanged = cycleFinished != CycleFinished;

            currentDay = clampedDay;
            currentPhase = phase;
            PhaseTimeRemaining = clampedRemaining;
            CycleFinished = cycleFinished;
            if (phaseChanged || finishedChanged) lightingSettled = false;

            if (dayChanged) DayChanged?.Invoke(oldDay, currentDay);
            if (phaseChanged) PhaseChanged?.Invoke(oldPhase, currentPhase);
        }

        /// <summary>
        /// Jumps the cycle straight into the Meeting phase (emergency button / VotingManager bridge).
        /// Public parameterless hook resolved by VotingManager's EnterMeetingPhase bridge. Raises PhaseChanged
        /// so VotingManager opens the meeting session and panel. Ignored while the round is over, the cycle
        /// is finished, or another transition is running; a no-op returning true when already in Meeting.
        /// </summary>
        public bool BeginMeeting()
        {
            if (IsRoundOver || CycleFinished) return false;
            if (RoundFlowDirector.OpeningInProgress) return false;
            if (currentPhase == GamePhase.Meeting) return true;
            if (isAdvancing) return false;

            isAdvancing = true;
            try
            {
                CommitPhase(GamePhase.Meeting);
            }
            finally
            {
                isAdvancing = false;
            }

            ProcessQueuedRestart();
            return currentPhase == GamePhase.Meeting;
        }

        private void ProcessQueuedRestart()
        {
            if (!restartQueued) return;
            restartQueued = false;
            RestartCycle();
        }

        /// <summary>
        /// Resets to Day 1 Morning, clears completion and snaps lighting. Always raises DayChanged
        /// and PhaseChanged, even when the cycle was already on Day 1 Morning.
        /// </summary>
        public void RestartCycle()
        {
            if (isAdvancing)
            {
                restartQueued = true;
                return;
            }

            RestartCycleInternal();
        }

        private void RestartCycleInternal()
        {
            int oldDay = currentDay;
            GamePhase oldPhase = currentPhase;

            CycleFinished = false;
            currentDay = 1;
            currentPhase = GamePhase.Morning;
            PhaseTimeRemaining = GetPhaseDuration(GamePhase.Morning);

            SnapLighting();
            DayChanged?.Invoke(oldDay, currentDay);
            PhaseChanged?.Invoke(oldPhase, currentPhase);
        }

        private void SetPhaseState(GamePhase next)
        {
            currentPhase = next;
            CycleFinished = false;
            PhaseTimeRemaining = GetPhaseDuration(next);
            lightingSettled = false;
        }

        private void CommitPhase(GamePhase next)
        {
            GamePhase previous = currentPhase;
            SetPhaseState(next);
            PhaseChanged?.Invoke(previous, next);
        }

        public float GetPhaseDuration(GamePhase phase)
        {
            int index = TryGetPhaseIndex(phase, out int found) ? found : 0;
            float fallback = DefaultPhaseDurations[index];
            if (phaseDurations == null || index >= phaseDurations.Length) return fallback;
            float value = phaseDurations[index];
            if (float.IsNaN(value) || float.IsInfinity(value)) return fallback;
            return Mathf.Max(0.1f, value);
        }

        public void SetPhaseDurations(float morning, float day, float dusk, float night, float meeting)
        {
            phaseDurations = new[]
            {
                SanitizeDuration(morning, DefaultPhaseDurations[0]),
                SanitizeDuration(day, DefaultPhaseDurations[1]),
                SanitizeDuration(dusk, DefaultPhaseDurations[2]),
                SanitizeDuration(night, DefaultPhaseDurations[3]),
                SanitizeDuration(meeting, DefaultPhaseDurations[4])
            };
            PhaseTimeRemaining = Mathf.Clamp(PhaseTimeRemaining, 0f, PhaseDuration);
        }

        public static bool TryGetPhaseIndex(GamePhase phase, out int index)
        {
            for (int i = 0; i < PhaseOrder.Length; i++)
            {
                if (PhaseOrder[i] == phase)
                {
                    index = i;
                    return true;
                }
            }
            index = -1;
            return false;
        }

        public static int PhaseIndexOf(GamePhase phase)
        {
            return TryGetPhaseIndex(phase, out int index) ? index : 0;
        }

        public static string GetPhaseDisplayName(GamePhase phase)
        {
            switch (phase)
            {
                case GamePhase.Morning: return "MORNING";
                case GamePhase.Day: return "DAY";
                case GamePhase.Dusk: return "DUSK";
                case GamePhase.Night: return "NIGHT";
                case GamePhase.Meeting: return "MEETING";
                default: return phase.ToString().ToUpperInvariant();
            }
        }

        private static float SanitizeDuration(float value, float fallback)
        {
            if (float.IsNaN(value) || float.IsInfinity(value) || value <= 0f) return fallback;
            return Mathf.Max(0.1f, value);
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private void EnsureDurations()
        {
            bool repaired = false;

            if (phaseDurations == null) phaseDurations = new float[0];

            if (phaseDurations.Length != PhaseCount)
            {
                float[] resized = new float[PhaseCount];
                int copy = Mathf.Min(phaseDurations.Length, PhaseCount);
                Array.Copy(phaseDurations, resized, copy);
                for (int i = copy; i < PhaseCount; i++) resized[i] = DefaultPhaseDurations[i];
                phaseDurations = resized;
                repaired = true;
            }

            for (int i = 0; i < PhaseCount; i++)
            {
                float value = phaseDurations[i];
                if (float.IsNaN(value) || float.IsInfinity(value) || value <= 0f)
                {
                    phaseDurations[i] = DefaultPhaseDurations[i];
                    repaired = true;
                }
            }

            if (repaired)
            {
                Debug.LogWarning("[DayCycleManager] phaseDurations was missing or invalid; preserved valid entries and filled defaults.", this);
            }
        }

        private void EnsureLightingProfiles()
        {
            PhaseLighting[] defaults = CreateDefaultProfiles();
            bool repaired = false;
            // An empty/null array is a first run or an older scene: fill defaults silently (V01 F1).
            bool hadProfiles = lightingProfiles != null && lightingProfiles.Length > 0;

            if (lightingProfiles == null) lightingProfiles = new PhaseLighting[0];

            if (lightingProfiles.Length != PhaseCount)
            {
                PhaseLighting[] resized = new PhaseLighting[PhaseCount];
                int copy = Mathf.Min(lightingProfiles.Length, PhaseCount);
                for (int i = 0; i < copy; i++) resized[i] = lightingProfiles[i];
                lightingProfiles = resized;
                repaired = true;
            }

            for (int i = 0; i < PhaseCount; i++)
            {
                if (lightingProfiles[i] == null)
                {
                    lightingProfiles[i] = defaults[i];
                    repaired = true;
                    continue;
                }
                if (SanitizeProfile(lightingProfiles[i], defaults[i])) repaired = true;
            }

            if (repaired && hadProfiles)
            {
                Debug.LogWarning("[DayCycleManager] lightingProfiles was missing or invalid; preserved valid entries and filled/sanitised the rest.", this);
            }
        }

        private static bool SanitizeProfile(PhaseLighting profile, PhaseLighting fallback)
        {
            bool changed = false;
            changed |= SanitizeFloat(ref profile.sunIntensity, fallback.sunIntensity, 0f, 8f);
            changed |= SanitizeFloat(ref profile.moonIntensity, fallback.moonIntensity, 0f, 4f);
            changed |= SanitizeFloat(ref profile.fogDensity, fallback.fogDensity, 0f, 0.5f);
            changed |= SanitizeColor(ref profile.sunColor, fallback.sunColor);
            changed |= SanitizeColor(ref profile.moonColor, fallback.moonColor);
            changed |= SanitizeColor(ref profile.ambientColor, fallback.ambientColor);
            changed |= SanitizeColor(ref profile.fogColor, fallback.fogColor);
            // Older serialized scenes have no skyColor (defaults to clear black) — fall back to the default sky.
            if (profile.skyColor.a <= 0.0001f && profile.skyColor.maxColorComponent <= 0.0001f)
            {
                profile.skyColor = fallback.skyColor;
                changed = true;
            }
            else
            {
                changed |= SanitizeColor(ref profile.skyColor, fallback.skyColor);
            }

            changed |= SanitizeEuler(ref profile.sunEuler, fallback.sunEuler, false);
            changed |= SanitizeEuler(ref profile.moonEuler, fallback.moonEuler, true);

            return changed;
        }

        private static bool SanitizeEuler(ref Vector3 euler, Vector3 fallback, bool rejectZero)
        {
            Vector3 original = euler;
            if (!IsFinite(euler.x) || !IsFinite(euler.y) || !IsFinite(euler.z))
            {
                euler = fallback;
                return true;
            }
            // Legacy profiles serialized before moonEuler existed load as (0,0,0); that is not a valid moon angle.
            if (rejectZero && euler.sqrMagnitude < 0.0001f)
            {
                euler = fallback;
                return true;
            }
            euler = new Vector3(Mathf.Clamp(euler.x, -90f, 90f), Mathf.Clamp(euler.y, -360f, 360f), Mathf.Clamp(euler.z, -90f, 90f));
            return euler != original;
        }

        private static bool SanitizeFloat(ref float value, float fallback, float min, float max)
        {
            float original = value;
            if (float.IsNaN(value) || float.IsInfinity(value)) value = fallback;
            value = Mathf.Clamp(value, min, max);
            return value != original;
        }

        private static bool SanitizeColor(ref Color color, Color fallback)
        {
            Color original = color;
            if (!IsFinite(color.r) || !IsFinite(color.g) || !IsFinite(color.b) || !IsFinite(color.a))
            {
                color = fallback;
            }
            else
            {
                color = new Color(
                    Mathf.Clamp(color.r, 0f, 8f),
                    Mathf.Clamp(color.g, 0f, 8f),
                    Mathf.Clamp(color.b, 0f, 8f),
                    Mathf.Clamp01(color.a));
            }
            return color != original;
        }

        public static PhaseLighting[] CreateDefaultProfiles()
        {
            // moonIntensity is a multiplier against MoonLight's authored intensity (0.3 in the built scene).

            // Real day-sun / night-moon pass (east wing + courtyard): the sun and moon both sit on the
            // courtyard (east / south-east) side so their light streams diagonally through the gallery
            // glazing and library windows. Yaw is negative (light travels -X / +Z); low pitch = long shafts.
            // sunEuler / moonEuler: (pitch down, yaw, 0). moonIntensity is a multiplier on MoonLight's
            // authored 0.30 intensity. skyColor drives the camera background seen over the courtyard parapet.

            // Morning — warm golden-white low sun raking in from the east; soft damp rose-grey sky.
            PhaseLighting morning = new PhaseLighting
            {
                sunColor = new Color(1.0f, 0.87f, 0.70f),
                sunIntensity = 1.10f,
                sunEuler = new Vector3(14f, -64f, 0f),
                moonColor = new Color(0.56f, 0.66f, 1f),
                moonIntensity = 0.12f,
                moonEuler = new Vector3(34f, -58f, 0f),
                ambientColor = new Color(0.270f, 0.235f, 0.245f),
                fogColor = new Color(0.30f, 0.25f, 0.25f),
                fogDensity = 0.030f,
                skyColor = new Color(0.46f, 0.41f, 0.45f, 1f)
            };

            // Day — bright golden-white sun from the east-south-east, clearly readable daylight bounce.
            PhaseLighting day = new PhaseLighting
            {
                sunColor = new Color(1.0f, 0.95f, 0.84f),
                sunIntensity = 1.25f,
                sunEuler = new Vector3(54f, -28f, 0f),
                moonColor = new Color(0.55f, 0.65f, 1f),
                moonIntensity = 0f,
                moonEuler = new Vector3(34f, -58f, 0f),
                ambientColor = new Color(0.265f, 0.290f, 0.285f),
                fogColor = new Color(0.24f, 0.27f, 0.30f),
                fogDensity = 0.024f,
                skyColor = new Color(0.49f, 0.54f, 0.60f, 1f)
            };

            // Dusk — low orange-amber sunset raking almost horizontally from the east; long shadows, cool fill.
            PhaseLighting dusk = new PhaseLighting
            {
                sunColor = new Color(1.0f, 0.44f, 0.16f),
                sunIntensity = 0.66f,
                sunEuler = new Vector3(7f, -80f, 0f),
                moonColor = new Color(0.46f, 0.56f, 0.95f),
                moonIntensity = 0.70f,
                moonEuler = new Vector3(26f, -54f, 0f),
                ambientColor = new Color(0.155f, 0.105f, 0.145f),
                fogColor = new Color(0.20f, 0.095f, 0.06f),
                fogDensity = 0.055f,
                skyColor = new Color(0.52f, 0.28f, 0.16f, 1f)
            };

            // Night — cool blue-silver moon from the east-south-east streaming through the glazing; dark
            // blue interiors, thick Exponential Squared fog, flashlight and emissive screens pop.
            PhaseLighting night = new PhaseLighting
            {
                sunColor = new Color(0.22f, 0.30f, 0.55f),
                sunIntensity = 0.02f,
                sunEuler = new Vector3(12f, 140f, 0f),
                moonColor = new Color(0.50f, 0.62f, 1.0f),
                moonIntensity = 1.45f,
                moonEuler = new Vector3(30f, -62f, 0f),
                ambientColor = new Color(0.030f, 0.038f, 0.070f),
                fogColor = new Color(0.006f, 0.010f, 0.024f),
                fogDensity = 0.135f,
                skyColor = new Color(0.022f, 0.032f, 0.072f, 1f)
            };

            // Meeting — dim neutral emergency light with a faint cold moon fill.
            PhaseLighting meeting = new PhaseLighting
            {
                sunColor = new Color(0.7f, 0.76f, 0.88f),
                sunIntensity = 0.24f,
                sunEuler = new Vector3(58f, -20f, 0f),
                moonColor = new Color(0.55f, 0.65f, 1f),
                moonIntensity = 0.85f,
                moonEuler = new Vector3(34f, -56f, 0f),
                ambientColor = new Color(0.10f, 0.11f, 0.15f),
                fogColor = new Color(0.055f, 0.065f, 0.098f),
                fogDensity = 0.065f,
                skyColor = new Color(0.14f, 0.16f, 0.22f, 1f)
            };

            return new[] { morning, day, dusk, night, meeting };
        }

        private PhaseLighting GetProfile(GamePhase phase)
        {
            int index = TryGetPhaseIndex(phase, out int found) ? found : 0;
            if (lightingProfiles == null || lightingProfiles.Length == 0) EnsureLightingProfiles();
            if (lightingProfiles == null || lightingProfiles.Length == 0) return fallbackProfile;
            PhaseLighting profile = lightingProfiles[Mathf.Clamp(index, 0, lightingProfiles.Length - 1)];
            return profile ?? fallbackProfile;
        }

        private void SnapLighting()
        {
            CopyProfile(GetProfile(currentPhase), currentLighting);
            lightingSettled = true;
            ApplyLighting();
        }

        private void UpdateLighting(float deltaTime)
        {
            if (lightingSettled)
            {
                bool needsReapply =
                    (sunLight != null && (sunLight != appliedSunLight || !sunApplied)) ||
                    (moonLight != null && (moonLight != appliedMoonLight || !moonApplied)) ||
                    driveRenderSettings != appliedDriveRenderSettings;
                if (needsReapply) ApplyLighting();
                return;
            }

            PhaseLighting target = GetProfile(currentPhase);
            float speed = !IsFinite(lightingBlendSpeed) || lightingBlendSpeed <= 0f ? DefaultBlendSpeed : lightingBlendSpeed;
            float t = 1f - Mathf.Exp(-Mathf.Max(0.01f, speed) * Mathf.Max(0f, deltaTime));
            if (!IsFinite(t)) t = 1f;
            t = Mathf.Clamp01(t);

            currentLighting.sunColor = Color.Lerp(currentLighting.sunColor, target.sunColor, t);
            currentLighting.sunIntensity = Mathf.Lerp(currentLighting.sunIntensity, target.sunIntensity, t);
            currentLighting.sunEuler = Vector3.Lerp(currentLighting.sunEuler, target.sunEuler, t);
            currentLighting.moonColor = Color.Lerp(currentLighting.moonColor, target.moonColor, t);
            currentLighting.moonIntensity = Mathf.Lerp(currentLighting.moonIntensity, target.moonIntensity, t);
            currentLighting.moonEuler = Vector3.Lerp(currentLighting.moonEuler, target.moonEuler, t);
            currentLighting.ambientColor = Color.Lerp(currentLighting.ambientColor, target.ambientColor, t);
            currentLighting.fogColor = Color.Lerp(currentLighting.fogColor, target.fogColor, t);
            currentLighting.fogDensity = Mathf.Lerp(currentLighting.fogDensity, target.fogDensity, t);
            currentLighting.skyColor = Color.Lerp(currentLighting.skyColor, target.skyColor, t);

            if (IsAtTarget(target))
            {
                CopyProfile(target, currentLighting);
                lightingSettled = true;
            }

            ApplyLighting();
        }

        private bool IsAtTarget(PhaseLighting target)
        {
            return ColorClose(currentLighting.sunColor, target.sunColor)
                && Mathf.Abs(currentLighting.sunIntensity - target.sunIntensity) <= ValueEpsilon
                && (currentLighting.sunEuler - target.sunEuler).sqrMagnitude <= EulerEpsilon * EulerEpsilon
                && ColorClose(currentLighting.moonColor, target.moonColor)
                && Mathf.Abs(currentLighting.moonIntensity - target.moonIntensity) <= ValueEpsilon
                && (currentLighting.moonEuler - target.moonEuler).sqrMagnitude <= EulerEpsilon * EulerEpsilon
                && ColorClose(currentLighting.ambientColor, target.ambientColor)
                && ColorClose(currentLighting.fogColor, target.fogColor)
                && Mathf.Abs(currentLighting.fogDensity - target.fogDensity) <= DensityEpsilon
                && ColorClose(currentLighting.skyColor, target.skyColor);
        }

        private static bool ColorClose(Color a, Color b)
        {
            return Mathf.Abs(a.r - b.r) <= ColorEpsilon
                && Mathf.Abs(a.g - b.g) <= ColorEpsilon
                && Mathf.Abs(a.b - b.b) <= ColorEpsilon
                && Mathf.Abs(a.a - b.a) <= ColorEpsilon;
        }

        private void ApplyLighting()
        {
            if (sunLight != null)
            {
                if (appliedSunLight != sunLight)
                {
                    appliedSunLight = sunLight;
                    sunApplied = false;
                }

                if (!sunApplied || appliedSunColor != currentLighting.sunColor)
                {
                    sunLight.color = currentLighting.sunColor;
                    appliedSunColor = currentLighting.sunColor;
                }
                if (!sunApplied || appliedSunIntensity != currentLighting.sunIntensity)
                {
                    sunLight.intensity = currentLighting.sunIntensity;
                    appliedSunIntensity = currentLighting.sunIntensity;
                }
                if (!sunApplied || (appliedSunEuler - currentLighting.sunEuler).sqrMagnitude > 1e-10f)
                {
                    sunLight.transform.rotation = Quaternion.Euler(currentLighting.sunEuler);
                    appliedSunEuler = currentLighting.sunEuler;
                }

                LightShadows wantedShadows = currentLighting.sunIntensity <= SunShadowCutoff ? LightShadows.None : sunDefaultShadows;
                if (!sunApplied || appliedSunShadows != wantedShadows)
                {
                    sunLight.shadows = wantedShadows;
                    appliedSunShadows = wantedShadows;
                }
                sunApplied = true;
            }

            if (moonLight != null)
            {
                if (appliedMoonLight != moonLight)
                {
                    appliedMoonLight = moonLight;
                    moonApplied = false;
                }

                float moonIntensity = Mathf.Max(0f, currentLighting.moonIntensity) * moonBaseIntensity;
                if (!moonApplied || (appliedMoonEuler - currentLighting.moonEuler).sqrMagnitude > 1e-10f)
                {
                    moonLight.transform.rotation = Quaternion.Euler(currentLighting.moonEuler);
                    appliedMoonEuler = currentLighting.moonEuler;
                }
                if (!moonApplied || appliedMoonColor != currentLighting.moonColor)
                {
                    moonLight.color = currentLighting.moonColor;
                    appliedMoonColor = currentLighting.moonColor;
                }
                if (!moonApplied || appliedMoonIntensity != moonIntensity)
                {
                    moonLight.intensity = moonIntensity;
                    appliedMoonIntensity = moonIntensity;
                }
                moonApplied = true;
            }

            if (driveRenderSettings)
            {
                // Static global modes are set once; only the blended values are refreshed when changed.
                if (!renderGlobalsApplied)
                {
                    RenderSettings.ambientMode = AmbientMode.Flat;
                    RenderSettings.fog = true;
                    RenderSettings.fogMode = FogMode.ExponentialSquared;
                    renderGlobalsApplied = true;
                }

                bool force = !appliedDriveRenderSettings;
                if (force || appliedAmbientColor != currentLighting.ambientColor)
                {
                    RenderSettings.ambientLight = currentLighting.ambientColor;
                    appliedAmbientColor = currentLighting.ambientColor;
                }
                if (force || appliedFogColor != currentLighting.fogColor)
                {
                    RenderSettings.fogColor = currentLighting.fogColor;
                    appliedFogColor = currentLighting.fogColor;
                }
                if (force || Mathf.Abs(appliedFogDensity - currentLighting.fogDensity) > 1e-7f)
                {
                    RenderSettings.fogDensity = currentLighting.fogDensity;
                    appliedFogDensity = currentLighting.fogDensity;
                }

                // Exterior sky: the camera clears to the phase sky colour so the open courtyard, the
                // gallery glazing and the library windows read the time of day at a glance.
                if (skyCamera == null) skyCamera = Camera.main;
                if (skyCamera != null)
                {
                    Color sky = currentLighting.skyColor;
                    sky.a = 1f;
                    if (!skyApplied || appliedSkyColor != sky)
                    {
                        skyCamera.backgroundColor = sky;
                        appliedSkyColor = sky;
                        skyApplied = true;
                    }
                }
            }
            appliedDriveRenderSettings = driveRenderSettings;
        }

        private static void CopyProfile(PhaseLighting from, PhaseLighting to)
        {
            to.sunColor = from.sunColor;
            to.sunIntensity = from.sunIntensity;
            to.sunEuler = from.sunEuler;
            to.moonColor = from.moonColor;
            to.moonIntensity = from.moonIntensity;
            to.moonEuler = from.moonEuler;
            to.ambientColor = from.ambientColor;
            to.fogColor = from.fogColor;
            to.fogDensity = from.fogDensity;
            to.skyColor = from.skyColor;
        }
    }
}
