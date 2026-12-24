// Social Splat viewer gateway.
// Run: dotnet run --urls http://0.0.0.0:8080
// The phone app talks to this; the grid connection itself happens on the phone (see Sl.cs header).
using System.Text.Json;
using LibreMetaverse;
using SplatViewer;

if (args.Contains("--selftest")) return SplatViewer.ProxyTests.Run();

var builder = WebApplication.CreateBuilder(args);
builder.Services.Configure<SlOptions>(builder.Configuration.GetSection("SecondLife"));
builder.Services.AddSingleton(sp =>
{
    var o = new SlOptions();
    builder.Configuration.GetSection("SecondLife").Bind(o);
    return new SlGateway(o);
});
builder.Services.AddSingleton(sp =>
{
    var o = new AssetProxyOptions();
    builder.Configuration.GetSection("Assets").Bind(o);
    return new AssetProxy(o);
});
builder.Services.AddHttpClient("splat", c => c.Timeout = TimeSpan.FromSeconds(120));
builder.Services.AddSingleton(sp =>
{
    var o = new SplatOptions();
    builder.Configuration.GetSection("Splat").Bind(o);
    return o;
});
builder.Services.AddSingleton<SplatPoster>();

builder.Services.AddCors(c => c.AddDefaultPolicy(p => p.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod()));

var app = builder.Build();
app.UseCors();

// A container host gives the port in PORT; listen on it on every interface, and on the plain
// HTTP port the Dockerfile expects. Done in code so it works whatever the launch command is.
var port = Environment.GetEnvironmentVariable("PORT");
if (!string.IsNullOrWhiteSpace(port) && int.TryParse(port, out var p))
    app.Urls.Add($"http://0.0.0.0:{p}");
if (app.Urls.Count == 0)
    app.Urls.Add("http://0.0.0.0:8080");

static string Device(HttpContext ctx) => ctx.Request.Headers["X-Device"].ToString();

app.MapGet("/", () => Results.Redirect("/health"));

app.MapGet("/health", () => Results.Ok(new
{
    ok = true,
    service = "social-splat-viewer-gateway",
    viewer = "Splat Viewer (mobile)",
    note = "Third-party viewer for Second Life. Not provided or supported by Linden Lab.",
    policy = "Credentials never reach this server: the phone logs in to Second Life directly.",
}));

// The viewer identity this build reports to the grid. Each release must change it (Policy 1.b, 2.c.ii).
app.MapGet("/viewer", (SlGateway gw, IConfiguration cfg) => Results.Ok(new
{
    channel = cfg["SecondLife:ViewerChannel"] ?? "Social Splat Viewer Gateway",
    version = cfg["SecondLife:ViewerVersion"] ?? "v1.0.0.0 (splat-viewer)",
    viewerId = cfg["SecondLife:ViewerId"] ?? "splatviewer-gw-0001",
    platforms = new[] { "android" },
    render = "Unity URP Forward+ (mobile), ASTC/ETC2 textures, 3-band LOD rings",
    login = "token-type/token from /login/ticket; the app sends them to the grid itself",
}));

// Login handshake, step 1: a token for the grid's own login request.
app.MapPost("/login/ticket", (HttpContext ctx, SlGateway gw, IConfiguration cfg) =>
{
    var device = Device(ctx);
    if (string.IsNullOrWhiteSpace(device)) return Results.BadRequest(new { error = "X-Device required" });
    string region = ctx.Request.Query["grid"].ToString();
    if (string.IsNullOrEmpty(region)) region = "agni";
    try
    {
        var t = gw.IssueTicket(device, region);
        return Results.Ok(new
        {
            token = t.Token,
            token_type = t.TokenType,
            expires = t.Expires,
            login_uri = gw.LoginUriFor(t.TokenType),
            // The app must send these itself, straight to the grid, with the user's own credentials.
            next = "POST login_uri with firstname, lastname, passwd, token_type, mac",
        });
    }
    catch (ArgumentException e) { return Results.BadRequest(new { error = e.Message }); }
});

