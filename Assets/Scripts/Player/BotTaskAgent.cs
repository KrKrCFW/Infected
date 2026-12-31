using System.Collections.Generic;
using Infected.Networking;
using UnityEngine;

namespace Infected
{
    /// <summary>
    /// Task-doing brain for a bot: picks available stations, walks to the station's derived use spot,
    /// spends the same hold duration a player would, then calls the station's player-based authority method
    /// (CodeTask.CompleteBy, WireTask.CompleteBy, DataTaskStation.TryCompleteFor, FruitTree.TryPickFor).
    /// Credits are capped at TasksRequired - 1 so a bot never settles CrewWon for the table: the
    /// GameManager win rule and tasksRequired stay untouched. Healthy bots refuse contaminated stations.
    /// </summary>
    public sealed class BotTaskAgent
    {
        private const float IdleRetrySeconds = 0.75f;
        private const float FinishPauseMin = 0.3f;
        private const float FinishPauseMax = 0.55f;
        private const float FailedPauseSeconds = 0.45f;
        private const float BlacklistSeconds = 9f;

        private readonly PlayerState state;
        private readonly BotController controller;
        private readonly Dictionary<TaskStation, float> blacklistUntil = new Dictionary<TaskStation, float>(8);

        // One task agent per station at a time: without this two bots pick the same use spot, the
        // navigator's separation push cancels both final approaches and both drop the task.
        private static readonly Dictionary<TaskStation, BotTaskAgent> StationClaims = new Dictionary<TaskStation, BotTaskAgent>(16);

        private TaskStation claimedStation;

        public TaskStation ClaimedStation => claimedStation;

        private TaskStation[] stations;
        private TaskStation target;
        private Vector3 usePoint;
        private Vector3 lookPoint;
        private float workTimer;
        private float postWorkCooldown;
        private float idleCheckTimer;
        private int picksRemaining;
        private int fruitStartStep = -1;

        public BotTaskAgent(PlayerState playerState, BotController botController)
        {
            state = playerState;
            controller = botController;
        }

        public bool HasActiveTarget => target != null;

        /// <summary>True while the agent owns the body: walking to / working at a target or finishing a short pause.</summary>
        public bool IsBusy => target != null || postWorkCooldown > 0f;

        public TaskStation Target => target;

        public void Reset()
        {
            ReleaseClaim();
            target = null;
            workTimer = 0f;
            postWorkCooldown = 0f;
            idleCheckTimer = 0f;
            picksRemaining = 0;
            fruitStartStep = -1;
            blacklistUntil.Clear();
        }

        /// <summary>Drops the active target and its station claim without clearing the blacklist.</summary>
        public void CancelActive()
        {
            ReleaseClaim();
            target = null;
            workTimer = 0f;
            picksRemaining = 0;
            fruitStartStep = -1;
        }

        private void ReleaseClaim()
        {
            if (claimedStation == null) return;
            if (StationClaims.TryGetValue(claimedStation, out BotTaskAgent owner) && ReferenceEquals(owner, this))
            {
                StationClaims.Remove(claimedStation);
            }
            claimedStation = null;
        }

        private static bool IsClaimedByOther(TaskStation station, BotTaskAgent self)
        {
            if (!StationClaims.TryGetValue(station, out BotTaskAgent owner)) return false;
            if (owner == null || ReferenceEquals(owner, self) || owner.claimedStation != station || owner.target != station)
            {
                StationClaims.Remove(station);
                return false;
            }
            return true;
        }

