namespace Infected
{
    /// <summary>
    /// Opening stage of a school round, driven by RoundFlowDirector. Independent of GamePhase
    /// (Morning/Day/Dusk/Night/Meeting) so the approved 7-day cycle is untouched.
    /// </summary>
    public enum RoundFlowStage
    {
        /// <summary>Everyone is being dropped into their own room; controls locked, day clock held.</summary>
        Deploying = 0,

        /// <summary>Each student has one first task in their room. Regular tasks and infected abilities are locked.</summary>
        FirstTasks = 1,

        /// <summary>All six first tasks are done: the CursedImposter role is dealt and infected play begins.</summary>
        Revealed = 2
    }
}
