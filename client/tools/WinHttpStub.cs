// Stand-in for System.Net.Http.WinHttpHandler, which is Windows-only and named by the protocol build.
// A phone never takes this code path, but the assembly has to exist and the type has to be a real
// HttpMessageHandler for IL2CPP to compile the assignment it generates.
using System;
using System.Net.Http;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;

namespace System.Net.Http
{
    public sealed class WinHttpHandler : HttpMessageHandler
    {
        public bool AutomaticDecompression { get; set; }
        public bool ServerCertificateValidationCallback { get; set; }
        public bool UseProxy { get; set; }
        public TimeSpan Timeout { get; set; }
        public ICredentials DefaultProxyCredentials { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => throw new PlatformNotSupportedException("WinHttpHandler is not available on Android.");
    }
}
