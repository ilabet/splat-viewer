// Splat Viewer - the small client for the Social Splat viewer gateway.
// The gateway only hands out a login token and records which avatar is online; credentials are sent
// to Linden Lab's login server directly from this device (see SlSession.cs).
using System;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace SplatViewer.Net
{
    public sealed class Ticket
    {
        public string Token = "";
        public string TokenType = "agni";
        public string LoginUri = "https://login.agni.lindenlab.com/cgi-bin/login.cgi";
    }

    public sealed class GatewayClient
    {
        static readonly HttpClient Http = new HttpClient(new WinHttpHandler()) { Timeout = TimeSpan.FromSeconds(15) };
        static readonly HttpClient TicketHttp = new HttpClient(new WinHttpHandler()) { Timeout = TimeSpan.FromSeconds(4) };
        readonly string _base;
        readonly string _device;

        public GatewayClient(string baseUrl, string device)
        {
            _base = (baseUrl ?? "").Trim().TrimEnd('/');
            _device = device;
        }

        public bool HasGateway => !string.IsNullOrEmpty(_base);

        public static Ticket DirectTicket(string grid)
        {
            var isBeta = string.Equals(grid, "aditi", StringComparison.OrdinalIgnoreCase);
            return new Ticket
            {
                Token = "",
                TokenType = isBeta ? "aditi" : "agni",
                LoginUri = isBeta
                    ? "https://login.aditi.lindenlab.com/cgi-bin/login.cgi"
                    : "https://login.agni.lindenlab.com/cgi-bin/login.cgi",
            };
        }

        public async Task<Ticket> Ticket(string grid)
        {
            if (!HasGateway) return DirectTicket(grid);
            var req = new HttpRequestMessage(HttpMethod.Post, $"{_base}/login/ticket?grid={grid}");
            req.Headers.Add("X-Device", _device);
            using var res = await TicketHttp.SendAsync(req);
            res.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
            var root = doc.RootElement;
            return new Ticket
            {
                Token = root.GetProperty("token").GetString() ?? "",
                TokenType = root.GetProperty("token_type").GetString() ?? "agni",
                LoginUri = root.GetProperty("login_uri").GetString() ?? "https://login.agni.lindenlab.com/cgi-bin/login.cgi",
            };
        }

        public async Task Open(string grid, string avatar, string avatarId, string message)
        {
            if (!HasGateway) return;
            var body = JsonSerializer.Serialize(new { grid, avatar, avatar_id = avatarId, message });
            var req = new HttpRequestMessage(HttpMethod.Post, $"{_base}/login/open")
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            };
            req.Headers.Add("X-Device", _device);
            using var res = await Http.SendAsync(req);
            res.EnsureSuccessStatusCode();
        }

        // The viewer identity this release reports to the grid (Policy 1.b / 2.c.ii).
        public async Task<string> ViewerInfo()
        {
            using var res = await Http.GetAsync($"{_base}/viewer");
            res.EnsureSuccessStatusCode();
            return await res.Content.ReadAsStringAsync();
        }
    }
}