// Login handshake, step 2: the app says which avatar the grid put online.
app.MapPost("/login/open", async (HttpContext ctx, SlGateway gw) =>
{
    var device = Device(ctx);
    if (string.IsNullOrWhiteSpace(device)) return Results.BadRequest(new { error = "X-Device required" });
    var b = await JsonSerializer.DeserializeAsync<JsonElement>(ctx.Request.Body);
    string S(string k) => b.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : "";
    try
    {
        var s = gw.Open(device, S("session"), S("grid") is { Length: > 0 } g ? g : "agni", S("login_uri"), S("avatar"), S("avatar_id"), S("message"));
        return Results.Ok(new { session = s.SessionId, avatar = s.Avatar, grid = s.Region, since = s.Created });
    }
    catch (InvalidOperationException e) { return Results.BadRequest(new { error = e.Message }); }
    catch (ArgumentException e) { return Results.BadRequest(new { error = e.Message }); }
});

// Heartbeat: the app reports where the avatar is and that it is still logged in.
app.MapPost("/session/{id}/beat", async (string id, HttpContext ctx, SlGateway gw) =>
{
    var s = gw.Touch(id);
    if (s == null) return Results.NotFound(new { error = "no such session" });
    var b = await JsonSerializer.DeserializeAsync<JsonElement>(ctx.Request.Body);
    if (b.TryGetProperty("region", out var r) && r.ValueKind == JsonValueKind.String) s.RegionName = r.GetString();
    return Results.Ok(new { ok = true, session = s.SessionId, grid = s.Region, seen = s.LastSeen });
});

app.MapDelete("/session/{id}", (string id, HttpContext ctx, SlGateway gw) =>
{
    gw.Close(Device(ctx), id);
    return Results.Ok(new { ok = true });
});

// What the app's viewer identity should look like: the gateway never logs in, so it never forges one.
app.MapGet("/protocol", () => Results.Ok(new
{
    transport = "UDP over HTTPS-capabilities, documented in Linden Lab's viewer source (LibreMetaverse implements it)",
    identity = new { channel = "per release", id = "unique per version", mac = "the device's own" },
    rules = new[]
    {
        "no password or username leaves the phone",
        "no IP or MAC masking",
        "no export that Linden Lab's viewers do not offer",
        "one unique viewer identifier per release",
    },
}));

// Texture proxy: the phone asks for a size and a GPU format, the server decodes, downscales and
// returns a SPLATTEX payload. Only Second Life asset hosts are fetched, and only what the simulator
// already handed a viewer.
app.MapGet("/tex", async (HttpContext ctx, AssetProxy proxy, string url, int? w, string? fmt) =>
{
    int format;
    if (!TextureFormat.TryParse(fmt ?? "rgba", out format)) return Results.BadRequest(new { error = "fmt must be astc, astc6x6, astc8x8, etc2 or rgba" });
    if (string.IsNullOrWhiteSpace(url)) return Results.BadRequest(new { error = "url is required" });
    if (!AssetProxy.HostAllowed(url, ".secondlife.io")) return Results.BadRequest(new { error = "only Second Life asset hosts are proxied" });
    try
    {
        var r = await proxy.Get(url, Math.Clamp(w ?? 512, 64, 1024), format, ctx.RequestAborted);
        ctx.Response.Headers["X-Splat-Format"] = TextureFormat.Name(r.Format);
        ctx.Response.Headers["X-Splat-Size"] = $"{r.Width}x{r.Height}";
        ctx.Response.Headers["X-Splat-Source"] = $"{r.SourceWidth}x{r.SourceHeight} {r.SourceContentType}";
        ctx.Response.Headers["X-Splat-Cache"] = r.FromCache ? "hit" : "miss";
        ctx.Response.Headers["X-Splat-Encode-Ms"] = r.EncodeMs.ToString("F1");
        return Results.Bytes(r.Payload, "application/octet-stream");
    }
    catch (ArgumentException e) { return Results.BadRequest(new { error = e.Message }); }
    catch (Exception e) { return Results.Problem("texture failed: " + e.Message); }
});

