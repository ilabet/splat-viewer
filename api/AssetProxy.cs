// Splat Viewer - cloud asset proxy: texture downscaling + ASTC/ETC2 transcoding before the phone.
//
// Second Life textures are up to 2048 px and usually JPEG2000, which a phone cannot hand to the GPU.
// Asking for one at a time on the phone wastes VRAM (a 2048 px RGBA texture is 16 MB) and battery.
// This proxy sits between Linden Lab's CDN and the app:
//
//   GET /tex/{assetId}?w=512&fmt=astc|etc2|rgba
//     -> fetches the asset from the region's capabilities URL, decodes JPEG2000/JPEG, resizes to the
//        requested step (256/512/1024), and returns a GPU-native payload the app uploads untouched.
//
// The payload is a tiny SPLATTEX container (see below) so the client knows the format and mip count
// without guessing. Responses are cached on disk by (asset, size, format).
//
// What this is NOT: it never rewrites content metadata, never touches permissions, and only serves
// assets the simulator already handed to a viewer (Policy 2.a / 2.b). Nothing here logs in.
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using CoreJ2K;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace SplatViewer;

// SPLATTEX v1, little endian:
//   "SPTX" | u16 version=1 | u8 format (0 RGBA8, 1 ASTC4x4, 2 ASTC6x6, 3 ASTC8x8, 4 ETC2_RGBA)
//   u16 width | u16 height | u8 mips | u8 flags | u32 dataLength | blocks...
public static class TextureFormat
{
    public const int Rgba8 = 0;
    public const int Astc4x4 = 1;
    public const int Astc6x6 = 2;
    public const int Astc8x8 = 3;
    public const int Etc2Rgba = 4;

    public static bool TryParse(string s, out int format)
    {
        format = Rgba8;
        switch ((s ?? "").ToLowerInvariant())
        {
            case "astc": case "astc4x4": format = Astc4x4; return true;
            case "astc6x6": format = Astc6x6; return true;
            case "astc8x8": format = Astc8x8; return true;
            case "etc2": case "etc2rgba": format = Etc2Rgba; return true;
            case "rgba": case "raw": format = Rgba8; return true;
            default: return false;
        }
    }

    public static string Name(int format) => format switch
    {
        Astc4x4 => "ASTC 4x4",
        Astc6x6 => "ASTC 6x6",
        Astc8x8 => "ASTC 8x8",
        Etc2Rgba => "ETC2 RGBA",
        _ => "RGBA8",
    };
}

public sealed class TextureResult
{
    public byte[] Payload = Array.Empty<byte>();
    public int Format;
    public int Width;
    public int Height;
    public int SourceWidth;
    public int SourceHeight;
    public bool FromCache;
    public string SourceContentType = "";
    public double EncodeMs;
}

public sealed class AssetProxyOptions
{
    // Any Second Life capability host, so the proxy only ever fetches from the grid.
    public string AllowedHostSuffix = ".secondlife.io";
    public string CacheDir = Path.Combine(Path.GetTempPath(), "splat-viewer-textures");
    public long MaxBytes = 64L * 1024 * 1024;          // per cached file
    public int MaxSource = 2048;                        // never decode bigger than this
    public int MaxCacheMb = 2048;
    public int[] AllowedSizes = { 128, 256, 512, 1024 };
}

public sealed class AssetProxy
{
    readonly AssetProxyOptions _opt;
    readonly HttpClient _http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
    readonly ConcurrentDictionary<string, TextureResult> _mem = new();

    public AssetProxy(AssetProxyOptions opt)
    {
        _opt = opt;
        Directory.CreateDirectory(_opt.CacheDir);
    }

