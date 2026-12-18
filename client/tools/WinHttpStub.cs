// Android/mobile stand-in for System.Net.Http.WinHttpHandler, which LibreMetaverse's net481 build
// instantiates unconditionally in GridClient.InitializeHttpCapsClient(). Subclassing HttpClientHandler
// delegates all login and capability HTTPS requests to Unity's real platform HTTP stack instead of
// throwing PlatformNotSupportedException.
using System;
using System.Net;
using System.Net.Http;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;

namespace System.Net.Http
{
    public sealed class WinHttpHandler : HttpClientHandler
    {
        public bool AutomaticRedirection
        {
            get => AllowAutoRedirect;
            set => AllowAutoRedirect = value;
        }

        public Func<HttpRequestMessage, X509Certificate2, X509Chain, SslPolicyErrors, bool> ServerCertificateValidationCallback
        {
            get => ServerCertificateCustomValidationCallback;
            set => ServerCertificateCustomValidationCallback = value;
        }

        public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(100);
    }
}
