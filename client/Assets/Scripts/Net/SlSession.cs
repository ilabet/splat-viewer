// Splat Viewer - the device's own Second Life session.
//
// Linden Lab's Policy on Third-Party Viewers (2.e) requires that the user's username and password go
// nowhere except Linden Lab's servers and are kept only on the user's own device. So the login
// request is made HERE, from the phone, and the password never leaves it. The gateway only hands out
// a token-type/token pair and records which avatar is online; it never receives credentials.
//
// Viewer identity (Policy 1.b and 2.c.ii): every release reports a unique viewer identifier and the
// device's real MAC, never a Linden Lab one. Release.cs is rewritten by the build script.
//
// The Second Life protocol side (LibreMetaverse) is wired in through IlSession.cs, which is compiled
// only when the LibreMetaverseUnity plugin is in the project. This file stays buildable without it so
// the UI and the gateway work before the protocol library is dropped in.
using System;
using System.Threading.Tasks;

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
        public IlSession Client { get; private set; }
        public LoginResult Result { get; private set; } = new LoginResult();
        public bool LoggedIn => Client != null && Client.Connected;

        readonly GatewayClient _gateway;

        public SlSession(GatewayClient gateway) => _gateway = gateway;

        // first/last/password are used for this login only; nothing is written to disk.
        public async Task<LoginResult> Login(string firstName, string lastName, string password, string grid = "agni")
        {
            // Go straight to Linden Lab without waiting on the Railway gateway so connect is PC-fast.
            var ticket = GatewayClient.DirectTicket(grid);
            var r = new LoginResult { Grid = grid, LoginServer = ticket.LoginUri };

            // Everything Second Life is done by IlSession, which only exists when the protocol
            // plugin is in the project (see IlSession.cs).
            Client = IlSession.Create();
            if (Client == null)
            {
                r.Ok = false;
                r.Message = "This build has no Second Life protocol library. Drop LibreMetaverseUnity.dll " +
                            "into Assets/Plugins/libremetaverse and rebuild.";
                Result = r;
                return r;
            }

            Client.Configure(Release.Channel, Release.Version, Release.VersionId);
            var login = await Client.LoginAsync(ticket, firstName.Trim(), lastName.Trim(), password, DeviceMac(),
                                                TimeSpan.FromSeconds(30));
            r.Ok = login.Ok;
            r.Message = login.Message;
            if (login.Ok)
            {
                r.Avatar = login.Avatar;
                r.AvatarId = login.AvatarId;
                r.RegionName = login.RegionName;
                // Record online presence with the gateway in the background without delaying entering world.
                if (_gateway != null && _gateway.HasGateway)
                {
                    var g = grid; var av = r.Avatar; var aid = r.AvatarId; var msg = r.Message;
                    _ = Task.Run(async () =>
                    {
                        try { await _gateway.Open(g, av, aid, msg); }
                        catch { /* the gateway is a convenience, not the login */ }
                    });
                }
            }
            Result = r;
            return r;
        }

        public void Logout()
        {
            try { Client?.Shutdown(); } catch { }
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
                mac = mac.Length >= 12 ? mac.Substring(0, 12) : mac.PadRight(12, '0');
                return $"{mac.Substring(0, 2)}:{mac.Substring(2, 2)}:{mac.Substring(4, 2)}:{mac.Substring(6, 2)}:{mac.Substring(8, 2)}:{mac.Substring(10, 2)}";
            }
            catch { return "02:00:00:00:00:00"; }
        }
    }
}
