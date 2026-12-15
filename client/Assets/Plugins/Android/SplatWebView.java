package online.socialsplat.viewer;

import android.app.Activity;
import android.graphics.Color;
import android.view.Gravity;
import android.view.View;
import android.webkit.CookieManager;
import android.webkit.WebChromeClient;
import android.webkit.WebSettings;
import android.webkit.WebView;
import android.webkit.WebViewClient;
import android.widget.FrameLayout;

// Native Android WebView overlay for the Social Splat HUD (socialsplat.online/hud-screen).
public class SplatWebView {
    private static WebView web;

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
                    s.setUserAgentString(s.getUserAgentString() + " SocialSplatViewer/" + version);
                    CookieManager.getInstance().setAcceptCookie(true);
                    CookieManager.getInstance().setAcceptThirdPartyCookies(web, true);
                    web.setWebViewClient(new WebViewClient());
                    web.setWebChromeClient(new WebChromeClient());
                    web.setBackgroundColor(Color.parseColor("#1C1C21"));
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
