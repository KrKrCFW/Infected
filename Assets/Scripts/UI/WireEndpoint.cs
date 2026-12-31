using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Infected
{
    /// <summary>
    /// Pointer target for one wire port inside <see cref="WirePanel"/>.
    /// Left ports start a drag; right ports are drop targets resolved by the panel via EventSystem.RaycastAll.
    /// </summary>
    public class WireEndpoint : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler
    {
        private WirePanel panel;
        private int index;
        private bool isLeft;
        private Image image;

        public int Index => index;
        public bool IsLeft => isLeft;
        public Image Image => image;

        public void Configure(WirePanel owner, int portIndex, bool leftSide)
        {
            panel = owner;
            index = portIndex;
            isLeft = leftSide;
            image = GetComponent<Image>();
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            if (panel != null && isLeft) panel.BeginDrag(index, eventData);
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (panel != null && isLeft) panel.UpdateDrag(eventData);
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            if (panel != null && isLeft) panel.EndDrag(eventData);
        }
    }
}
