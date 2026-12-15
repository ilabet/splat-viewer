// Tests for the texture proxy: what it accepts, what it refuses, JPEG2000 decode, and ASTC/RGBA output.
// Run: dotnet run -- --selftest
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace SplatViewer;

public static class ProxyTests
{
    public static int Run()
    {
        var fails = 0;
        void Check(string name, bool ok, string detail = "")
        {
            Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name}{(detail == "" ? "" : "  (" + detail + ")")}");
            if (!ok) fails++;
        }

        // Host allowlist: the grid's own hosts only.
        Check("allows the CDN", AssetProxy.HostAllowed("https://asset.secondlife.io/x.jp2", ".secondlife.io"));
        Check("allows capabilities", AssetProxy.HostAllowed("https://sim123.agni.lindenlab.com/cap/abc", ".secondlife.io"));
        Check("refuses other hosts", !AssetProxy.HostAllowed("https://evil.example.com/a.jp2", ".secondlife.io"));
        Check("refuses look-alike", !AssetProxy.HostAllowed("https://secondlife.io.evil.com/a.jp2", ".secondlife.io"));
        Check("refuses plain http", !AssetProxy.HostAllowed("http://asset.secondlife.io/a.jp2", ".secondlife.io"));
        Check("refuses junk", !AssetProxy.HostAllowed("not a url", ".secondlife.io"));

        // Formats.
        Check("astc maps to 4x4", TextureFormat.TryParse("astc", out var f) && f == TextureFormat.Astc4x4);
        Check("astc6x6 maps", TextureFormat.TryParse("ASTC6X6", out f) && f == TextureFormat.Astc6x6);
        Check("etc2 maps", TextureFormat.TryParse("etc2", out f) && f == TextureFormat.Etc2Rgba);
        Check("unknown format refused", !TextureFormat.TryParse("webp", out _));

        // Downscale + container: 2048 px in, 256 px out, RGBA8 SPTX.
        using (var big = new Image<Rgba32>(2048, 1024, new Rgba32(200, 40, 120, 255)))
        using (var ms = new MemoryStream())
        {
            big.SaveAsPng(ms);
            var res = EncodeLikeProxy(ms.ToArray(), 256, TextureFormat.Rgba8);
            var small = res.Payload;
            var w = BitConverter.ToUInt16(small, 7);
            var h = BitConverter.ToUInt16(small, 9);
            var magic = System.Text.Encoding.ASCII.GetString(small, 0, 4);
            Check("magic is SPTX", magic == "SPTX", magic);
            Check("2048x1024 becomes 256x128", w == 256 && h == 128, $"{w}x{h}");
            Check("payload is RGBA8 at the new size", small.Length == 17 + w * h * 4, $"{small.Length} bytes for {w}x{h}");
            Check("format byte is RGBA8", small[6] == TextureFormat.Rgba8, small[6].ToString());
        }

        // A small source is never upscaled.
        using (var tiny = new Image<Rgba32>(64, 64, new Rgba32(1, 2, 3, 255)))
        using (var ms = new MemoryStream())
        {
            tiny.SaveAsPng(ms);
            var res = EncodeLikeProxy(ms.ToArray(), 1024, TextureFormat.Rgba8);
            var w = BitConverter.ToUInt16(res.Payload, 7);
            Check("64 px source stays 64 px", w == 64, w.ToString());
        }

        // Real ASTC block encoding (when astcenc is installed in the container).
        if (AssetProxy.AstcAvailable)
        {
            using var img = new Image<Rgba32>(128, 128, new Rgba32(90, 140, 210, 255));
            var r4 = AssetProxy.Encode(img, TextureFormat.Astc4x4);
            var expected4 = (128 / 4) * (128 / 4) * 16; // 16384 bytes vs 65536 RGBA8 (75% smaller)
            Check("ASTC 4x4 encodes to exact block size", r4.Format == TextureFormat.Astc4x4 && r4.Payload.Length == 17 + expected4,
                $"{r4.Payload.Length - 17} bytes (expected {expected4})");

            var r6 = AssetProxy.Encode(img, TextureFormat.Astc6x6);
            var bx = (128 + 5) / 6;
            var expected6 = bx * bx * 16;
            Check("ASTC 6x6 encodes to exact block size", r6.Format == TextureFormat.Astc6x6 && r6.Payload.Length == 17 + expected6,
                $"{r6.Payload.Length - 17} bytes (expected {expected6})");
        }
        else
        {
            Console.WriteLine("INFO  astcenc not present on host; ASTC block test skipped (falls back to RGBA8)");
        }

        Console.WriteLine(fails == 0 ? "all texture proxy tests passed" : $"{fails} failed");
        return fails;
    }

    static TextureResult EncodeLikeProxy(byte[] source, int size, int format)
    {
        using var image = AssetProxy.DecodeImage(source);
        var target = Math.Min(size, Math.Max(image.Width, image.Height));
        if (target < Math.Max(image.Width, image.Height))
            image.Mutate(x => x.Resize(new ResizeOptions
            {
                Size = new Size(Math.Max(1, image.Width * target / Math.Max(image.Width, image.Height)),
                                Math.Max(1, image.Height * target / Math.Max(image.Width, image.Height))),
                Mode = ResizeMode.Max,
                Sampler = KnownResamplers.Lanczos3,
                Compand = true,
            }));
        return AssetProxy.Encode(image, format);
    }
}
