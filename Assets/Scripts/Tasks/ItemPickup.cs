using UnityEngine;

namespace Infected
{
    /// <summary>
    /// Simple world pickup that places an item in the interacting player's own inventory
    /// (e.g. Jerrycan for the future Fuel Generator task). One carry slot per player.
    /// </summary>
    public class ItemPickup : MonoBehaviour, IInteractable
    {
        [SerializeField] private CarryItemType itemType = CarryItemType.Jerrycan;
        [SerializeField] private string displayName = "Jerrycan";

        public CarryItemType ItemType => itemType;

        /// <summary>
        /// First world pickup carrying the given item type (inactive pickups preferred so a dropped item restores
        /// the one that was taken). Only called on a drop, so the scene scan is cold-path.
        /// </summary>
        public static ItemPickup FindFor(CarryItemType type)
        {
            if (type == CarryItemType.None) return null;
            ItemPickup[] pickups = FindObjectsOfType<ItemPickup>(true);
            ItemPickup activeMatch = null;
            for (int i = 0; i < pickups.Length; i++)
            {
                ItemPickup pickup = pickups[i];
                if (pickup == null || pickup.itemType != type) continue;
                if (!pickup.gameObject.activeSelf) return pickup;
                if (activeMatch == null) activeMatch = pickup;
            }
            return activeMatch;
        }

        public InteractionPrompt GetPrompt(PlayerInteractor interactor)
        {
            if (itemType == CarryItemType.None) return InteractionPrompt.None;

            PlayerState player = interactor != null ? interactor.PlayerState : null;
            if (player == null || player.Inventory == null || !player.CanCompleteTasks) return InteractionPrompt.None;

            if (player.Inventory.HasItem)
            {
                string held = CarryItemInfo.GetDisplayName(player.Inventory.CarriedItem);
                return new InteractionPrompt($"Hands full — carrying {held}", false);
            }

            return new InteractionPrompt($"[E] Pick up {displayName}", true);
        }

        public void Interact(PlayerInteractor interactor)
        {
            if (itemType == CarryItemType.None) return;

            PlayerState player = interactor != null ? interactor.PlayerState : null;
            if (player == null || player.Inventory == null || player.Inventory.HasItem) return;
            if (!player.CanCompleteTasks) return;

            if (!player.Inventory.TryCarry(itemType)) return;

            if (player.IsLocalPlayer) Sfx.Play(SfxId.ItemPickup);
            gameObject.SetActive(false);
            Debug.Log($"[ItemPickup] {player.DisplayName} picked up {displayName}.");
        }

        /// <summary>Reactivates the pickup in the world (dropped item or round reset). Returns true when active afterwards.</summary>
        public bool Restore()
        {
            if (itemType == CarryItemType.None) return false;
            if (!gameObject.activeSelf) gameObject.SetActive(true);
            return gameObject.activeSelf;
        }

        public void ResetForRound()
        {
            if (itemType == CarryItemType.None) return;
            Restore();
        }
    }
}
