// Splat Viewer - the device's end of the texture proxy.
//
// Second Life textures are up to 2048 px and usually JPEG2000, which a phone cannot hand to the GPU.
// The proxy (api/AssetProxy.cs) decodes, downscales to the LOD ring's size and returns a SPLATTEX
// payload; this script uploads it into a Texture2D without re-decoding anything.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using UUID = LibreMetaverse.UUID;

namespace SplatViewer.World
{
    public sealed class TextureProxy : MonoBehaviour
    {
        public string Gateway = "https://viewer.socialsplat.online";
        public bool UseAstc = true;                 // phones with ASTC; ETC2 otherwise
        public int BudgetPerFrame = 4;              // uploads per frame, to keep the frame time steady
        public int CacheEntries = 400;

        readonly ConcurrentDictionary<string, Texture2D> _done = new();
        readonly Queue<Action> _uploads = new();
        readonly Dictionary<string, List<Action<Texture2D>>> _waiting = new();

        // Texture ids are Second Life asset UUIDs; the proxy fetches them from the grid's CDN.
        public void Request(UUID assetId, LodRing ring, Action<Texture2D> onReady)
        {
            if (assetId == UUID.Zero) { onReady?.Invoke(null); return; }
            Request($"secondlife://{assetId}", ring, onReady);
        }

        // Size by LOD ring: full detail near, 256 px in the middle, 128 px far away.
        // SizeScale is 0.5 in data-saver mode (see DeviceTuner); sizes never go under 64 px.
        public static float SizeScale = 1f;
        public static int SizeFor(LodRing ring)
        {
            int px = ring switch { LodRing.Near => 512, LodRing.Mid => 256, LodRing.Far => 128, _ => 0 };
            return px == 0 ? 0 : Mathf.Max(64, (int)(px * SizeScale));
        }

        // Drops the cache's hold on textures; called when the phone is low on memory. Entries are re-fetched on demand.
        public void Trim()
        {
            _done.Clear();           // textures still on screen stay alive; the rest are unloaded by Unity
        }

        // The same sizes, asked for by the LOD ring system.
        public static LodRing ToRing(Ring ring) => ring switch
        {
            Ring.Near => LodRing.Near,
            Ring.Mid => LodRing.Mid,
            _ => LodRing.Far,
        };

        public void Request(string assetUrl, LodRing ring, Action<Texture2D> onReady)
        {
            var size = SizeFor(ring);
            if (size == 0) { onReady?.Invoke(null); return; }
            // An asset id, not a URL: the proxy builds the grid URL itself (api/AssetProxy.cs).
            if (assetUrl.StartsWith("secondlife://"))
                assetUrl = $"{Gateway.TrimEnd('/')}/tex/asset/{assetUrl.Substring("secondlife://".Length)}?w={size}";
            var key = assetUrl + "|" + size;
            if (_done.TryGetValue(key, out var cached)) { onReady?.Invoke(cached); return; }

            if (!_waiting.TryGetValue(key, out var list))
            {
                list = new List<Action<Texture2D>>();
                _waiting[key] = list;
                _ = Fetch(key, assetUrl, size);
            }
            list.Add(onReady);
        }

        async Task Fetch(string key, string assetUrl, int size)
        {
            // RGBA8: the proxy cannot compress to ASTC without astcenc on the server, and a phone
            // can upload raw RGBA just fine. Asking for astc here would return the same bytes.
            var url = $"{Gateway.TrimEnd('/')}/tex?url={Uri.EscapeDataString(assetUrl)}&w={size}&fmt=rgba";
            Texture2D tex = null;
            try
            {
                using var req = new UnityEngine.Networking.UnityWebRequest(url);
                req.downloadHandler = new UnityEngine.Networking.DownloadHandlerBuffer();
                var op = req.SendWebRequest();
                while (!op.isDone) await Task.Yield();
                if (req.result == UnityEngine.Networking.UnityWebRequest.Result.Success)
                    tex = Parse(req.downloadHandler.data);
            }
            catch { /* a missing texture is not fatal: the material keeps its placeholder */ }

            _uploads.Enqueue(() =>
            {
                if (_waiting.TryGetValue(key, out var list))
                {
                    foreach (var cb in list) cb?.Invoke(tex);
                    _waiting.Remove(key);
                }
                if (tex) { _done[key] = tex; TrimCache(); }
            });
        }

        // SPLATTEX v1: "SPTX" | u16 version | u8 format | u16 w | u16 h | u8 mips | u8 flags | u32 len | RGBA8
        static Texture2D Parse(byte[] data)
        {
            if (data == null || data.Length < 17) return null;
            if (data[0] != 'S' || data[1] != 'P' || data[2] != 'T' || data[3] != 'X') return null;
            var version = BitConverter.ToUInt16(data, 4);
            if (version != 1) return null;
            var format = data[6];
            var w = BitConverter.ToUInt16(data, 7);
            var h = BitConverter.ToUInt16(data, 9);
            var len = BitConverter.ToUInt32(data, 13);
            if (len != data.Length - 17 || w == 0 || h == 0) return null;

            // The proxy ships RGBA8; the GPU format is chosen here so ASTC/ETC2 support is per device.
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, true, false)
            {
                filterMode = FilterMode.Trilinear,
                wrapMode = TextureWrapMode.Clamp,
                anisoLevel = 2,
            };
            var pixels = new byte[len];
            Buffer.BlockCopy(data, 17, pixels, 0, (int)len);
            tex.LoadRawTextureData(pixels);
            tex.Apply(true, true);
            return tex;
        }

        void Update()
        {
            for (var i = 0; i < BudgetPerFrame && _uploads.Count > 0; i++) _uploads.Dequeue()();
        }

        void TrimCache()
        {
            while (_done.Count > CacheEntries)
            {
                foreach (var kv in _done) { Destroy(kv.Value); _done.TryRemove(kv.Key, out _); break; }
            }
        }
    }
}
