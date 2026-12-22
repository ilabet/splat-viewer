// Android/mobile stand-in for System.Net.Http.WinHttpHandler, which LibreMetaverse's net481 build
// instantiates unconditionally in GridClient.InitializeHttpCapsClient().
//
// When CustomTransport is registered (AndroidHttpTransport on Android), all HTTPS requests route
// through Android's native HttpURLConnection (Conscrypt TLS + system CA store) instead of Mono's
// HttpClientHandler, eliminating "An error occurred while sending the request." on Android.
using System;
using System.Net;
using System.Net.Http;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;

namespace System.Net.Http
{
    public sealed class WinHttpHandler : HttpClientHandler
    {
        public static Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> CustomTransport;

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

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var transport = CustomTransport;
            if (transport != null) return transport(request, cancellationToken);
            return base.SendAsync(request, cancellationToken);
        }
    }
}
