using System;
using UnityEngine;

namespace Infected
{
    /// <summary>
    /// Per-player inventory. One carry slot (USB drive, jerrycan, ...).
    /// Lives on the player object, never on a global singleton, so every player owns their own items.
    /// </summary>
    public class PlayerInventory : MonoBehaviour
    {
        [SerializeField] private CarryItemType carriedItem = CarryItemType.None;

        /// <summary>(inventory, newItem)</summary>
        public event Action<PlayerInventory, CarryItemType> Changed;

        public CarryItemType CarriedItem => carriedItem;
        public bool HasItem => carriedItem != CarryItemType.None;

        public bool Has(CarryItemType type)
        {
            return type != CarryItemType.None && carriedItem == type;
        }

        /// <summary>Places an item in the carry slot if the hands are empty. Returns false if occupied.</summary>
        public bool TryCarry(CarryItemType type)
        {
            if (type == CarryItemType.None) return false;
            if (carriedItem != CarryItemType.None) return carriedItem == type;
            SetItem(type);
            return true;
        }

        /// <summary>Forces the carry slot to the given item (used by task chains such as USB data downloads).</summary>
        public void SetItem(CarryItemType type)
        {
            if (carriedItem == type) return;
            carriedItem = type;
            Changed?.Invoke(this, carriedItem);
        }

        public bool RemoveItem(CarryItemType type)
        {
            if (carriedItem != type) return false;
            SetItem(CarryItemType.None);
            return true;
        }

        /// <summary>
        /// Releases the carry slot for a droppable world item. The USB drive is data payload, not cargo, and stays
        /// in hand; empty hands drop nothing. Fires Changed when an item was dropped.
        /// </summary>
        public bool TryDrop(out CarryItemType dropped)
        {
            if (carriedItem == CarryItemType.None || carriedItem == CarryItemType.UsbDrive)
            {
                dropped = CarryItemType.None;
                return false;
            }

            dropped = carriedItem;
            SetItem(CarryItemType.None);
            return true;
        }

        public void Clear()
        {
            SetItem(CarryItemType.None);
        }
    }
}
