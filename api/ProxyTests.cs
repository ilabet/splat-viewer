// Tests for the texture proxy: what it accepts, what it refuses, and what it produces.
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

        // Downscale + container: 2048 px in, 256 px out, and the payload is a valid SPTX.
        using (var big = new Image<Rgba32>(2048, 1024, new Rgba32(200, 40, 120, 255)))
        using (var ms = new MemoryStream())
        {
            big.SaveAsPng(ms);
            var src = ms.ToArray();
            var small = EncodeLikeProxy(src, 256);
            var w = BitConverter.ToUInt16(small, 7);
            var h = BitConverter.ToUInt16(small, 9);
            var magic = System.Text.Encoding.ASCII.GetString(small, 0, 4);
            Check("magic is SPTX", magic == "SPTX", magic);
            // ResizeMode.Max fits the longest side into `size`: 2048x1024 -> 256x128.
            Check("2048x1024 becomes 256x128", w == 256 && h == 128, $"{w}x{h}");
            // header is 17 bytes (4 magic + 2 version + 1 format + 2 w + 2 h + 1 mips + 1 flags + 4 length),
            // then width*height*4 RGBA8 bytes.
            Check("payload is RGBA8 at the new size", small.Length == 17 + w * h * 4, $"{small.Length} bytes for {w}x{h}");
        }

        // A small source is never upscaled.
        using (var tiny = new Image<Rgba32>(64, 64, new Rgba32(1, 2, 3, 255)))
        using (var ms = new MemoryStream())
        {
            tiny.SaveAsPng(ms);
            var outBytes = EncodeLikeProxy(ms.ToArray(), 1024);
            var w = BitConverter.ToUInt16(outBytes, 7);
            Check("64 px source stays 64 px", w == 64, w.ToString());
        }

        Console.WriteLine(fails == 0 ? "all texture proxy tests passed" : $"{fails} failed");
        return fails;
    }

    // The same resize+container the proxy runs, exposed for the test without an HTTP fetch.
    static byte[] EncodeLikeProxy(byte[] source, int size)
    {
        using var image = Image.Load<Rgba32>(source);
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
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, System.Text.Encoding.ASCII, true))
        {
            w.Write(System.Text.Encoding.ASCII.GetBytes("SPTX"));
            w.Write((ushort)1);
            w.Write((byte)TextureFormat.Astc4x4);
            w.Write((ushort)image.Width);
            w.Write((ushort)image.Height);
            w.Write((byte)1);
            w.Write((byte)0);
            var px = new byte[image.Width * image.Height * 4];
            image.CopyPixelDataTo(px);
            w.Write((uint)px.Length);
            w.Write(px);
        }
        return ms.ToArray();
    }
}
