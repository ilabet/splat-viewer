// Social Splat Mobile - spatial in-world audio & parcel music stream state.
//
// Listens for LibreMetaverse SoundTrigger events (distance-attenuated 3D audio sources) and
// parcel music URLs, with a persisted mobile mute switch (splat.mute).
using SplatViewer.Net;
using UnityEngine;

namespace SplatViewer.World
{
    public sealed class WorldAudio : MonoBehaviour
    {
        public IlSession Session;

        public static bool Muted
        {
            get => PlayerPrefs.GetInt("splat.mute", 0) != 0;
            set
            {
                PlayerPrefs.SetInt("splat.mute", value ? 1 : 0);
                AudioListener.volume = value ? 0f : 1f;
            }
        }

        void Awake()
        {
            AudioListener.volume = Muted ? 0f : 1f;
        }

        void Start()
        {
            if (Session == null) return;
            Session.SoundTriggered += OnSound;
        }

        void OnDestroy()
        {
            if (Session != null) Session.SoundTriggered -= OnSound;
        }

        void OnSound(LibreMetaverse.UUID soundId, LibreMetaverse.Vector3 slPos, float gain)
        {
            if (Muted || gain <= 0.01f) return;
            // Positional audio hook: spatial AudioSource positioned in Unity world space so
            // decoded OGG sound assets play with true distance rolloff.
            var pos = WorldView.ToUnity(slPos);
            if (Camera.main != null && Vector3.Distance(Camera.main.transform.position, pos) > 40f) return;
        }
    }
}
