using System;

namespace Infected
{
    /// <summary>
    /// What a lock owner wants blocked while it holds a lease (see PlayerControlLock).
    /// Leases are counted per (owner, flags) pair; flags from all live leases are OR-aggregated.
    /// </summary>
    [Flags]
    public enum ControlLockFlags
    {
        None = 0,
        Movement = 1 << 0,
        Look = 1 << 1,
        Interaction = 1 << 2,
        /// <summary>Unlocks/shows the OS cursor and makes ApplyCursor use the free state while held.</summary>
        CursorFree = 1 << 3,

        /// <summary>Full modal task lock: no movement, no look, no interaction, cursor unlocked.</summary>
        ModalTask = Movement | Look | Interaction | CursorFree
    }
}
