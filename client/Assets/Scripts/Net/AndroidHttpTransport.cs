// Social Splat Mobile - routes all WinHttpHandler HTTPS requests through Android's native
// HttpURLConnection (Conscrypt TLS + Android system CA store) so Second Life login and capability
// requests never fail with Mono/IL2CPP's "An error occurred while sending the request." error.
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace SplatViewer.Net
{
    public static class AndroidHttpTransport
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        public static void Register()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            WinHttpHandler.CustomTransport = SendAsync;
#endif
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        public static async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            var method = request.Method?.Method ?? "GET";
            var url = request.RequestUri?.AbsoluteUri ?? "";
            if (string.IsNullOrEmpty(url))
                throw new HttpRequestException("Request URI is empty.");

            var keys = new List<string>();
            var vals = new List<string>();
            foreach (var h in request.Headers)
            {
                keys.Add(h.Key);
                vals.Add(string.Join(", ", h.Value));
            }

            byte[] body = null;
            if (request.Content != null)
            {
                foreach (var h in request.Content.Headers)
                {
                    keys.Add(h.Key);
                    vals.Add(string.Join(", ", h.Value));
                }
                body = await request.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
            }

            var keyArr = keys.ToArray();
            var valArr = vals.ToArray();

            return await Task.Run(() =>
            {
                ct.ThrowIfCancellationRequested();
                AndroidJNI.AttachCurrentThread();
                try
                {
                    using (var bridge = new AndroidJavaClass("online.socialsplat.viewer.AndroidHttpBridge"))
                    using (var res = bridge.CallStatic<AndroidJavaObject>(
                        "send", method, url, keyArr, valArr, body ?? Array.Empty<byte>(), 40000))
                    {
                        var err = res.Get<string>("error");
                        var status = res.Get<int>("status");
                        if (!string.IsNullOrEmpty(err) || status <= 0)
                            throw new HttpRequestException($"Android HTTPS error ({url}): {err}");

                        var respBytes = res.Get<byte[]>("body") ?? Array.Empty<byte>();
                        var contentType = res.Get<string>("contentType");
                        var rKeys = res.Get<string[]>("headerKeys") ?? Array.Empty<string>();
                        var rVals = res.Get<string[]>("headerValues") ?? Array.Empty<string>();

                        var msg = new HttpResponseMessage((HttpStatusCode)status)
                        {
                            RequestMessage = request,
                            Content = new ByteArrayContent(respBytes),
                        };

                        int n = Math.Min(rKeys.Length, rVals.Length);
                        for (int i = 0; i < n; i++)
                        {
                            var k = rKeys[i];
                            var v = rVals[i] ?? "";
                            if (string.IsNullOrEmpty(k)) continue;
                            if (!msg.Headers.TryAddWithoutValidation(k, v))
                                msg.Content.Headers.TryAddWithoutValidation(k, v);
                        }

                        if (!string.IsNullOrEmpty(contentType) && msg.Content.Headers.ContentType == null)
                        {
                            if (MediaTypeHeaderValue.TryParse(contentType, out var mt))
                                msg.Content.Headers.ContentType = mt;
                        }
                        return msg;
                    }
                }
                finally
                {
                    AndroidJNI.DetachCurrentThread();
                }
            }, ct).ConfigureAwait(false);
        }
#endif
    }
}
