package com.oscuma.audioshare;

import android.content.Context;
import android.media.AudioDeviceInfo;
import android.media.AudioManager;
import java.io.IOException;
import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

final class AndroidDeviceCatalog {
    private AndroidDeviceCatalog() { }
    static JSONArray devices(Context context, boolean input) throws JSONException {
        JSONArray result = new JSONArray();
        result.put(new JSONObject().put("id", "0").put("name", "Predeterminado del teléfono"));
        AudioManager manager = context.getSystemService(AudioManager.class);
        for (AudioDeviceInfo device : manager.getDevices(input ? AudioManager.GET_DEVICES_INPUTS : AudioManager.GET_DEVICES_OUTPUTS)) {
            String name = device.getProductName().toString();
            if (name.trim().isEmpty()) name = input ? "Entrada de audio" : "Salida de audio";
            result.put(new JSONObject().put("id", String.valueOf(device.getId()))
                    .put("name", name + " · " + kind(device.getType())).put("type", device.getType()));
        }
        return result;
    }
    static AudioDeviceInfo find(Context context, int id, boolean input) throws IOException {
        if (id == 0) return null;
        AudioManager manager = context.getSystemService(AudioManager.class);
        for (AudioDeviceInfo device : manager.getDevices(input ? AudioManager.GET_DEVICES_INPUTS : AudioManager.GET_DEVICES_OUTPUTS))
            if (device.getId() == id) return device;
        throw new IOException("El dispositivo elegido ya no está conectado; vuelve a seleccionarlo en Dispositivos");
    }
    static String kind(int type) {
        switch (type) {
            case AudioDeviceInfo.TYPE_BUILTIN_MIC: return "Micrófono integrado";
            case AudioDeviceInfo.TYPE_BUILTIN_SPEAKER: return "Altavoz";
            case AudioDeviceInfo.TYPE_BUILTIN_EARPIECE: return "Auricular";
            case AudioDeviceInfo.TYPE_WIRED_HEADSET: return "Auriculares con micrófono";
            case AudioDeviceInfo.TYPE_WIRED_HEADPHONES: return "Auriculares";
            case AudioDeviceInfo.TYPE_USB_DEVICE: case AudioDeviceInfo.TYPE_USB_HEADSET: return "USB";
            case AudioDeviceInfo.TYPE_BLUETOOTH_A2DP: case AudioDeviceInfo.TYPE_BLUETOOTH_SCO: return "Bluetooth";
            default: return "Audio " + type;
        }
    }
}
