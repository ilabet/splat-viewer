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
            if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()) return;
            if (Id != UUID.Zero) Tapped?.Invoke(Id);
        }
    }
}
