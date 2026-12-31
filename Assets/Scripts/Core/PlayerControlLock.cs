using System;
using System.Collections.Generic;
using UnityEngine;

namespace Infected
{
    /// <summary>
    /// Centralized, per-player movement / look / interaction / cursor lock arbitration.
    /// Any system (modal task UI, vents, exile, future cutscenes) acquires leases with an owner key and flags,
    /// and releases them when done. Leases are reference-counted per (owner, flags): two Acquire calls with the
    /// same owner and flags need two matching Release(owner, flags) calls, or one Release(owner) that drops every
    /// lease the owner holds. Unity-object owners are dropped automatically when destroyed; plain C# owners are
    /// held weakly so an unreleased lease cannot pin a lock forever once the owner is collected.
    /// When the last lease is released the cursor and controls return to the normal first-person baseline.
    /// </summary>
    public class PlayerControlLock : MonoBehaviour
    {
        private sealed class LockEntry
        {
            // Strong reference for UnityEngine.Object owners (destroyed-object detection uses the Unity null overload).
            public object Owner;
            // Weak reference for plain C# owners so a forgotten Release cannot leak the lock past GC.
            public WeakReference WeakOwner;
            public ControlLockFlags Flags;
            public int Count;

            public bool IsAlive()
            {
                if (WeakOwner != null) return WeakOwner.IsAlive && WeakOwner.Target != null;
                return !(Owner is UnityEngine.Object unityObject && unityObject == null);
            }

            public bool Matches(object owner)
            {
                if (owner == null) return false;
                if (WeakOwner != null)
                {
                    object target = WeakOwner.Target;
                    return target != null && ReferenceEquals(target, owner);
                }
                return ReferenceEquals(Owner, owner);
            }
        }

        [SerializeField] private FirstPersonController motor;
        [SerializeField] private PlayerInteractor interactor;

        [Tooltip("Only the local player should move the OS cursor.")]
        [SerializeField] private bool applyCursor = true;

        [Tooltip("Cursor state when no lock requests a free cursor.")]
        [SerializeField] private bool cursorBaselineFree = false;

        private readonly List<LockEntry> entries = new List<LockEntry>();

        // True while the component is torn down (OnDisable/OnDestroy): Recompute still updates flags and the
        // motor/interactor, but never drives the OS cursor until OnEnable re-adopts it.
        private bool cursorSuppressed;
        private int cancellationCount;

        /// <summary>
        /// Raised when this component is disabled or destroyed while leases are still held. Owners live on other
        /// GameObjects (HUD panels, vent controller) and should close/cancel their modal state and Release here.
        /// Leases that are not released stay recorded so re-enabling the component restores the exact same block.
        /// </summary>
        public event Action<PlayerControlLock> LocksCancelled;

        public bool MovementLocked { get; private set; }
        public bool LookLocked { get; private set; }
        public bool InteractionLocked { get; private set; }
        public bool CursorFree { get; private set; }
        public bool AnyLocked => MovementLocked || LookLocked || InteractionLocked || CursorFree;

        /// <summary>Number of times held leases were cancelled by teardown (disable or destroy).</summary>
        public int CancellationCount => cancellationCount;

        /// <summary>True while at least one live lease is recorded (destroyed/collected owners are ignored).</summary>
        public bool HasActiveLeases
        {
            get
            {
                for (int i = 0; i < entries.Count; i++)
                {
                    if (entries[i].IsAlive()) return true;
                }
                return false;
            }
        }

        private void Awake()
        {
            if (motor == null) motor = GetComponent<FirstPersonController>();
            if (interactor == null) interactor = GetComponent<PlayerInteractor>();
        }

        private void Start()
        {
            // Apply the baseline once so the first frame starts with a locked cursor.
            Recompute();
        }

        private void OnEnable()
        {
            // Re-adopt cursor ownership and re-apply any leases kept across a disable (e.g. a panel still open
            // while the player rig was toggled off and back on).
            cursorSuppressed = false;
            Recompute();
        }

        private void OnDisable()
        {
            // Teardown is not "release to the locked gameplay baseline": an open modal panel on HUD_Root must stay
            // clickable, and a disabled player rig must hand a free cursor to menus/next scene. Held leases and the
            // blocked motor/interactor state are kept so re-enabling restores the lock instead of silently
            // unblocking an open panel.
            cursorSuppressed = true;
            PruneDestroyed();
            bool objectTeardown = !gameObject.activeInHierarchy;

            if (entries.Count > 0)
            {
                // Component-only disable while the object is alive: keep the aggregate cursor policy (modal stays
                // free, vent stays locked). Object teardown: always hand the OS cursor back.
                if (objectTeardown) ReleaseCursorToOS();
                else ApplyCursor(CursorFree || cursorBaselineFree);

                cancellationCount++;
                Action<PlayerControlLock> handler = LocksCancelled;
                if (handler != null) handler(this);
            }

            if (entries.Count == 0)
            {
                ResetFlagsAndBlocking();
                // Component-only disable with nothing held: the player keeps playing, so hold the normal capture
                // baseline. Object teardown: release to None/visible instead of locking on the way out.
                if (objectTeardown) ReleaseCursorToOS();
                else ApplyCursor(cursorBaselineFree);
            }
        }

        private void OnDestroy()
        {
            cursorSuppressed = true;
            bool hadLeases = HasActiveLeases;

            entries.Clear();
            ResetFlagsAndBlocking();
            ReleaseCursorToOS();

            if (hadLeases)
            {
                cancellationCount++;
                Action<PlayerControlLock> handler = LocksCancelled;
                LocksCancelled = null;
                if (handler != null) handler(this);
            }
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            if (!hasFocus || cursorSuppressed) return;
            // Re-assert the cursor policy when focus returns; the OS/Editor can drop the lock without a click
            // ever reaching Update's self-heal branch.
            Recompute();
        }

