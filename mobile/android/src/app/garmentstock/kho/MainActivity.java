package app.garmentstock.kho;

import android.Manifest;
import android.app.Activity;
import android.content.Context;
import android.content.pm.PackageManager;
import android.graphics.Color;
import android.graphics.Insets;
import android.net.ConnectivityManager;
import android.net.Network;
import android.net.NetworkCapabilities;
import android.net.NetworkRequest;
import android.os.Build;
import android.os.Bundle;
import android.view.WindowInsets;
import android.webkit.JavascriptInterface;
import android.webkit.PermissionRequest;
import android.webkit.WebChromeClient;
import android.webkit.WebResourceRequest;
import android.webkit.WebResourceResponse;
import android.webkit.WebSettings;
import android.webkit.WebView;
import android.webkit.WebViewClient;
import android.widget.FrameLayout;

import java.io.ByteArrayInputStream;
import java.io.ByteArrayOutputStream;
import java.io.File;
import java.io.FileInputStream;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.DatagramPacket;
import java.net.DatagramSocket;
import java.net.InetAddress;
import java.net.InetSocketAddress;
import java.net.Socket;
import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.HashMap;
import java.util.List;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.regex.Pattern;

/**
 * Vỏ Android: hiện giao diện trong assets/www và cho giao diện 5 việc – đọc / ghi tệp riêng của app, gửi gói tin (đã mã hóa) tới máy tính trong mạng nội bộ,
 * tìm máy tính trong mạng, phiên bản app. Không tải gì từ Internet.
 */
public final class MainActivity extends Activity {
    static final String HOST = "appassets.garmentstock.app", HOME = "https://" + HOST + "/index.html";
    static final int UDP_PORT = 47615, MAX = 16 * 1024 * 1024;
    WebView web;
    PermissionRequest pending;
    ConnectivityManager cm;
    ConnectivityManager.NetworkCallback watch;
    final ExecutorService io = Executors.newCachedThreadPool();