    public static bool HostAllowed(string url, string suffix)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return false;
        if (u.Scheme != "https") return false;
        // Second Life asset hosts are *.secondlife.io (the CDN) and *.lindenlab.com (capabilities).
        var host = u.Host.ToLowerInvariant();
        return host.EndsWith(".secondlife.io", StringComparison.Ordinal)
            || host.EndsWith(".lindenlab.com", StringComparison.Ordinal)
            || host.EndsWith(".secondlife.com", StringComparison.Ordinal);
    }

    public static bool AstcAvailable { get; } = DetectAstcEnc();

    static bool DetectAstcEnc()
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("astcenc", "-version")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            });
            return p != null && p.WaitForExit(3000) && p.ExitCode == 0;
        }
        catch { return false; }
    }

    static bool IsJpeg2000(byte[] bytes)
    {
        if (bytes == null || bytes.Length < 12) return false;
        // Raw J2K codestream (FF 4F FF 51)
        if (bytes[0] == 0xFF && bytes[1] == 0x4F && bytes[2] == 0xFF && bytes[3] == 0x51) return true;
        // JP2 box signature (00 00 00 0C 6A 50 20 20)
        return bytes[0] == 0x00 && bytes[1] == 0x00 && bytes[2] == 0x00 && bytes[3] == 0x0C
            && bytes[4] == 0x6A && bytes[5] == 0x50 && bytes[6] == 0x20 && bytes[7] == 0x20;
    }

    public static Image<Rgba32> DecodeImage(byte[] bytes)
    {
        if (IsJpeg2000(bytes)) return DecodeJpeg2000(bytes);
        try { return Image.Load<Rgba32>(bytes); }
        catch (UnknownImageFormatException) { return DecodeJpeg2000(bytes); }
    }

    static Image<Rgba32> DecodeJpeg2000(byte[] bytes)
    {
        var j2k = J2kImage.FromBytes(bytes);
        var w = j2k.Width;
        var h = j2k.Height;
        var img = new Image<Rgba32>(w, h);
        var comps = j2k.NumberOfComponents;
        var c0 = j2k.GetComponent(0);
        var c1 = comps >= 3 ? j2k.GetComponent(1) : c0;
        var c2 = comps >= 3 ? j2k.GetComponent(2) : c0;
        var c3 = comps >= 4 ? j2k.GetComponent(3) : null;
        img.ProcessPixelRows(accessor =>
        {
            for (var y = 0; y < h; y++)
            {
                var row = accessor.GetRowSpan(y);
                var off = y * w;
                for (var x = 0; x < w; x++)
                {
                    var i = off + x;
                    var r = (byte)Math.Clamp(c0[i], 0, 255);
                    var g = (byte)Math.Clamp(c1[i], 0, 255);
                    var b = (byte)Math.Clamp(c2[i], 0, 255);
                    var a = c3 != null ? (byte)Math.Clamp(c3[i], 0, 255) : (byte)255;
                    row[x] = new Rgba32(r, g, b, a);
                }
            }
        });
        return img;
    }

    // The proxy is only a cache and a transcoder: the caller supplies the asset URL the simulator
    // gave its own viewer, and we refuse anything that is not a Second Life host.
    // `assetUrl` may be a capability URL the simulator gave the app (which redirects to the CDN), or a
    // direct CDN URL. A redirect is followed only when it lands on an allowed host too.
    public async Task<TextureResult> Get(string assetUrl, int size, int format, CancellationToken ct = default)
    {
        if (!HostAllowed(assetUrl, _opt.AllowedHostSuffix))
            throw new ArgumentException("only Second Life asset hosts are fetched");
        if (!_opt.AllowedSizes.Contains(size)) size = 512;

        var key = CacheKey(assetUrl, size, format);
        if (_mem.TryGetValue(key, out var hot)) { hot.FromCache = true; return hot; }

        var file = Path.Combine(_opt.CacheDir, key + ".sptx");
        if (File.Exists(file))
        {
            var cached = await ReadContainer(file, ct);
            if (cached != null) { cached.FromCache = true; _mem[key] = cached; return cached; }
        }

        var sw = Stopwatch.StartNew();
        var (bytes, contentType, sourceTooBig) = await Download(assetUrl, ct);
        if (sourceTooBig) throw new InvalidDataException("asset too large");
        using var image = DecodeImage(bytes);
        var sw0 = image.Width;
        var sh0 = image.Height;
        // Downscale only, never upscale: a 256 px source stays 256 px.
        var target = Math.Min(size, Math.Max(image.Width, image.Height));
        if (target < Math.Max(image.Width, image.Height))
            image.Mutate(x => x.Resize(new ResizeOptions
            {
                Size = new Size(Math.Max(1, image.Width * target / Math.Max(image.Width, image.Height)),
                                Math.Max(1, image.Height * target / Math.Max(image.Width, image.Height))),
                Mode = ResizeMode.Max,
                Sampler = KnownResamplers.Lanczos3,   // keep fabric and text readable at 256 px
                Compand = true,
            }));

        var result = Encode(image, format);
        result.SourceWidth = sw0;
        result.SourceHeight = sh0;
        result.SourceContentType = contentType;
        result.EncodeMs = sw.Elapsed.TotalMilliseconds;

        var isTemporaryAstcFallback = AstcAvailable
            && (format == TextureFormat.Astc4x4 || format == TextureFormat.Astc6x6 || format == TextureFormat.Astc8x8)
            && result.Format != format;
        if (!isTemporaryAstcFallback)
        {
            var payload = result.Payload;
            await File.WriteAllBytesAsync(file, payload, ct);
            _mem[key] = result;
            TrimCache();
        }
        return result;
    }

    // Follows the grid's redirect to its CDN, but never to a host we do not trust.
    async Task<(byte[] bytes, string contentType, bool tooBig)> Download(string url, CancellationToken ct)
    {
        for (var hop = 0; hop < 4; hop++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            using var res = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            if ((int)res.StatusCode is 301 or 302 or 303 or 307 or 308)
            {
                var next = res.Headers.Location;
                if (next == null) throw new InvalidDataException("redirect without a location");
                url = next.IsAbsoluteUri ? next.ToString() : new Uri(new Uri(url), next).ToString();
                if (!HostAllowed(url, _opt.AllowedHostSuffix)) throw new InvalidDataException("redirected off the grid");
                continue;
            }
            res.EnsureSuccessStatusCode();
            if (res.Content.Headers.ContentLength > _opt.MaxBytes) return (Array.Empty<byte>(), "", true);
            var data = await res.Content.ReadAsByteArrayAsync(ct);
            if (data.Length > _opt.MaxBytes) return (Array.Empty<byte>(), "", true);
            return (data, res.Content.Headers.ContentType?.MediaType ?? "", false);
        }
        throw new InvalidDataException("too many redirects");
    }

    static string CacheKey(string url, int size, int format)
    {
        var h = SHA256.HashData(Encoding.UTF8.GetBytes($"{url}|{size}|{format}"));
        return Convert.ToHexString(h)[..24].ToLowerInvariant();
    }

    public static TextureResult Encode(Image<Rgba32> image, int requestedFormat)
    {
        var actualFormat = TextureFormat.Rgba8;
        byte[] data = null;

        if (AstcAvailable && requestedFormat is TextureFormat.Astc4x4 or TextureFormat.Astc6x6 or TextureFormat.Astc8x8)
        {
            var block = requestedFormat switch
            {
                TextureFormat.Astc4x4 => "4x4",
                TextureFormat.Astc6x6 => "6x6",
                _ => "8x8",
            };
            data = TryEncodeAstc(image, block);
            if (data != null) actualFormat = requestedFormat;
        }

        if (data == null)
        {
            actualFormat = TextureFormat.Rgba8;
            data = new byte[image.Width * image.Height * 4];
            image.CopyPixelDataTo(data);
        }

        var r = new TextureResult { Format = actualFormat, Width = image.Width, Height = image.Height };
        using var ms = new MemoryStream(17 + data.Length);
        using (var w = new BinaryWriter(ms, Encoding.ASCII, true))
        {
            w.Write(Encoding.ASCII.GetBytes("SPTX"));
            w.Write((ushort)1);
            w.Write((byte)actualFormat);
            w.Write((ushort)image.Width);
            w.Write((ushort)image.Height);
            w.Write((byte)1);                       // mips
            w.Write((byte)0);                       // flags
            w.Write((uint)data.Length);
            w.Write(data);
        }
        r.Payload = ms.ToArray();
        return r;
    }

    static readonly SemaphoreSlim _astcGate = new(
        Math.Max(1, Math.Min(2, Environment.ProcessorCount)),
        Math.Max(1, Math.Min(2, Environment.ProcessorCount)));

    static byte[] TryEncodeAstc(Image<Rgba32> image, string block)
    {
        if (!_astcGate.Wait(2000)) return null;
        var id = Guid.NewGuid().ToString("n");
        var inPath = Path.Combine(Path.GetTempPath(), $"sptx-{id}.png");
        var outPath = Path.Combine(Path.GetTempPath(), $"sptx-{id}.astc");
        try
        {
            image.SaveAsPng(inPath);
            using var p = Process.Start(new ProcessStartInfo("astcenc", $"-cl \"{inPath}\" \"{outPath}\" {block} -fast -silent")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            });
            if (p == null) return null;
            if (!p.WaitForExit(15000))
            {
                try { p.Kill(entireProcessTree: true); } catch { }
                return null;
            }
            if (p.ExitCode != 0 || !File.Exists(outPath)) return null;
            var raw = File.ReadAllBytes(outPath);
            // .astc file starts with a 16-byte header (magic 13 AB A1 5C); strip it to ship raw GPU blocks.
            if (raw.Length <= 16 || raw[0] != 0x13 || raw[1] != 0xAB || raw[2] != 0xA1 || raw[3] != 0x5C) return null;
            var blocks = new byte[raw.Length - 16];
            Buffer.BlockCopy(raw, 16, blocks, 0, blocks.Length);
            return blocks;
        }
        catch { return null; }
        finally
        {
            try { if (File.Exists(inPath)) File.Delete(inPath); } catch { }
            try { if (File.Exists(outPath)) File.Delete(outPath); } catch { }
            _astcGate.Release();
        }
    }

    static async Task<TextureResult> ReadContainer(string file, CancellationToken ct)
    {
        var bytes = await File.ReadAllBytesAsync(file, ct);
        if (bytes.Length < 16 || bytes[0] != 'S' || bytes[1] != 'P' || bytes[2] != 'T' || bytes[3] != 'X') return null;
        using var ms = new MemoryStream(bytes);
        using var r = new BinaryReader(ms);
        r.ReadBytes(4);
        var version = r.ReadUInt16();
        if (version != 1) return null;
        var format = r.ReadByte();
        var w = r.ReadUInt16();
        var h = r.ReadUInt16();
        r.ReadByte(); r.ReadByte();
        var len = r.ReadUInt32();
        if (len != bytes.Length - 17) return null;
        return new TextureResult { Payload = bytes, Format = format, Width = w, Height = h };
    }

    void TrimCache()
    {
        try
        {
            var files = new DirectoryInfo(_opt.CacheDir).GetFiles("*.sptx").OrderByDescending(f => f.LastAccessTimeUtc).ToList();
            long total = 0;
            foreach (var f in files)
            {
                total += f.Length;
                if (total > (long)_opt.MaxCacheMb * 1024 * 1024) f.Delete();
            }
        }
        catch { /* the cache is best-effort */ }
    }
}