        private void Update()
        {
            // Regain cursor lock after Esc/alt-tab when no lock wants a free cursor.
            if (applyCursor && !cursorSuppressed && !CursorFree && !cursorBaselineFree
                && Cursor.lockState != CursorLockMode.Locked
                && Input.GetMouseButtonDown(0))
            {
                ApplyCursor(false);
            }
        }

        private void LateUpdate()
        {
            // Drop owners destroyed/collected this frame so nothing can hold a lock forever; only recompute on change.
            if (PruneDestroyed()) Recompute();
        }

        /// <summary>
        /// Acquires one lease for this owner with the given flags. Leases are keyed by (owner, flags) and counted:
        /// calling twice with the same owner and flags requires two Release(owner, flags) calls, or one
        /// Release(owner) to drop every lease the owner holds. A destroyed Unity owner or null owner is ignored.
        /// </summary>
        public void Acquire(object owner, ControlLockFlags flags)
        {
            if (owner == null) return;
            if (owner is UnityEngine.Object unityOwner && unityOwner == null) return;

            PruneDestroyed();

            LockEntry entry = FindEntry(owner, flags);
            if (entry == null)
            {
                entry = new LockEntry { Flags = flags, Count = 1 };
                if (owner is UnityEngine.Object) entry.Owner = owner;
                else entry.WeakOwner = new WeakReference(owner);
                entries.Add(entry);
            }
            else
            {
                entry.Count++;
            }

            Recompute();
        }

        /// <summary>Releases every lease held by the given owner (all flags). Safe to call if it was never held.</summary>
        public void Release(object owner)
        {
            if (owner == null) return;

            PruneDestroyed();
            for (int i = entries.Count - 1; i >= 0; i--)
            {
                if (entries[i].Matches(owner))
                {
                    entries.RemoveAt(i);
                }
            }

            Recompute();
        }

        /// <summary>Releases one lease for the given (owner, flags) pair. Removes the lease when its count reaches zero.</summary>
        public void Release(object owner, ControlLockFlags flags)
        {
            if (owner == null) return;

            PruneDestroyed();
            LockEntry entry = FindEntry(owner, flags);
            if (entry != null)
            {
                entry.Count--;
                if (entry.Count <= 0) entries.Remove(entry);
            }

            Recompute();
        }

        public bool HasLock(object owner)
        {
            if (owner == null) return false;
            // Pruning here must also recompute, otherwise a destroyed owner removed by a query would never be
            // noticed by LateUpdate and the lock would stay applied forever.
            if (PruneDestroyed()) Recompute();

            for (int i = 0; i < entries.Count; i++)
            {
                if (entries[i].Matches(owner)) return true;
            }
            return false;
        }

        public void ReleaseAll()
        {
            entries.Clear();
            Recompute();
        }

        /// <summary>
        /// True when any PlayerControlLock in the loaded scene still holds a live lease or reports a lock.
        /// Global debug hotkeys (F1 phase skip, F2 role cycle, F5 round restart) should return early while this
        /// is true so they cannot fire while a modal panel or vent holds the player.
        /// </summary>
        public static bool IsAnyLockHeld()
        {
            PlayerControlLock[] locks = UnityEngine.Object.FindObjectsOfType<PlayerControlLock>(true);
            for (int i = 0; i < locks.Length; i++)
            {
                PlayerControlLock candidate = locks[i];
                if (candidate == null) continue;
                if (candidate.HasActiveLeases || candidate.AnyLocked) return true;
            }
            return false;
        }

        /// <summary>Removes destroyed Unity owners and collected plain-C# owners. Pure removal; callers recompute.</summary>
        private bool PruneDestroyed()
        {
            bool removed = false;
            for (int i = entries.Count - 1; i >= 0; i--)
            {
                if (!entries[i].IsAlive())
                {
                    entries.RemoveAt(i);
                    removed = true;
                }
            }
            return removed;
        }

        private LockEntry FindEntry(object owner, ControlLockFlags flags)
        {
            for (int i = 0; i < entries.Count; i++)
            {
                LockEntry entry = entries[i];
                if (entry.Flags == flags && entry.Matches(owner)) return entry;
            }
            return null;
        }

        private void Recompute()
        {
            PruneDestroyed();

            ControlLockFlags aggregate = ControlLockFlags.None;
            for (int i = 0; i < entries.Count; i++)
            {
                aggregate |= entries[i].Flags;
            }

            MovementLocked = (aggregate & ControlLockFlags.Movement) != 0;
            LookLocked = (aggregate & ControlLockFlags.Look) != 0;
            InteractionLocked = (aggregate & ControlLockFlags.Interaction) != 0;
            CursorFree = (aggregate & ControlLockFlags.CursorFree) != 0;

            if (motor != null) motor.SetBlocked(MovementLocked, LookLocked);
            if (interactor != null) interactor.SetBlockedByLock(InteractionLocked);

            if (!cursorSuppressed) ApplyCursor(CursorFree || cursorBaselineFree);
        }

        private void ResetFlagsAndBlocking()
        {
            MovementLocked = false;
            LookLocked = false;
            InteractionLocked = false;
            CursorFree = false;

            if (motor != null) motor.SetBlocked(false, false);
            if (interactor != null) interactor.SetBlockedByLock(false);
        }

        private void ApplyCursor(bool free)
        {
            if (!applyCursor) return;

            if (free)
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
            else
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }
        }

        /// <summary>Hands the OS cursor back on teardown: never leave it locked/hidden for a menu or the next scene.</summary>
        private void ReleaseCursorToOS()
        {
            if (!applyCursor) return;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }
    }
}
