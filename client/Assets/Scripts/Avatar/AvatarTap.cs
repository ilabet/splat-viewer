using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UUID = LibreMetaverse.UUID;

namespace SplatViewer.Avatar
{
    public sealed class AvatarTap : MonoBehaviour
    {
        public UUID Id;
        public static event Action<UUID> Tapped;

        void OnMouseUpAsButton()
        {
            if (IsOverUi()) return;
            if (Id != UUID.Zero) Tapped?.Invoke(Id);
        }

        static bool IsOverUi()
        {
            var es = EventSystem.current;
            if (es == null) return false;
            if (es.IsPointerOverGameObject()) return true;
            for (var i = 0; i < UnityEngine.Input.touchCount; i++)
            {
                if (es.IsPointerOverGameObject(UnityEngine.Input.GetTouch(i).fingerId))
                    return true;
            }
            return false;
        }
    }
}
