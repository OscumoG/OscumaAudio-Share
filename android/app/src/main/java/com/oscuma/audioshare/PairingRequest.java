package com.oscuma.audioshare;

import java.net.URI;
import java.net.URISyntaxException;
import java.net.URLDecoder;
import java.nio.charset.StandardCharsets;
import java.util.HashMap;
import java.util.Map;

/** Parses pairing data, never opens a URL, saves a secret or starts a session. */
final class PairingRequest {
    final String host, code, mode;
    final int port;
    private PairingRequest(String host, int port, String code, String mode) { this.host = host; this.port = port; this.code = code; this.mode = mode; }
    static PairingRequest parse(String scanned) {
        if (scanned == null || scanned.length() > 2048) throw new IllegalArgumentException("QR de emparejamiento inválido");
        try {
            URI uri = new URI(scanned);
            if (!"oscumaaudio".equals(uri.getScheme()) || !"pair".equals(uri.getHost())
                    || uri.getUserInfo() != null || uri.getPort() != -1 || uri.getFragment() != null
                    || (uri.getPath() != null && !uri.getPath().isEmpty()))
                throw new IllegalArgumentException("Este QR no pertenece a OscumaAudio Share");
            Map<String, String> values = new HashMap<>();
            String query = uri.getRawQuery();
            if (query == null) throw new IllegalArgumentException("El QR no contiene datos de conexión");
            for (String part : query.split("&", -1)) {
                String[] field = part.split("=", 2);
                if (field.length != 2) throw new IllegalArgumentException("Campo QR inválido");
                String key = URLDecoder.decode(field[0], StandardCharsets.UTF_8.name());
                String value = URLDecoder.decode(field[1], StandardCharsets.UTF_8.name());
                if (!("v".equals(key) || "host".equals(key) || "port".equals(key) || "code".equals(key) || "mode".equals(key))
                        || values.put(key, value) != null) throw new IllegalArgumentException("Campo QR desconocido o duplicado");
            }
            if (!"1".equals(values.get("v")) || (values.size() != 4 && values.size() != 5)) throw new IllegalArgumentException("Versión de QR no compatible");
            String host = values.get("host"), port = values.get("port"), code = values.get("code");
            if (host == null || host.length() > 253 || !host.matches("[A-Za-z0-9][A-Za-z0-9.-]*"))
                throw new IllegalArgumentException("Dirección QR inválida");
            if (port == null || !port.matches("[0-9]{4,5}")) throw new IllegalArgumentException("Puerto QR inválido");
            int number = Integer.parseInt(port);
            if (number < 1024 || number > 65535) throw new IllegalArgumentException("Puerto QR fuera de rango");
            if (code == null || !code.matches("[0-9a-fA-F]{32}:[0-9a-fA-F]{64}(?::T[12])?"))
                throw new IllegalArgumentException("Código QR inválido");
            String mode = values.get("mode");
            if (mode != null && !mode.matches("lan|wifiDirect|usb")) throw new IllegalArgumentException("Modo de conexión QR inválido");
            return new PairingRequest(host, number, code, mode);
        } catch (URISyntaxException | java.io.UnsupportedEncodingException error) {
            throw new IllegalArgumentException("QR de emparejamiento inválido", error);
        }
    }
}
