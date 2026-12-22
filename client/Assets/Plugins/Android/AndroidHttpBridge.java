package online.socialsplat.viewer;

import java.io.ByteArrayOutputStream;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.HttpURLConnection;
import java.net.URL;
import java.util.ArrayList;
import java.util.List;
import java.util.Map;

// Native Android HTTPS transport backed by HttpURLConnection (Conscrypt TLS 1.3 + Android system CA store).
// Bypasses Mono/IL2CPP HttpClientHandler TLS failures on Android devices.
public class AndroidHttpBridge {
    static {
        System.setProperty("http.keepAlive", "true");
        System.setProperty("http.maxConnections", "8");
    }

    public static class Response {
        public int status;
        public String contentType;
        public String[] headerKeys;
        public String[] headerValues;
        public byte[] body;
        public String error;
    }

    public static Response send(
            String method,
            String urlStr,
            String[] headerKeys,
            String[] headerValues,
            byte[] body,
            int timeoutMs) {
        Response res = new Response();
        HttpURLConnection conn = null;
        try {
            URL url = new URL(urlStr);
            conn = (HttpURLConnection) url.openConnection();
            conn.setRequestMethod(method != null && method.length() > 0 ? method : "GET");
            conn.setInstanceFollowRedirects(true);
            int t = timeoutMs > 0 ? timeoutMs : 30000;
            conn.setConnectTimeout(t);
            conn.setReadTimeout(t);
            conn.setUseCaches(false);

            if (headerKeys != null && headerValues != null) {
                int n = Math.min(headerKeys.length, headerValues.length);
                for (int i = 0; i < n; i++) {
                    String k = headerKeys[i];
                    String v = headerValues[i];
                    if (k == null || k.length() == 0 || v == null) continue;
                    // Let HttpURLConnection manage Content-Length and transparent gzip decoding.
                    if (k.equalsIgnoreCase("Content-Length") || k.equalsIgnoreCase("Accept-Encoding") || k.equalsIgnoreCase("Host")) {
                        continue;
                    }
                    conn.setRequestProperty(k, v);
                }
            }

            if (body != null && body.length > 0) {
                conn.setDoOutput(true);
                conn.setFixedLengthStreamingMode(body.length);
                OutputStream os = conn.getOutputStream();
                try {
                    os.write(body);
                    os.flush();
                } finally {
                    os.close();
                }
            }

            res.status = conn.getResponseCode();
            res.contentType = conn.getContentType();

            List<String> keys = new ArrayList<String>();
            List<String> vals = new ArrayList<String>();
            Map<String, List<String>> hdrs = conn.getHeaderFields();
            if (hdrs != null) {
                for (Map.Entry<String, List<String>> e : hdrs.entrySet()) {
                    String k = e.getKey();
                    if (k == null || e.getValue() == null) continue;
                    for (String v : e.getValue()) {
                        keys.add(k);
                        vals.add(v != null ? v : "");
                    }
                }
            }
            res.headerKeys = keys.toArray(new String[0]);
            res.headerValues = vals.toArray(new String[0]);

            InputStream is = res.status >= 400 ? conn.getErrorStream() : conn.getInputStream();
            if (is != null) {
                try {
                    ByteArrayOutputStream out = new ByteArrayOutputStream();
                    byte[] buf = new byte[8192];
                    int read;
                    while ((read = is.read(buf)) != -1) {
                        out.write(buf, 0, read);
                    }
                    res.body = out.toByteArray();
                } finally {
                    is.close();
                }
            } else {
                res.body = new byte[0];
            }
        } catch (Throwable ex) {
            res.status = 0;
            res.body = new byte[0];
            res.headerKeys = new String[0];
            res.headerValues = new String[0];
            res.error = ex.getClass().getSimpleName() + ": " + ex.getMessage();
        } finally {
            if (conn != null) conn.disconnect();
        }
        return res;
    }
}
