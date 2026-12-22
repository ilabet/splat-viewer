// Splat Viewer - the device's end of the texture proxy.
//
// Second Life textures are up to 2048 px and usually JPEG2000, which a phone cannot hand to the GPU.
// The proxy (api/AssetProxy.cs) decodes, downscales to the LOD ring's size, ASTC-compresses on the
// server, and returns a SPLATTEX payload; this script uploads it directly into a Texture2D.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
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
        public int BudgetPerFrame = 2;              // GPU uploads per frame to keep frame time flat
        public int MaxConcurrentFetches = 6;        // Roblox-style bounded mobile HTTP streaming
        public int CacheEntries = 400;
        public int DiskCacheMaxFiles = 400;

        public static bool DataSaver
        {
            get => PlayerPrefs.GetInt("splat.datasaver", 0) != 0;
            set { PlayerPrefs.SetInt("splat.datasaver", value ? 1 : 0); PlayerPrefs.Save(); }
        }

        string _diskDir;
        void Awake()
        {
            try
            {
                _diskDir = Path.Combine(Application.persistentDataPath, "texcache");
                Directory.CreateDirectory(_diskDir);
            }
            catch { _diskDir = null; }
        }

        string DiskPath(string key)
        {
            if (string.IsNullOrEmpty(_diskDir)) return null;
            using var sha = SHA256.Create();
            var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(key));
            return Path.Combine(_diskDir, BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant() + ".sptx");
        }

        readonly ConcurrentDictionary<string, Texture2D> _done = new();
        readonly Queue<Action> _uploads = new();
        readonly Dictionary<string, List<Action<Texture2D>>> _waiting = new();
        readonly Queue<(string key, string url, int size, string fmt)> _pendingNear = new();
        readonly Queue<(string key, string url, int size, string fmt)> _pendingOther = new();
        int _inFlight;

        // Texture ids are Second Life asset UUIDs; resolved via the current sim's GetTexture capability.
        public void Request(UUID assetId, LodRing ring, Action<Texture2D> onReady)
        {
            if (assetId == UUID.Zero) { onReady?.Invoke(null); return; }
            var capUrl = Session?.TextureUrl(assetId);
            if (string.IsNullOrEmpty(capUrl)) { onReady?.Invoke(null); return; }
            Request(capUrl, ring, onReady);
        }

        // Size by LOD ring: full detail near, 256 px in the middle, 128 px far away.
        // Data saver caps Near textures to 256 px to cut cellular bandwidth and VRAM use.
        public static int SizeFor(LodRing ring) => ring switch
        {
            LodRing.Near => DataSaver ? 256 : 512,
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
                var job = (key, assetUrl, size, fmt);
                if (ring == LodRing.Near) _pendingNear.Enqueue(job);
                else _pendingOther.Enqueue(job);
                PumpQueue();
            }
            list.Add(onReady);
        }

        void PumpQueue()
        {
            while (_inFlight < MaxConcurrentFetches)
            {
                (string key, string url, int size, string fmt) job;
                if (_pendingNear.Count > 0) job = _pendingNear.Dequeue();
                else if (_pendingOther.Count > 0) job = _pendingOther.Dequeue();
                else break;
                _inFlight++;
                _ = FetchWrapper(job.key, job.url, job.size, job.fmt);
            }
        }

        async Task FetchWrapper(string key, string assetUrl, int size, string fmt)
        {
            try { await Fetch(key, assetUrl, size, fmt); }
            finally
            {
                _inFlight = Math.Max(0, _inFlight - 1);
                PumpQueue();
            }
        }

        async Task Fetch(string key, string assetUrl, int size, string fmt)
        {
            byte[] raw = null;
            var diskPath = DiskPath(key);
            if (!string.IsNullOrEmpty(diskPath))
            {
                try
                {
                    if (File.Exists(diskPath))
                        raw = await Task.Run(() => File.ReadAllBytes(diskPath));
                }
                catch { raw = null; }
            }

            if (raw == null)
            {
                var url = $"{Gateway.TrimEnd('/')}/tex?url={Uri.EscapeDataString(assetUrl)}&w={size}&fmt={fmt}";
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

                if (raw != null && raw.Length >= 17 && !string.IsNullOrEmpty(diskPath))
                {
                    var bytesToSave = raw;
                    _ = Task.Run(() =>
                    {
                        try
                        {
                            File.WriteAllBytes(diskPath, bytesToSave);
                            var files = Directory.GetFiles(_diskDir, "*.sptx");
                            if (files.Length > DiskCacheMaxFiles)
                            {
                                Array.Sort(files, (a, b) => File.GetLastWriteTimeUtc(a).CompareTo(File.GetLastWriteTimeUtc(b)));
                                for (int i = 0; i < files.Length - DiskCacheMaxFiles; i++)
                                    try { File.Delete(files[i]); } catch { }
                            }
                        }
                        catch { }
                    });
                }
            }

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
