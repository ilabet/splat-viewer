// Social Splat Mobile - spatial in-world audio & parcel music stream state.
//
// Listens for LibreMetaverse SoundTrigger events, downloads OGG sound assets once per UUID
// into a local temp cache, and plays them via pooled 3D AudioSources with distance rolloff.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using LibreMetaverse;
using SplatViewer.Net;
using UnityEngine;
using UnityEngine.Networking;
using Vector3 = UnityEngine.Vector3;

namespace SplatViewer.World
{
    public sealed class WorldAudio : MonoBehaviour
    {
        public IlSession Session;
        public int PoolSize = 8;
        public float MaxDistance = 35f;

        public static bool Muted
        {
            get => PlayerPrefs.GetInt("splat.mute", 0) != 0;
            set
            {
                PlayerPrefs.SetInt("splat.mute", value ? 1 : 0);
                AudioListener.volume = value ? 0f : 1f;
            }
        }

        readonly ConcurrentQueue<(UUID id, Vector3 pos, float gain)> _pending = new();
        readonly ConcurrentQueue<(UUID id, string path, Vector3 pos, float gain)> _readyFiles = new();
        readonly Dictionary<UUID, AudioClip> _clips = new();
        readonly HashSet<UUID> _fetching = new();
        readonly List<AudioSource> _pool = new();
        int _cursor;
        string _cacheDir;

        void Awake()
        {
            AudioListener.volume = Muted ? 0f : 1f;
            try
            {
                _cacheDir = Path.Combine(Application.temporaryCachePath, "slsounds");
                Directory.CreateDirectory(_cacheDir);
            }
            catch { _cacheDir = null; }

            for (int i = 0; i < PoolSize; i++)
            {
                var go = new GameObject("SL Audio " + i);
                go.transform.SetParent(transform, false);
                var src = go.AddComponent<AudioSource>();
                src.spatialBlend = 1f;
                src.rolloffMode = AudioRolloffMode.Logarithmic;
                src.minDistance = 2f;
                src.maxDistance = MaxDistance;
                src.playOnAwake = false;
                _pool.Add(src);
            }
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

        void OnSound(UUID soundId, LibreMetaverse.Vector3 slPos, float gain)
        {
            if (Muted || soundId == UUID.Zero || gain <= 0.01f) return;
            _pending.Enqueue((soundId, WorldView.ToUnity(slPos), Mathf.Clamp01(gain)));
        }

        void Update()
        {
            if (Muted)
            {
                while (_pending.TryDequeue(out _)) { }
                while (_readyFiles.TryDequeue(out _)) { }
                return;
            }
            while (_readyFiles.TryDequeue(out var file))
                _ = LoadAndPlay(file.id, file.path, file.pos, file.gain);
            while (_pending.TryDequeue(out var req))
            {
                if (Camera.main != null && Vector3.Distance(Camera.main.transform.position, req.pos) > MaxDistance)
                    continue;
                if (_clips.TryGetValue(req.id, out var clip))
                {
                    if (clip != null) PlayAt(clip, req.pos, req.gain);
                    continue;
                }
                if (_fetching.Add(req.id))
                    FetchSound(req.id, req.pos, req.gain);
            }
        }

        void FetchSound(UUID soundId, Vector3 pos, float gain)
        {
            var raw = Session?.Raw;
            if (raw == null || string.IsNullOrEmpty(_cacheDir)) return;
            _ = Task.Run(async () =>
            {
                try
                {
                    var asset = await raw.Assets.RequestAssetAsync(soundId, AssetType.Sound, false, CancellationToken.None);
                    if (asset?.AssetData == null || asset.AssetData.Length == 0) return;
                    var path = Path.Combine(_cacheDir, soundId + ".ogg");
                    File.WriteAllBytes(path, asset.AssetData);
                    _readyFiles.Enqueue((soundId, path, pos, gain));
                }
                catch { }
            });
        }

        async System.Threading.Tasks.Task LoadAndPlay(UUID soundId, string path, Vector3 pos, float gain)
        {
            try
            {
                using var req = UnityWebRequestMultimedia.GetAudioClip("file://" + path, AudioType.OGGVORBIS);
                var op = req.SendWebRequest();
                while (!op.isDone) await System.Threading.Tasks.Task.Yield();
                if (req.result != UnityWebRequest.Result.Success) return;
                var clip = DownloadHandlerAudioClip.GetContent(req);
                if (clip == null) return;
                _clips[soundId] = clip;
                if (!Muted) PlayAt(clip, pos, gain);
            }
            catch { }
        }

        void PlayAt(AudioClip clip, Vector3 pos, float gain)
        {
            if (_pool.Count == 0) return;
            AudioSource src = null;
            for (int i = 0; i < _pool.Count; i++)
            {
                var candidate = _pool[(_cursor + i) % _pool.Count];
                if (!candidate.isPlaying) { src = candidate; _cursor = (_cursor + i + 1) % _pool.Count; break; }
            }
            if (src == null)
            {
                src = _pool[_cursor++ % _pool.Count];
                src.Stop();
            }
            src.transform.position = pos;
            src.clip = clip;
            src.volume = gain;
            src.Play();
        }
    }
}
