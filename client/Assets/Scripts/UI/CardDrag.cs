// A card's picture area, as a thing a thumb can push.
//
// The home screen's row of cards is a shelf: you drag across it and it gives a little, then settles.
// A drag never opens anything and a tap always does, so the two never fight each other.
using UnityEngine;
using UnityEngine.EventSystems;

namespace SplatViewer.UI
{
    public sealed class CardDrag : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler, IPointerClickHandler
    {
        public System.Action OnTap;
        public System.Action<float> Moved;        // the horizontal distance moved, in canvas pixels

        bool _dragged;
        Vector2 _from;

        public void OnBeginDrag(PointerEventData e) { _dragged = false; _from = e.position; }
        public void OnDrag(PointerEventData e) { _dragged = true; Moved?.Invoke(e.position.x - _from.x); }
        public void OnEndDrag(PointerEventData e) { }
        public void OnPointerClick(PointerEventData e) { if (!_dragged) OnTap?.Invoke(); }
    }
}
