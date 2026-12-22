package online.socialsplat.viewer;

import android.app.Activity;
import android.graphics.Color;
import android.view.Gravity;
import android.view.View;
import android.webkit.CookieManager;
import android.webkit.JavascriptInterface;
import android.webkit.WebChromeClient;
import android.webkit.WebSettings;
import android.webkit.WebView;
import android.webkit.WebViewClient;
import android.widget.FrameLayout;

// Native Android WebView overlay for Social Splat (socialsplat.online).
// Fits the site neatly inside the mobile split-screen frame and detects Social Splat sign-in
// so the viewer can prompt "Link Social Splat Profile?".
public class SplatWebView {
    private static WebView web;
    private static volatile String detectedUser = "";
    private static volatile String detectedAvatar = "";
    private static volatile boolean pendingProfile = false;

    private static final String PROFILE_DETECT_JS =
        "(function(){" +
        "if(window.__splatProfileHooked)return;window.__splatProfileHooked=true;" +
        "function pick(obj){" +
        "  if(!obj||typeof obj!=='object')return null;" +
        "  var u=obj.username||obj.display_name||obj.displayName||obj.handle||obj.name||obj.full_name||obj.email;" +
        "  var a=obj.avatar_url||obj.avatarUrl||obj.avatar||obj.picture||obj.photoURL||'';" +
        "  if(u&&typeof u==='string'&&u.length>0&&u.length<80)return{u:u,a:typeof a==='string'?a:''};" +
        "  if(obj.user)return pick(obj.user);" +
        "  if(obj.user_metadata)return pick(obj.user_metadata);" +
        "  if(obj.profile)return pick(obj.profile);" +
        "  if(obj.currentSession&&obj.currentSession.user)return pick(obj.currentSession.user);" +
        "  return null;" +
        "}" +
        "function scan(){" +
        "  try{" +
        "    for(var i=0;i<localStorage.length;i++){" +
        "      var k=localStorage.key(i)||'';" +
        "      if(!/auth|user|profile|session|splat|sb-/i.test(k))continue;" +
        "      var raw=localStorage.getItem(k);if(!raw||raw[0]!=='{')continue;" +
        "      var r=pick(JSON.parse(raw));" +
        "      if(r&&window.SplatBridge){window.SplatBridge.reportProfile(r.u,r.a);return;}" +
        "    }" +
        "    var hasLogout=!!document.querySelector('a[href*=\"logout\"],button[aria-label*=\"Sign out\"],button[aria-label*=\"Log out\"]');" +
        "    if(!hasLogout){" +
        "      var btns=document.querySelectorAll('button,a');" +
        "      for(var b=0;b<btns.length;b++){var t=(btns[b].textContent||'').trim();if(/^(sign out|log out)$/i.test(t)){hasLogout=true;break;}}" +
        "    }" +
        "    if(hasLogout){" +
        "      var el=document.querySelector('[data-username],[data-profile-name],a[href*=\"/profile\"]');" +
        "      var name=el?((el.getAttribute('data-username')||el.getAttribute('data-profile-name')||el.textContent||'').trim()):'';" +
        "      var img=document.querySelector('a[href*=\"/profile\"] img, header img[alt*=\"avatar\" i], header img[alt*=\"profile\" i]');" +
        "      var av=img?(img.src||''):'';" +
        "      if(name&&name.length>0&&name.length<60&&!/^(profile|my profile|account)$/i.test(name)&&window.SplatBridge){" +
        "        window.SplatBridge.reportProfile(name,av);return;" +
        "      }" +
        "    }" +
        "  }catch(e){}" +
        "}" +
        "scan();setInterval(scan,2000);" +
        "})();";

    private static class SplatJsBridge {
        @JavascriptInterface
        public void reportProfile(String username, String avatarUrl) {
            if (username == null) return;
            String clean = username.trim();
            if (clean.length() == 0) return;
            if (!clean.equals(detectedUser)) {
                detectedUser = clean;
                detectedAvatar = avatarUrl != null ? avatarUrl.trim() : "";
                pendingProfile = true;
            }
        }
    }

    public static boolean hasPendingProfile() {
        return pendingProfile;
    }

    public static String consumeDetectedUser() {
        pendingProfile = false;
        return detectedUser != null ? detectedUser : "";
    }

    public static String getDetectedAvatar() {
        return detectedAvatar != null ? detectedAvatar : "";
    }

    public static void show(final Activity a, final String url, final int left, final int top, final int width, final int height, final String version) {
        a.runOnUiThread(new Runnable() {
            public void run() {
                if (web == null) {
                    web = new WebView(a);
                    WebSettings s = web.getSettings();
                    s.setJavaScriptEnabled(true);
                    s.setDomStorageEnabled(true);
                    s.setMediaPlaybackRequiresUserGesture(false);
                    s.setLoadWithOverviewMode(true);
                    s.setUseWideViewPort(true);
                    s.setSupportZoom(true);
                    s.setBuiltInZoomControls(true);
                    s.setDisplayZoomControls(false);
                    s.setTextZoom(85);
                    s.setUserAgentString(s.getUserAgentString() + " SocialSplatViewer/" + version);
                    CookieManager.getInstance().setAcceptCookie(true);
                    CookieManager.getInstance().setAcceptThirdPartyCookies(web, true);
                    web.addJavascriptInterface(new SplatJsBridge(), "SplatBridge");
                    web.setWebViewClient(new WebViewClient() {
                        @Override
                        public void onPageFinished(WebView view, String loadedUrl) {
                            super.onPageFinished(view, loadedUrl);
                            // Keep layout fitted cleanly inside the mobile split-screen frame.
                            view.evaluateJavascript(
                                "(function(){try{document.documentElement.style.overflowX='hidden';" +
                                "var m=document.querySelector('meta[name=\"viewport\"]');" +
                                "if(!m){m=document.createElement('meta');m.name='viewport';document.head.appendChild(m);}" +
                                "m.content='width=device-width, initial-scale=0.85, maximum-scale=2.0, user-scalable=yes';" +
                                "}catch(e){}})();" + PROFILE_DETECT_JS, null);
                        }
                    });
                    web.setWebChromeClient(new WebChromeClient());
                    web.setBackgroundColor(Color.parseColor("#14121C"));
                    a.addContentView(web, new FrameLayout.LayoutParams(width, height));
                }
                FrameLayout.LayoutParams p = new FrameLayout.LayoutParams(width, height);
                p.gravity = Gravity.TOP | Gravity.LEFT;
                p.leftMargin = left;
                p.topMargin = top;
                web.setLayoutParams(p);
                web.setVisibility(View.VISIBLE);
                web.bringToFront();
                if (url != null && url.length() > 0) web.loadUrl(url);
            }
        });
    }

    public static void goBack(final Activity a) {
        a.runOnUiThread(new Runnable() {
            public void run() {
                if (web != null && web.canGoBack()) web.goBack();
            }
        });
    }

    public static void hide(final Activity a) {
        a.runOnUiThread(new Runnable() {
            public void run() {
                if (web != null) web.setVisibility(View.GONE);
            }
        });
    }
}