        public void Tick(float dt)
        {
            if (state == null || controller == null || !state.CanCompleteTasks) return;

            if (postWorkCooldown > 0f)
            {
                postWorkCooldown = Mathf.Max(0f, postWorkCooldown - dt);
                if (target == null) return;
            }

            if (target == null)
            {
                if (idleCheckTimer > 0f)
                {
                    idleCheckTimer -= dt;
                    return;
                }
                if (!TryChooseTarget())
                {
                    idleCheckTimer = IdleRetrySeconds;
                    return;
                }
            }

            if (target == null) return;

            if (!IsCandidate(target, Time.time))
            {
                Debug.Log($"[Bot] {state.DisplayName} dropped task '{target.StationId}' (no longer available).");
                ClearTarget(FailedPauseSeconds);
                return;
            }

            if (controller.Arrived)
            {
                controller.Face(lookPoint);
                controller.SetWorking(true);
                workTimer -= dt;
                if (workTimer <= 0f) CompleteWork();
                return;
            }

            if (controller.GoalFailed)
            {
                Debug.Log($"[Bot] {state.DisplayName} could not reach {target.StationId} (stuck at {controller.Position}); dropping task.");
                Blacklist(target, BlacklistSeconds);
                ClearTarget(FailedPauseSeconds);
                return;
            }

            controller.SetWorking(false);
            if (!controller.HasGoal)
            {
                if (!controller.GoTo(usePoint))
                {
                    Blacklist(target, BlacklistSeconds);
                    ClearTarget(FailedPauseSeconds);
                }
            }
        }

        // ------------------------------------------------------------------ selection

        private int TaskCap()
        {
            return Mathf.Max(1, state.Tasks.TasksRequired - 1);
        }

        private bool CreditedWorkLeft()
        {
            if (state.Tasks == null) return false;
            return state.Tasks.TasksCompleted < TaskCap();
        }

        private bool TryChooseTarget()
        {
            if (state.Tasks == null || !CreditedWorkLeft()) return false;
            CacheStations();
            float now = Time.time;
            Vector3 position = controller.Position;

            DataTaskManager dataManager = DataTaskManager.Instance;
            PlayerDataTaskProgress dataProgress = state.DataProgress;
            if (dataManager != null && dataProgress != null && dataProgress.HasAnyDownload && !dataProgress.HasUploaded)
            {
                TaskStation chain = PickDataChain(dataManager, dataProgress, now, position);
                if (chain != null)
                {
                    SetTarget(chain);
                    return true;
                }
            }

            FruitTaskManager fruitManager = FruitTaskManager.Instance;
            PlayerFruitProgress fruitProgress = state.FruitProgress;
            if (fruitManager != null && fruitProgress != null && fruitManager.IsPlanReady
                && fruitProgress.CurrentStep > 0 && fruitProgress.CurrentStep < fruitManager.TreeCount)
            {
                FruitTree nextTree = FindExpectedTree(fruitManager, fruitProgress.CurrentStep);
                if (nextTree != null && IsCandidate(nextTree, now))
                {
                    SetTarget(nextTree);
                    return true;
                }
            }

            // Each bot leans toward one task family (id % 4: code, wire, data, fruit) so the table
            // spreads across all station types instead of everyone farming the nearest keypad.
            int preferredKind = Mathf.Abs(state.PlayerId) % 4;
            TaskStation bestPreferred = null;
            float bestPreferredDistance = float.MaxValue;
            TaskStation bestAny = null;
            float bestAnyDistance = float.MaxValue;
            for (int i = 0; i < stations.Length; i++)
            {
                TaskStation station = stations[i];
                if (!IsCandidate(station, now)) continue;
                float distance = FlatManhattan(station.transform.position, position) + Random.Range(0f, 2.5f);
                if (distance < bestAnyDistance)
                {
                    bestAnyDistance = distance;
                    bestAny = station;
                }
                if (KindIndex(station) == preferredKind && distance < bestPreferredDistance)
                {
                    bestPreferredDistance = distance;
                    bestPreferred = station;
                }
            }

            TaskStation best = bestPreferred != null && (bestAny == null || Random.value < 0.75f) ? bestPreferred : bestAny;
            if (best == null) return false;
            SetTarget(best);
            return true;
        }

        private TaskStation PickDataChain(DataTaskManager manager, PlayerDataTaskProgress progress, float now, Vector3 position)
        {
            if (progress.HasAllDownloads)
            {
                DataTaskStation upload = manager.UploadStation;
                if (upload != null && IsCandidate(upload, now)) return upload;
                return null;
            }

            TaskStation best = null;
            float bestDistance = float.MaxValue;
            for (int i = 0; i < stations.Length; i++)
            {
                if (!(stations[i] is DataTaskStation data) || data.Kind != DataStationKind.Download) continue;
                if (!IsCandidate(data, now)) continue;
                float distance = FlatManhattan(data.transform.position, position);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = data;
                }
            }
            return best;
        }

