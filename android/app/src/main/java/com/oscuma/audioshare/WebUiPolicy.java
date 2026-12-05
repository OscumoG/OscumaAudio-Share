package com.oscuma.audioshare;

import java.net.URI;
import java.net.URISyntaxException;

/** Local UI only. This class is JVM-testable and shared by navigation and resource checks. */
final class WebUiPolicy {
    static final String ORIGIN = "https://oscuma.local";
    static final String ENTRY = ORIGIN + "/index.html";
    static final int MAX_MESSAGE_CHARS = 65536;
    private WebUiPolicy() { }

    static String assetPath(String url) {
        if (url == null || url.length() > 4096) return null;
        try {
            URI uri = new URI(url);
            if (!"https".equals(uri.getScheme()) || !"oscuma.local".equals(uri.getHost())
                    || uri.getPort() != -1 || uri.getRawUserInfo() != null || uri.getRawQuery() != null) return null;
            String path = uri.getRawPath();
            // No decoding, dot segments, escapes, absolute asset paths or alternate separators.
            if (path == null || path.length() < 2 || !path.matches("/[A-Za-z0-9_/-]+\\.[A-Za-z0-9]+")
                    || path.contains("//") || path.contains("..")) return null;
            if (!(path.endsWith(".html") || path.endsWith(".css") || path.endsWith(".js")
                    || path.endsWith(".json") || path.endsWith(".svg") || path.endsWith(".woff2")
                    || path.endsWith(".png") || path.endsWith(".ico"))) return null;
            return "ui" + path;
        } catch (URISyntaxException ignored) { return null; }
    }

    static boolean isEntry(String url) {
        if (url == null) return false;
        int hash = url.indexOf('#');
        return ENTRY.equals(hash < 0 ? url : url.substring(0, hash));
    }

    static String mime(String asset) {
        if (asset.endsWith(".js")) return "application/javascript";
        if (asset.endsWith(".css")) return "text/css";
        if (asset.endsWith(".html")) return "text/html";
        if (asset.endsWith(".json")) return "application/json";
        if (asset.endsWith(".svg")) return "image/svg+xml";
        if (asset.endsWith(".woff2")) return "font/woff2";
        if (asset.endsWith(".png")) return "image/png";
        return "image/x-icon";
    }
}
