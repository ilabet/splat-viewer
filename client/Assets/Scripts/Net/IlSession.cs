// Splat Viewer - the Second Life protocol side, isolated behind one small bridge.
//
// This file is compiled only when the LibreMetaverseUnity plugin is in the project (the asmdef's
// version define sets SPLAT_LIBREMETAVERSE). Without it, IlSession.Create() returns null and the
// viewer still runs: login screen, gateway, HUD and world shell all work, only the grid does not.
//
// Policy 2.e: the username and password are used here, on the device, for one login request to
// Linden Lab's login server. They are never stored, logged, or sent to the gateway.
#if SPLAT_LIBREMETAVERSE
using System;
using System.Threading.Tasks;
using LibreMetaverse;

namespace SplatViewer.Net
{
    public sealed class IlSession
    {
        GridClient _client;

        public bool Connected => _client != null && _client.Network.Connected;

        public static IlSession Create() => new IlSession();

        public void Configure(string channel, string version, string versionId)
        {
            _client ??= new GridClient();
            _client.Settings.VIEWER_NAME = channel;
            _client.Settings.VIEWER_VERSION = version;
            _client.Settings.USER_AGENT = $"SplatViewer/{version} ({versionId})";
        }

        public async Task<LoginResult> LoginAsync(Ticket ticket, string first, string last, string password,
                                                  string mac, TimeSpan timeout)
        {
            var r = new LoginResult();
            _client ??= new GridClient();

            var settings = new LoginParams(Environment.MachineName, first, last, password)
            {
                LoginServer = new Uri(ticket.LoginUri),
            };
            settings.LoginOptions.Add("token_type", ticket.TokenType);
            settings.LoginOptions.Add("token", ticket.Token);
            settings.LoginOptions.Add("mac", mac);       // the device's own MAC (Policy 2.c)

            var done = new TaskCompletionSource<bool>();
            void OnProgress(object _, LoginProgressEventArgs e)
            {
                if (e.Status == LoginStatus.Success) done.TrySetResult(true);
                else if (e.Status == LoginStatus.Failed || e.Status == LoginStatus.Error) done.TrySetResult(false);
            }
            void OnDisconnected(object _, DisconnectedEventArgs e) => done.TrySetResult(false);

            _client.Network.LoginProgress += OnProgress;
            _client.Network.Disconnected += OnDisconnected;
            try
            {
                _client.Network.BeginLogin(settings);
                var finished = await Task.WhenAny(done.Task, Task.Delay(timeout));
                r.Ok = finished == done.Task && done.Task.Result;
                r.Message = _client.Network.LoginMessage ?? "";
                if (r.Ok)
                {
                    r.Avatar = _client.Self.Name ?? (first + " " + last);
                    r.AvatarId = _client.Self.AgentID.ToString();
                    r.RegionName = _client.Network.CurrentSim?.Name ?? "";
                }
            }
            finally
            {
                _client.Network.LoginProgress -= OnProgress;
                _client.Network.Disconnected -= OnDisconnected;
            }
            return r;
        }

        public void Shutdown()
        {
            try { _client?.Network.Shutdown(); } catch { /* already gone */ }
            _client = null;
        }
    }
}
#else
using System;
using System.Threading.Tasks;

namespace SplatViewer.Net
{
    // Stub used when the protocol library is not in the project.
    public sealed class IlSession
    {
        public bool Connected => false;
        public static IlSession Create() => null;
        public void Configure(string channel, string version, string versionId) { }
        public Task<LoginResult> LoginAsync(Ticket t, string f, string l, string p, string mac, TimeSpan timeout)
            => Task.FromResult(new LoginResult { Ok = false, Message = "No protocol library in this build." });
        public void Shutdown() { }
    }
}
#endif