        private FruitTree FindExpectedTree(FruitTaskManager manager, int step)
        {
            for (int i = 0; i < stations.Length; i++)
            {
                if (stations[i] is FruitTree tree && manager.IsExpectedTree(step, tree)) return tree;
            }
            return null;
        }

        private bool IsCandidate(TaskStation station, float now)
        {
            if (station == null || state == null || !state.CanCompleteTasks) return false;
            if (blacklistUntil.TryGetValue(station, out float until) && now < until) return false;
            if (IsClaimedByOther(station, this)) return false;
            if (state.Role == PlayerRole.Healthy && station.IsContaminated) return false;

            if (station is CodeTask || station is WireTask)
            {
                return state.Tasks != null && !state.Tasks.HasCompleted(station.StationId);
            }

            if (station is DataTaskStation data)
            {
                DataTaskManager manager = DataTaskManager.Instance;
                PlayerDataTaskProgress progress = state.DataProgress;
                if (manager == null || progress == null || progress.HasUploaded) return false;
                if (data.Kind == DataStationKind.Download)
                {
                    return progress.DownloadedCount < progress.RequiredDownloads
                        && manager.IsDownloadStationActive(StationId(data))
                        && !progress.HasDownloaded(StationId(data));
                }
                return manager.UploadStation == data && progress.HasAllDownloads && progress.CanUpload;
            }

            if (station is FruitTree tree)
            {
                FruitTaskManager manager = FruitTaskManager.Instance;
                PlayerFruitProgress progress = state.FruitProgress;
                if (manager == null || progress == null || !manager.IsPlanReady) return false;
                int step = progress.CurrentStep;
                if (step < 0 || step >= manager.TreeCount) return false;
                return manager.IsExpectedTree(step, tree);
            }

            return false;
        }

        private static string StationId(TaskStation station)
        {
            return station.StationId;
        }

        private void SetTarget(TaskStation station)
        {
            ReleaseClaim();
            target = station;
            claimedStation = station;
            StationClaims[station] = this;
            usePoint = InfectedMapLayout.UsePointFor(station, out lookPoint);
            workTimer = WorkDurationFor(station, state.PlayerId);
            fruitStartStep = -1;

            if (station is FruitTree)
            {
                FruitTaskManager fruitManager = FruitTaskManager.Instance;
                picksRemaining = fruitManager != null ? fruitManager.FruitsPerTree : 1;
                fruitStartStep = state.FruitProgress != null ? state.FruitProgress.CurrentStep : 0;
            }
            else
            {
                picksRemaining = 1;
            }

            postWorkCooldown = 0f;
            idleCheckTimer = 0f;

            if (!controller.GoTo(usePoint))
            {
                Debug.Log($"[Bot] {state.DisplayName} cannot path to {station.StationId} from {controller.Position} (use spot {usePoint}).");
                Blacklist(station, BlacklistSeconds);
                ClearTarget(FailedPauseSeconds);
            }
        }

        private static float WorkDurationFor(TaskStation station, int playerId)
        {
            if (station is CodeTask) return 1.7f + 0.12f * Mathf.Abs(playerId % 3);
            if (station is WireTask) return 2.1f;
            if (station is DataTaskStation data) return data.HoldDuration;
            if (station is FruitTree tree) return tree.HoldDuration;
            return 1.5f;
        }

        // ------------------------------------------------------------------ work

