// Splat Viewer - the one call the login screen makes, kept in its own file so the UI has no
// dependency on how the grid session is implemented.
using System.Threading.Tasks;
using UnityEngine;

namespace SplatViewer.Net
{
    public static class LoginBridge
    {
        public static Task<LoginResult> SignIn(string first, string last, string password, string grid, string gateway)
        {
            // The password is handed straight to Linden Lab's login server by SlSession; the gateway
            // only supplies the token. Nothing is cached or written to disk.
            var session = new SlSession(new GatewayClient(gateway, SystemInfo.deviceUniqueIdentifier));
            PlayerSession.Current = session;
            return session.Login(first, last, password, grid);
        }
    }

    public static class PlayerSession
    {
        public static SlSession Current;
        public static bool LoggedIn => Current != null && Current.LoggedIn;
    }
}
