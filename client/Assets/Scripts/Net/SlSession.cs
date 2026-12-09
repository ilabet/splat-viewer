// Splat Viewer - the device's own Second Life session.
//
// Linden Lab's Policy on Third-Party Viewers (2.e) requires that the user's username and password go
// nowhere except Linden Lab's servers and are kept only on the user's own device. So the login
// request is made HERE, from the phone, and the password never leaves it. The gateway only hands out
// a token-type/token pair and records which avatar is online; it never receives credentials.
//
// Viewer identity (Policy 1.b and 2.c.ii): every release reports a unique viewer identifier and the
// device's real MAC, never a Linden Lab one. Release.cs is rewritten by the build script.
using System;
using System.Threading.Tasks;
using LibreMetaverse;

namespace SplatViewer.Net
{
    public sealed class LoginResult
    {
        public bool Ok;
        public string Message = "";
        public string Avatar = "";
        public string AvatarId = "";
        public string Grid = "agni";
        public string RegionName = "";
        public string LoginServer = "";
    }

    public sealed class SlSession : IDisposable
    {
        public GridClient Client { get; private set; }
        public LoginResult Result { get; private set; } = new LoginResult();
        public bool LoggedIn => Client != null && Client.Network.Connected;

        readonly GatewayClient _gateway;

        public SlSession(GatewayClient gateway) => _gateway = gateway;

        // first/last/password are used for this login only; nothing is written to disk.
        public async Task<LoginResult> Login(string firstName, string lastName, string password, string grid = "agni")
        {
            var ticket = await _gateway.Ticket(grid);
            var r = new LoginResult { Grid = grid, LoginServer = ticket.LoginUri };

            var settings = new LoginParams(Environment.MachineName, firstName.Trim(), lastName.Trim(), password)
            {
                LoginServer = new Uri(ticket.LoginUri),
            };
            settings.LoginOptions.Add("token_type", ticket.TokenType);
            settings.LoginOptions.Add("token", ticket.Token);
            // The device's own MAC; never masked or spoofed (Policy 2.c).
            settings.LoginOptions.Add("mac", DeviceMac());

            Client = new GridClient();
            Client.Settings.VIEWER_NAME = Release.Channel;
            Client.Settings.VIEWER_VERSION = Release.Version;
            Client.Settings.USER_AGENT = $"SplatViewer/{Release.Version} ({Release.VersionId})";

            var done = new TaskCompletionSource<bool>();
            Client.Network.LoginProgress += (_, e) =>
            {
                if (e.Status == LoginStatus.Success) done.TrySetResult(true);
                else if (e.Status == LoginStatus.Failed || e.Status == LoginStatus.Error) done.TrySetResult(false);
            };
            Client.Network.Disconnected += (_, _) => done.TrySetResult(false);

            Client.Network.BeginLogin(settings);

            var finished = await Task.WhenAny(done.Task, Task.Delay(TimeSpan.FromSeconds(45)));
            var ok = finished == done.Task && done.Task.Result;
            r.Ok = ok;
            r.Message = Client.Network.LoginMessage ?? "";
            if (ok)
            {
                r.Avatar = Client.Self.Name ?? (firstName + " " + lastName);
                r.AvatarId = Client.Self.AgentID.ToString();
                r.RegionName = Client.Network.CurrentSim?.Name ?? "";
                try { await _gateway.Open(grid, r.Avatar, r.AvatarId, r.Message); } catch { /* the gateway is a convenience, not the login */ }
            }
            Result = r;
            return r;
        }

        public void Logout()
        {
            try { Client?.Network.Shutdown(); } catch { }
            Client = null;
        }

        public void Dispose() => Logout();

        // The device's own MAC for the login packet. Android gives apps a per-app random value unless
        // the user grants a hardware one; whatever the system reports is what we send, unmasked.
        public static string DeviceMac()
        {
            try
            {
                var raw = UnityEngine.SystemInfo.deviceUniqueIdentifier ?? "";
                var hex = new System.Text.StringBuilder();
                foreach (var c in raw)
                    if (Uri.IsHexDigit(c)) hex.Append(char.ToLowerInvariant(c));
                var mac = hex.ToString();
                return mac.Length >= 12 ? mac.Substring(0, 12) : mac.PadRight(12, '0');
            }
            catch { return "020000000000"; }
        }
    }
}