        private void CompleteWork()
        {
            TaskStation current = target;
            if (current == null) return;

            if (current is FruitTree fruitTree)
            {
                CompleteFruitPick(fruitTree);
                return;
            }

            int before = state.Tasks != null ? state.Tasks.TasksCompleted : 0;
            bool ok;
            // Route every bot completion through the authority so the same credit/risk path a server (and the
            // local player) will run is used; the authority validates and delegates back to the station primitive.
            if (current is CodeTask code) ok = GameAuthority.Current.SubmitCode(state.PlayerId, code.StationId, code.CurrentCode).IsOk;
            else if (current is WireTask wire) ok = GameAuthority.Current.SubmitWire(state.PlayerId, wire.StationId, true).IsOk;
            else if (current is DataTaskStation data) ok = GameAuthority.Current.CompleteHold(state.PlayerId, data.StationId).IsOk;
            else ok = false;

            if (!ok)
            {
                Debug.Log($"[Bot] {state.DisplayName} work at {current.StationId} was refused (at {controller.Position}, arrived={controller.Arrived}).");
                Blacklist(current, BlacklistSeconds);
                ClearTarget(FailedPauseSeconds);
                return;
            }

            int after = state.Tasks != null ? state.Tasks.TasksCompleted : 0;
            if (after > before)
            {
                Debug.Log($"[Bot] {state.DisplayName} completed {current.StationId} ({after}/{TaskCap()} bot credits, {state.Tasks.TasksCompleted}/{state.Tasks.TasksRequired} shown).");
            }
            else if (state.DataProgress != null)
            {
                Debug.Log($"[Bot] {state.DisplayName} downloaded data at {current.StationId} ({state.DataProgress.DownloadedCount}/{state.DataProgress.RequiredDownloads}).");
            }
            FinishTarget();
        }

        private void CompleteFruitPick(FruitTree tree)
        {
            bool picked = GameAuthority.Current.PickFruit(state.PlayerId, tree.TreeIndex).IsOk;
            if (!picked)
            {
                Debug.Log($"[Bot] {state.DisplayName} pick at Tree {tree.TreeIndex} was refused (step {state.FruitProgress?.CurrentStep}, at {controller.Position}).");
                Blacklist(tree, BlacklistSeconds);
                ClearTarget(FailedPauseSeconds);
                return;
            }

            picksRemaining--;
            int currentStep = state.FruitProgress != null ? state.FruitProgress.CurrentStep : fruitStartStep + 1;
            bool treeFinished = currentStep != fruitStartStep;
            if (!treeFinished && picksRemaining > 0)
            {
                workTimer = tree.HoldDuration;
                return;
            }

            Debug.Log($"[Bot] {state.DisplayName} picked Tree {tree.TreeIndex} ({Mathf.Min(currentStep, TreeCountSafe())}/{TreeCountSafe()} trees in order).");
            FinishTarget();
        }

        private int TreeCountSafe()
        {
            FruitTaskManager manager = FruitTaskManager.Instance;
            return manager != null ? manager.TreeCount : 0;
        }

        private void FinishTarget()
        {
            ReleaseClaim();
            target = null;
            postWorkCooldown = Random.Range(FinishPauseMin, FinishPauseMax);
            idleCheckTimer = 0f;
            controller.SetWorking(false);
            controller.ClearFace();
            controller.CancelGoal();
        }

        private void ClearTarget(float pauseSeconds)
        {
            ReleaseClaim();
            target = null;
            postWorkCooldown = Mathf.Max(postWorkCooldown, pauseSeconds);
            idleCheckTimer = 0f;
            controller.SetWorking(false);
            controller.ClearFace();
            controller.CancelGoal();
        }

        private void Blacklist(TaskStation station, float seconds)
        {
            if (station == null) return;
            blacklistUntil[station] = Time.time + seconds;
        }

        private void CacheStations()
        {
            if (stations != null) return;
            stations = Object.FindObjectsOfType<TaskStation>(true);
        }

        private static int KindIndex(TaskStation station)
        {
            if (station is CodeTask) return 0;
            if (station is WireTask) return 1;
            if (station is DataTaskStation) return 2;
            if (station is FruitTree) return 3;
            return -1;
        }

        private static float FlatManhattan(Vector3 a, Vector3 b)
        {
            return Mathf.Abs(a.x - b.x) + Mathf.Abs(a.z - b.z);
        }
    }
}
