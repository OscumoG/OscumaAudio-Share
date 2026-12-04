package com.oscuma.audioshare;

/** Transport selection never grants an audio permission or changes the TLS identity. */
enum ConnectionMode {
    LAN("Red local / IP manual"), WIFI_DIRECT("Wi-Fi Direct"), USB_ADB("USB mediante ADB");

    private final String label;
    ConnectionMode(String label) { this.label = label; }
    @Override public String toString() { return label; }

    static ConnectionMode fromId(int id) {
        if (id < 0 || id >= values().length) throw new IllegalArgumentException("Modo de conexión inválido");
        return values()[id];
    }

    String serverAddress(String manual, String direct) {
        if (this == USB_ADB) return "127.0.0.1";
        if (this == WIFI_DIRECT) {
            if (direct == null || direct.isEmpty())
                throw new IllegalStateException("Primero enlaza el teléfono al anfitrión Wi-Fi Direct de Windows");
            return direct;
        }
        if (manual == null || manual.trim().isEmpty()) throw new IllegalArgumentException("Indica la IP del PC");
        return manual.trim();
    }
}
