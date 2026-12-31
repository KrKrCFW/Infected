namespace Infected
{
    /// <summary>Every procedural one-shot in the game. Indices are array slots in SfxDirector (do not reorder casually).</summary>
    public enum SfxId
    {
        TaskComplete = 0,
        ContaminationStab = 1,
        HoldTick = 2,
        HoldComplete = 3,
        UiOpen = 4,
        UiClose = 5,
        WireConnect = 6,
        ErrorBuzz = 7,
        VentEnter = 8,
        VentTravel = 9,
        VentExit = 10,
        ItemPickup = 11,
        RoleSwitch = 12,
        WinStinger = 13,
        LoseStinger = 14,
        FlashlightClick = 15,
        Count = 16
    }
}
