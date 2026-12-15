// Splat Viewer - the device's end of the texture proxy.
//
// Second Life textures are up to 2048 px and usually JPEG2000, which a phone cannot hand to the GPU.
// The proxy (api/AssetProxy.cs) decodes, downscales to the LOD ring's size, ASTC-compresses on the
// server, and returns a SPLATTEX payload; this script uploads it directly into a Texture2D.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading.Tasks;
using SplatViewer.Net;
using UnityEngine;
using UUID = LibreMetaverse.UUID;

namespace SplatViewer.World
{
    public sealed class TextureProxy : MonoBehaviour
    {
        public string Gateway = "https://social-splat-mobile.up.railway.app";
        public IlSession Session;
        public bool UseAstc = true;                 // phones with ASTC; RGBA8 fallback otherwise
        public int BudgetPerFrame = 4;              // uploads per frame, to keep the frame time steady
        public int CacheEntries = 400;

        readonly ConcurrentDictionary<string, Texture2D> _done = new();
        readonly Queue<Action> _uploads = new();
        readonly Dictionary<string, List<Action<Texture2D>>> _waiting = new();

        // Texture ids are Second Life asset UUIDs; resolved via the current sim's GetTexture capability.
        public void Request(UUID assetId, LodRing ring, Action<Texture2D> onReady)
        {
            if (assetId == UUID.Zero) { onReady?.Invoke(null); return; }
            var capUrl = Session?.TextureUrl(assetId);
            if (string.IsNullOrEmpty(capUrl)) { onReady?.Invoke(null); return; }
            Request(capUrl, ring, onReady);
        }

        // Size by LOD ring: full detail near, 256 px in the middle, 128 px far away.
        public static int SizeFor(LodRing ring) => ring switch
        {
            LodRing.Near => 512,
            LodRing.Mid => 256,
            LodRing.Far => 128,
            _ => 0,
        };

        public static LodRing ToRing(Ring ring) => ring switch
        {
            Ring.Near => LodRing.Near,
            Ring.Mid => LodRing.Mid,
            _ => LodRing.Far,
        };

        string PickFormat(LodRing ring)
        {
            if (!UseAstc) return "rgba";
            if (ring == LodRing.Near && SystemInfo.SupportsTextureFormat(TextureFormat.ASTC_4x4)) return "astc";
            if (SystemInfo.SupportsTextureFormat(TextureFormat.ASTC_6x6)) return "astc6x6";
            if (SystemInfo.SupportsTextureFormat(TextureFormat.ASTC_4x4)) return "astc";
            return "rgba";
        }

        public void Request(string assetUrl, LodRing ring, Action<Texture2D> onReady)
        {
            var size = SizeFor(ring);
            if (size == 0 || string.IsNullOrEmpty(assetUrl) || string.IsNullOrEmpty(Gateway))
            {
                onReady?.Invoke(null);
                return;
            }
            var fmt = PickFormat(ring);
            var key = assetUrl + "|" + size + "|" + fmt;
            if (_done.TryGetValue(key, out var cached)) { onReady?.Invoke(cached); return; }

            if (!_waiting.TryGetValue(key, out var list))
            {
                list = new List<Action<Texture2D>>();
                _waiting[key] = list;
                _ = Fetch(key, assetUrl, size, fmt);
            }
            list.Add(onReady);
        }

        async Task Fetch(string key, string assetUrl, int size, string fmt)
        {
            var url = $"{Gateway.TrimEnd('/')}/tex?url={Uri.EscapeDataString(assetUrl)}&w={size}&fmt={fmt}";
            byte[] raw = null;
            try
            {
                using var req = new UnityEngine.Networking.UnityWebRequest(url);
                req.downloadHandler = new UnityEngine.Networking.DownloadHandlerBuffer();
                var op = req.SendWebRequest();
                while (!op.isDone) await Task.Yield();
                if (req.result == UnityEngine.Networking.UnityWebRequest.Result.Success)
                    raw = req.downloadHandler.data;
            }
            catch { /* a missing texture is not fatal: the material keeps its placeholder */ }

            _uploads.Enqueue(() =>
            {
                Texture2D tex = null;
                try { tex = Parse(raw); } catch { tex = null; }
                if (_waiting.TryGetValue(key, out var list))
                {
                    foreach (var cb in list) cb?.Invoke(tex);
                    _waiting.Remove(key);
                }
                if (tex) { _done[key] = tex; TrimCache(); }
            });
        }

        // SPLATTEX v1: "SPTX" | u16 version | u8 format | u16 w | u16 h | u8 mips | u8 flags | u32 len | data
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

            var unityFmt = format switch
            {
                1 => TextureFormat.ASTC_4x4,
                2 => TextureFormat.ASTC_6x6,
                3 => TextureFormat.ASTC_8x8,
                4 => TextureFormat.ETC2_RGBA8,
                _ => TextureFormat.RGBA32,
            };
            if (!SystemInfo.SupportsTextureFormat(unityFmt)) return null;

            // SPTX v1 always ships a single base mip level (mips=1), so allocate without a mip chain.
            var tex = new Texture2D(w, h, unityFmt, false, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                anisoLevel = 2,
            };
            var pixels = new byte[len];
            Buffer.BlockCopy(data, 17, pixels, 0, (int)len);
            tex.LoadRawTextureData(pixels);
            tex.Apply(false, true);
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