    @Override
    protected void onCreate(Bundle state) {
        super.onCreate(state);
        cm = (ConnectivityManager) getSystemService(Context.CONNECTIVITY_SERVICE);
        if ((getApplicationInfo().flags & android.content.pm.ApplicationInfo.FLAG_DEBUGGABLE) != 0) WebView.setWebContentsDebuggingEnabled(true);   // chỉ bản thử (DEBUG=1 build.sh)
        web = new WebView(this);
        FrameLayout root = new FrameLayout(this);
        root.setBackgroundColor(Color.WHITE);
        root.addView(web);
        // Android 15 vẽ tràn viền: chừa thanh trạng thái, thanh điều hướng, tai thỏ và bàn phím
        root.setOnApplyWindowInsetsListener((v, in) -> {
            if (Build.VERSION.SDK_INT >= 30) {
                Insets i = in.getInsets(WindowInsets.Type.systemBars() | WindowInsets.Type.displayCutout() | WindowInsets.Type.ime());
                v.setPadding(i.left, i.top, i.right, i.bottom);
                return WindowInsets.CONSUMED;
            }
            return v.onApplyWindowInsets(in);
        });
        if (Build.VERSION.SDK_INT >= 30) getWindow().setDecorFitsSystemWindows(false); else root.setFitsSystemWindows(true);
        setContentView(root);
        WebSettings s = web.getSettings();
        s.setJavaScriptEnabled(true);
        s.setAllowFileAccess(false);
        s.setAllowContentAccess(false);
        s.setMediaPlaybackRequiresUserGesture(false);
        s.setTextZoom(100);
        web.setWebViewClient(new Client());
        web.setWebChromeClient(new Chrome());
        web.addJavascriptInterface(new Bridge(), "GSK");
        web.loadUrl(HOME);
        watch = new ConnectivityManager.NetworkCallback() {
            @Override public void onAvailable(Network n) { js("window.gskWake&&gskWake()"); }
        };
        cm.registerNetworkCallback(new NetworkRequest.Builder().removeCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET).build(), watch);
    }

    @Override protected void onResume() { super.onResume(); web.onResume(); js("window.gskWake&&gskWake()"); }
    @Override protected void onPause() { web.onPause(); super.onPause(); }
    @Override protected void onDestroy() { cm.unregisterNetworkCallback(watch); io.shutdownNow(); web.destroy(); super.onDestroy(); }

    @Override
    public void onBackPressed() {
        web.evaluateJavascript("window.gskBack?gskBack():false", r -> { if (!"true".equals(r)) moveTaskToBack(true); });
    }

    void js(String code) { runOnUiThread(() -> { if (!isDestroyed()) web.evaluateJavascript(code, null); }); }
    void done(String id, boolean ok, String data) { js("gskDone(" + quote(id) + "," + ok + "," + quote(data) + ")"); }
    static String quote(String s) { return s == null ? "null" : org.json.JSONObject.quote(s); }

    /** Chỉ phục vụ tệp trong app; mọi địa chỉ khác bị chặn. */
    final class Client extends WebViewClient {
        @Override
        public WebResourceResponse shouldInterceptRequest(WebView v, WebResourceRequest r) {
            String path = r.getUrl().getPath();
            if (HOST.equals(r.getUrl().getHost()) && path != null && path.matches("/[A-Za-z]+\\.(html|js|css)"))
                try {
                    String type = path.endsWith(".html") ? "text/html" : path.endsWith(".css") ? "text/css" : "text/javascript";
                    return new WebResourceResponse(type, "utf-8", getAssets().open("www" + path));
                } catch (IOException e) { /* không có tệp */ }
            return new WebResourceResponse("text/plain", "utf-8", 404, "Not Found", new HashMap<>(), new ByteArrayInputStream(new byte[0]));
        }
        @Override public boolean shouldOverrideUrlLoading(WebView v, WebResourceRequest r) { return !HOME.equals(r.getUrl().toString()); }
    }

    final class Chrome extends WebChromeClient {
        @Override
        public void onPermissionRequest(PermissionRequest r) {
            for (String x : r.getResources())
                if (PermissionRequest.RESOURCE_VIDEO_CAPTURE.equals(x) && HOST.equals(r.getOrigin().getHost())) {
                    if (checkSelfPermission(Manifest.permission.CAMERA) == PackageManager.PERMISSION_GRANTED) r.grant(new String[]{x});
                    else { pending = r; requestPermissions(new String[]{Manifest.permission.CAMERA}, 1); }
                    return;
                }
            r.deny();
        }
    }

    @Override
    public void onRequestPermissionsResult(int code, String[] names, int[] got) {
        PermissionRequest r = pending;
        pending = null;
        if (r == null) return;
        if (got.length > 0 && got[0] == PackageManager.PERMISSION_GRANTED) r.grant(new String[]{PermissionRequest.RESOURCE_VIDEO_CAPTURE}); else r.deny();
    }

    static final Pattern NAME = Pattern.compile("[a-z]{1,20}"), IP = Pattern.compile("[0-9.]{7,15}"), ID = Pattern.compile("[0-9a-f]{1,64}");

    final class Bridge {
        File file(String name) { if (!NAME.matcher(name).matches()) throw new IllegalArgumentException(); return new File(getFilesDir(), name + ".json"); }

        @JavascriptInterface public String version() {
            try { return getPackageManager().getPackageInfo(getPackageName(), 0).versionName; } catch (PackageManager.NameNotFoundException e) { return "?"; }
        }

        @JavascriptInterface public synchronized String load(String name) {
            File f = file(name);
            if (!f.exists()) return null;
            try (InputStream in = new FileInputStream(f)) { return new String(readAll(in, Integer.MAX_VALUE), StandardCharsets.UTF_8); } catch (IOException e) { return null; }
        }

        /** Ghi tệp tạm, đẩy hẳn xuống bộ nhớ rồi mới đổi tên: tắt máy / hết pin giữa chừng vẫn còn bản cũ nguyên vẹn. */
        @JavascriptInterface public synchronized boolean save(String name, String text) {
            File f = file(name), t = new File(getFilesDir(), name + ".tmp");
            try (FileOutputStream o = new FileOutputStream(t)) {
                o.write(text.getBytes(StandardCharsets.UTF_8));
                o.getFD().sync();
            } catch (IOException e) { t.delete(); return false; }
            return t.renameTo(f);
        }

        /** Trả nội dung (base64), "403" nếu máy tính từ chối, hoặc báo không liên lạc được. */
        @JavascriptInterface public void http(String id, String host, int port, String device, String b64) {
            io.execute(() -> {
                String res = null;
                if (IP.matcher(host).matches() && ID.matcher(device).matches() && port > 0 && port < 65536)
                    for (Network n : networks()) {
                        try { res = post(n, host, port, device, android.util.Base64.decode(b64, android.util.Base64.DEFAULT)); break; } catch (IOException | RuntimeException e) { /* thử mạng khác */ }
                    }
                done(id, res != null, res);
            });
        }

        /** Hỏi trong mạng: máy tính có mã này đang ở địa chỉ nào. */
        @JavascriptInterface public void discover(String id, String pc) {
            io.execute(() -> {
                String res = null;
                if (ID.matcher(pc).matches()) for (Network n : networks()) { res = find(n, pc); if (res != null) break; }
                done(id, res != null, res);
            });
        }
    }

    /** Mạng Wi-Fi / dây trước: Wi-Fi xưởng không có Internet thì Android vẫn chọn 4G làm mạng chính, phải chỉ rõ mạng. null = để hệ thống chọn. */
    List<Network> networks() {
        List<Network> r = new ArrayList<>();
        for (Network n : cm.getAllNetworks()) {
            NetworkCapabilities c = cm.getNetworkCapabilities(n);
            if (c != null && !c.hasTransport(NetworkCapabilities.TRANSPORT_VPN) && (c.hasTransport(NetworkCapabilities.TRANSPORT_WIFI) || c.hasTransport(NetworkCapabilities.TRANSPORT_ETHERNET))) r.add(n);
        }
        r.add(null);   // điện thoại phát Wi-Fi cho máy tính (hotspot): không có trong danh sách trên
        return r;
    }

    static String post(Network n, String host, int port, String device, byte[] body) throws IOException {
        try (Socket s = n == null ? new Socket() : n.getSocketFactory().createSocket()) {
            s.connect(new InetSocketAddress(InetAddress.getByName(host), port), 2500);
            s.setSoTimeout(20000);
            OutputStream o = s.getOutputStream();
            o.write(("POST /gsk/1 HTTP/1.1\r\nHost: " + host + "\r\nX-GSK-Device: " + device + "\r\nContent-Length: " + body.length + "\r\nConnection: close\r\n\r\n").getBytes(StandardCharsets.US_ASCII));
            o.write(body);
            o.flush();
            byte[] all = readAll(s.getInputStream(), MAX);
            int e = -1;
            for (int i = 0; i + 3 < all.length; i++) if (all[i] == 13 && all[i + 1] == 10 && all[i + 2] == 13 && all[i + 3] == 10) { e = i; break; }
            if (e < 0) throw new IOException();
            String head = new String(all, 0, e, StandardCharsets.US_ASCII);
            if (head.startsWith("HTTP/1.1 403")) return "403";
            if (!head.startsWith("HTTP/1.1 200")) throw new IOException();
            return android.util.Base64.encodeToString(all, e + 4, all.length - e - 4, android.util.Base64.NO_WRAP);
        }
    }

    String find(Network n, String pc) {
        byte[] hello = ("GSK1?" + pc).getBytes(StandardCharsets.US_ASCII);
        String want = "GSK1!" + pc + "|";
        try (DatagramSocket s = new DatagramSocket()) {
            if (n != null) n.bindSocket(s);
            s.setBroadcast(true);
            s.setSoTimeout(700);
            for (int i = 0; i < 2; i++) {
                s.send(new DatagramPacket(hello, hello.length, InetAddress.getByName("255.255.255.255"), UDP_PORT));
                try {
                    DatagramPacket p = new DatagramPacket(new byte[200], 200);
                    s.receive(p);
                    String t = new String(p.getData(), 0, p.getLength(), StandardCharsets.US_ASCII);
                    if (t.startsWith(want) && t.substring(want.length()).matches("[0-9]{1,5}")) return p.getAddress().getHostAddress() + ":" + t.substring(want.length());
                } catch (java.net.SocketTimeoutException e) { /* hỏi lại */ }
            }
        } catch (IOException e) { /* mạng không cho phát */ }
        return null;
    }

    static byte[] readAll(InputStream in, int max) throws IOException {
        ByteArrayOutputStream o = new ByteArrayOutputStream();
        byte[] b = new byte[16384];
        for (int k; (k = in.read(b)) > 0; ) { if (o.size() + k > max) throw new IOException(); o.write(b, 0, k); }
        return o.toByteArray();
    }
}
