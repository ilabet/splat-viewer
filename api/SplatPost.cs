// Posting from the viewer to Social Splat.
//
// The phone never holds the Social Splat key: it sends the photo/video here and this server
// adds the key and forwards it to https://www.socialsplat.online/api/hud/post.
//
// Settings come from the environment:
//   Splat__PostUrl   default https://www.socialsplat.online/api/hud/post
//   Splat__Key       the HUD key from Settings > Account > Second Life HUD (required)
//   Splat__MaxMb     upload cap, default 10 (the site refuses more)
//   Splat__Client    the X-Splat-Client label sent to the site, default "aelo"
//
// Routes (all under /splat):
//   GET  /splat/post  -> what this gateway is configured with (never the key itself)
//   POST /splat/post  -> multipart: file (required), caption (required), title, tags, music_url
//                        header X-SecondLife-Owner-Key / -Name are forwarded when present
using System.Net.Http.Headers;

namespace SplatViewer;

public sealed class SplatOptions
{
    public string PostUrl { get; set; } = "https://www.socialsplat.online/api/hud/post";
    public string Key { get; set; } = "";
    public int MaxMb { get; set; } = 10;
    public string Client { get; set; } = "aelo";
}

public sealed class SplatPoster
{
    private readonly SplatOptions _o;
    private readonly IHttpClientFactory _http;

    public SplatPoster(SplatOptions o, IHttpClientFactory http) { _o = o; _http = http; }

    public bool Configured => !string.IsNullOrWhiteSpace(_o.Key);

    public SplatOptions Options => _o;

    public string KeyHint
    {
        get
        {
            if (string.IsNullOrWhiteSpace(_o.Key)) return "";
            var k = _o.Key.Trim();
            return k.Length <= 4 ? "****" : k.Substring(0, 4) + "****";
        }
    }

    // Returns the site's status code and JSON body, or a plain error.
    public async Task<(int Status, string Body)> ForwardAsync(
        byte[] bytes, string fileName, string contentType, string caption,
        string title, string tags, string musicUrl, string ownerKey, string ownerName,
        CancellationToken ct)
    {
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = MediaTypeHeaderValue.Parse(string.IsNullOrWhiteSpace(contentType) ? "application/octet-stream" : contentType);
        form.Add(file, "file", string.IsNullOrWhiteSpace(fileName) ? "photo.jpg" : fileName);
        form.Add(new StringContent(caption), "caption");
        if (!string.IsNullOrWhiteSpace(title)) form.Add(new StringContent(title), "title");
        if (!string.IsNullOrWhiteSpace(tags)) form.Add(new StringContent(tags), "tags");
        if (!string.IsNullOrWhiteSpace(musicUrl)) form.Add(new StringContent(musicUrl), "music_url");

        using var req = new HttpRequestMessage(HttpMethod.Post, _o.PostUrl) { Content = form };
        req.Headers.TryAddWithoutValidation("X-Splat-Key", _o.Key.Trim());
        if (!string.IsNullOrWhiteSpace(_o.Client)) req.Headers.TryAddWithoutValidation("X-Splat-Client", _o.Client);
        if (!string.IsNullOrWhiteSpace(ownerKey)) req.Headers.TryAddWithoutValidation("X-SecondLife-Owner-Key", ownerKey);
        if (!string.IsNullOrWhiteSpace(ownerName)) req.Headers.TryAddWithoutValidation("X-SecondLife-Owner-Name", ownerName);

        var client = _http.CreateClient("splat");
        using var res = await client.SendAsync(req, ct);
        var body = await res.Content.ReadAsStringAsync(ct);
        return ((int)res.StatusCode, body);
    }
}
