using UnityEngine;

namespace Infected
{
    /// <summary>
    /// Picks the baked student outfit set for the current lobby session. Both the base cast and the
    /// alternate reserve cast are built under the owner's CastRoot; only the one matching
    /// LobbySession.CastRotation stays active so bots and lobby actors show the same students.
    /// </summary>
    [DisallowMultipleComponent]
    public class StudentCastSelector : MonoBehaviour
    {
        [SerializeField] private GameObject baseSet;
        [SerializeField] private GameObject alternateSet;

        private void Awake()
        {
            Apply(LobbySession.CastRotation);
        }

        public void Apply(int rotation)
        {
            bool useAlternate = LobbySession.CastSetCount > 1 && ((rotation % LobbySession.CastSetCount) + LobbySession.CastSetCount) % LobbySession.CastSetCount == 1;
            if (baseSet != null && baseSet.activeSelf == useAlternate) baseSet.SetActive(!useAlternate);
            if (alternateSet != null && alternateSet.activeSelf == !useAlternate) alternateSet.SetActive(useAlternate);
        }
    }
}
