namespace Infected
{
    /// <summary>
    /// Single-hand carry item. Inventory is stored per-player on <see cref="PlayerInventory"/>.
    /// Extend this enum for future physical tasks (fuel generator, keycards, etc.).
    /// </summary>
    public enum CarryItemType
    {
        None = 0,
        UsbDrive = 1,
        Jerrycan = 2
    }

    public static class CarryItemInfo
    {
        public static string GetDisplayName(CarryItemType type)
        {
            switch (type)
            {
                case CarryItemType.UsbDrive: return "USB Drive";
                case CarryItemType.Jerrycan: return "Jerrycan";
                default: return "Empty hands";
            }
        }
    }
}
