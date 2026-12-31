namespace Infected
{
    /// <summary>
    /// Per-player role in the social deduction loop.
    /// Stored on <see cref="PlayerState"/> so it can later be driven by a server / Netcode / Mirror / Photon.
    /// </summary>
    public enum PlayerRole
    {
        /// <summary>Crew member, not infected. Can complete tasks and be infected.</summary>
        Healthy = 0,

        /// <summary>Crew member that has been infected by contaminated tasks. Still counts as crew for tasks.</summary>
        Infected = 1,

        /// <summary>The Cursed Imposter. Can contaminate tasks and use the vent network. Cannot complete crew tasks.</summary>
        CursedImposter = 2,

        /// <summary>Voted out. Cannot do tasks, use vents, or contribute to either win condition.</summary>
        Exiled = 3
    }
}
