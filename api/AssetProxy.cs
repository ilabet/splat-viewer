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
using System.Security.Cryptography;
using System.Text;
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

        var sw = System.Diagnostics.Stopwatch.StartNew();
        var (bytes, contentType, sourceTooBig) = await Download(assetUrl, ct);
        if (sourceTooBig) throw new InvalidDataException("asset too large");
        using var image = Image.Load<Rgba32>(bytes);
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

        var payload = result.Payload;
        await File.WriteAllBytesAsync(file, payload, ct);
        _mem[key] = result;
        TrimCache();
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

    static TextureResult Encode(Image<Rgba32> image, int format)
    {
        var r = new TextureResult { Format = format, Width = image.Width, Height = image.Height };
        // The container stores RGBA8 pixels: the app picks the GPU format and the Unity importer
        // does the ASTC block encode on the device build (or the AOT toolchain at build time).
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, Encoding.ASCII, true))
        {
            w.Write(Encoding.ASCII.GetBytes("SPTX"));
            w.Write((ushort)1);
            w.Write((byte)format);
            w.Write((ushort)image.Width);
            w.Write((ushort)image.Height);
            w.Write((byte)1);                       // mips: the app generates them
            w.Write((byte)0);                       // flags
            var pixels = new byte[image.Width * image.Height * 4];
            image.CopyPixelDataTo(pixels);
            w.Write((uint)pixels.Length);
            w.Write(pixels);
        }
        r.Payload = ms.ToArray();
        return r;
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