// What the proxy can do, so the app picks formats instead of guessing.
app.MapGet("/tex/formats", () => Results.Ok(new
{
    container = "SPTX v1",
    formats = new[] { "astc", "astc6x6", "astc8x8", "etc2", "rgba" },
    sizes = new[] { 128, 256, 512, 1024 },
    rule = "downscale only; a smaller source is never upscaled",
    vram = new
    {
        rgba_1024 = "4.0 MB",
        rgba_2048 = "16.0 MB",
        astc4x4_1024 = "1.0 MB",
        astc6x6_512 = "0.24 MB",
    },
    hosts = "*.secondlife.io, *.lindenlab.com, *.secondlife.com",
}));

// Posting to Social Splat. The key stays on this server; the phone only sends the media and text.
app.MapGet("/splat/post", (SplatPoster poster) => Results.Ok(new
{
    configured = poster.Configured,
    key = poster.KeyHint,
    endpoint = "https://www.socialsplat.online/api/hud/post",
    max_mb = poster.Options.MaxMb,
    fields = new[] { "file (required)", "caption (required)", "title", "tags", "music_url" },
    note = poster.Configured
        ? "POST multipart to this address with the same fields and you will get the post url back."
        : "Set Splat__Key on this service (the HUD key from Settings > Account > Second Life HUD), then redeploy.",
}));

app.MapPost("/splat/post", async (HttpContext ctx, SplatPoster poster) =>
{
    if (!poster.Configured)
        return Results.Json(new { ok = false, error = "This gateway has no Social Splat key yet. Set Splat__Key and redeploy." }, statusCode: 503);
    if (!ctx.Request.HasFormContentType)
        return Results.BadRequest(new { ok = false, error = "Send multipart/form-data with a file and a caption." });
    var form = await ctx.Request.ReadFormAsync(ctx.RequestAborted);
    var file = form.Files.GetFile("file");
    if (file == null || file.Length == 0)
        return Results.BadRequest(new { ok = false, error = "No file uploaded (multipart field \"file\")." });
    var cap = poster.Options.MaxMb * 1024 * 1024;
    if (file.Length > cap)
        return Results.Json(new { ok = false, error = $"That file is {file.Length / (1024 * 1024)} MB. The limit is {poster.Options.MaxMb} MB." }, statusCode: 413);
    var type = file.ContentType ?? "";
    if (!type.StartsWith("image/", StringComparison.OrdinalIgnoreCase) && !type.StartsWith("video/", StringComparison.OrdinalIgnoreCase))
        return Results.BadRequest(new { ok = false, error = "Only image or video files can be posted." });
    var caption = (form["caption"].ToString() ?? "").Trim();
    if (caption.Length == 0) caption = (form["content"].ToString() ?? "").Trim();
    if (caption.Length == 0)
        return Results.BadRequest(new { ok = false, error = "Missing caption." });

    using var ms = new MemoryStream();
    await file.CopyToAsync(ms, ctx.RequestAborted);
    var (status, body) = await poster.ForwardAsync(
        ms.ToArray(), file.FileName, type, caption,
        form["title"].ToString(), form["tags"].ToString(), form["music_url"].ToString(),
        ctx.Request.Headers["X-SecondLife-Owner-Key"].ToString(),
        ctx.Request.Headers["X-SecondLife-Owner-Name"].ToString(),
        ctx.RequestAborted);
    ctx.Response.StatusCode = status;
    ctx.Response.ContentType = "application/json";
    await ctx.Response.WriteAsync(body, ctx.RequestAborted);
    return Results.Empty;
});

_ = Task.Run(async () =>
{
    var gw = app.Services.GetRequiredService<SlGateway>();
    while (true) { await Task.Delay(TimeSpan.FromMinutes(5)); gw.Sweep(TimeSpan.FromMinutes(10)); }
});

app.Run();
return 0;
