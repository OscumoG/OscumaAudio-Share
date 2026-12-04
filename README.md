# OscumaAudio Share

**v0.1.0-alpha.2 · Windows + Android · micrófono y audio simultáneos**

Envía el micrófono del teléfono al PC y escucha el audio del PC en el teléfono. Puedes usar ambas direcciones a la vez, una sola o mantener la conexión con todo pausado. Cada dirección tiene su interruptor en los dos dispositivos; conectar no activa la captura.

## Qué incluye esta versión

- Aplicación Windows en C#/.NET 8 y aplicación Android nativa, desde Android 8.0 (API 26).
- Botón **Activar ambos**, controles independientes y estado por dirección.
- Captura, reproducción, recepción de red y envío de red independientes: una escritura lenta no retiene el dispositivo de audio ni el control de la otra dirección.
- TLS con certificado fijado por huella SHA-256 y código aleatorio por sesión; no requiere cuentas ni servidores externos.
- PCM de 48 kHz y 16 bits: mono hacia Windows, estéreo hacia Android.
- En Windows 11, captura de todas las aplicaciones **excluyendo el audio que reproduce OscumaAudio Share**. Permite monitorizar el micrófono y compartir audio en el mismo dispositivo sin el retorno digital directo.
- En Windows 10, captura de un dispositivo de reproducción seleccionado. Para ambas direcciones se necesitan destinos distintos (por ejemplo, altavoces para capturar y entrada de un cable virtual para el micrófono).
- Servicio Android en primer plano, notificación para desconectar, continuidad al bloquear la pantalla y reducción de eco opcional si el dispositivo la ofrece.
- Colas acotadas, invalidación de audio pendiente al desactivar una dirección y cierre por pérdida de conexión.

**Es una versión de desarrollo.** Las pruebas automáticas verifican el protocolo y las sesiones reales de C# y Java usando audio sintético. No sustituyen una prueba audible en hardware Windows/Android. La latencia real, los controladores, la reducción de eco y el comportamiento de ahorro de batería todavía requieren validación en dispositivos.

## Usar micrófono y audio al mismo tiempo

1. En Windows, elige el **destino del micrófono del teléfono**. Para usarlo en Discord, un juego u otra app, selecciona la entrada de reproducción de un cable virtual instalado por ti; después selecciona su salida de grabación como micrófono en esa app. Para escucharte, selecciona auriculares.
2. En Windows 11 deja activado **Capturar todas las aplicaciones, excluyendo el retorno del micrófono**. Este modo incluye todas las salidas del PC, por lo que el selector de dispositivo de captura queda deshabilitado. En Windows 10 elige un dispositivo de captura distinto al destino del micrófono.
3. Pulsa **Iniciar servidor** y copia el código de emparejamiento.
4. En Android introduce la IP del PC, puerto (49821 por defecto) y código. Conecta ambos a la misma red; no se necesita Internet.
5. Pulsa **Activar ambos** en Windows y **Activar micrófono + audio del PC** en Android. Autoriza el micrófono y las notificaciones cuando corresponda.
6. Puedes apagar el micrófono y seguir escuchando el PC; puedes apagar la recepción del PC y seguir usando el micrófono. **Pausar todo** en Windows conserva la conexión.
7. Para cerrar la sesión, pulsa **Desconectar** en Android, su notificación, o **Detener y desconectar** en Windows. Quitar la tarea Android de aplicaciones recientes también detiene la sesión.

| Micrófono | Audio PC | Resultado |
|---|---|---|
| Apagado | Apagado | Conectado, sin captura ni reproducción |
| Activado | Apagado | Teléfono → PC |
| Apagado | Activado | PC → teléfono; no necesita permiso de micrófono |
| Activado | Activado | Ambas direcciones simultáneas |

Cada dirección se activa únicamente cuando la habilitan ambos extremos. Un interruptor habilitado puede aparecer como «esperando permiso en Windows» si el PC aún no autorizó esa dirección.

### Retorno digital y eco acústico

La exclusión de proceso evita recapturar el audio reproducido por esta aplicación; no elimina el eco que un altavoz produce físicamente en el micrófono ni el retorno creado por otras aplicaciones que monitorizan el micrófono. Usa auriculares en el teléfono. La reducción de eco de Android se intenta mediante su efecto nativo; depende del fabricante y de la ruta de sonido, y no se promete que elimine todo el eco.

La API de exclusión requiere Windows build 20348 o posterior (disponible en Windows 11; Windows 10 de escritorio 19045 usa el modo de dispositivos distintos). Si una activación de audio falla, se muestra el error y se cierra la sesión: no se cambia silenciosamente a una captura que pueda causar retorno.

## Wi-Fi y USB

La versión actual usa una conexión IP manual sobre TCP. Funciona sobre una red local que permita comunicar ambos dispositivos. Para USB existen dos rutas de prueba:

- **Tethering USB:** activar compartir Internet por USB en Android y usar la IP de la interfaz correspondiente de Windows. Solo se requiere el enlace local entre ellos; compatibilidad y configuración dependen del dispositivo.
- **ADB reverse para desarrollo:** con depuración USB autorizada, ejecutar `adb reverse tcp:49821 tcp:49821` y conectar Android a `127.0.0.1`, puerto `49821`.

No incluye aún Wi-Fi Direct nativo, descubrimiento automático ni un protocolo USB nativo. No abras este puerto a Internet. Si Windows pregunta por el cortafuegos, permite la aplicación solo en tu red privada.

## Compilar

### Windows

.NET 8 SDK, Windows 10/11:

```powershell
dotnet build windows/OscumaAudioShare.csproj -c Release
dotnet run --project windows/OscumaAudioShare.csproj
dotnet publish windows/OscumaAudioShare.csproj -c Release -r win-x64 --self-contained true -o artifacts/windows
```

La carpeta publicada incluye `OscumaAudioShare.exe` y sus dependencias. Conserva la carpeta completa. No necesita un .NET instalado por separado. La compilación se puede realizar desde Linux; ejecutar WASAPI y la interfaz requiere Windows.

### Android

JDK 17, Gradle 8.9 y Android SDK 35:

```sh
gradle -p android :app:assembleDebug --no-daemon
```

APK de desarrollo: `android/app/build/outputs/apk/debug/app-debug.apk`. No es un APK de producción firmado para distribuir en tiendas. `targetSdk` es 34; `compileSdk` es 35.

### Pruebas y CI

Consulta [las pruebas y sus límites](docs/testing.md). GitHub Actions construye Windows x64 y el APK de desarrollo, y ejecuta las pruebas de sesión con los mismos archivos de producción que usan las apps.

## Recorrido por el código

Lee [la arquitectura](docs/architecture.md) para seguir el camino del sonido, [el protocolo](docs/protocol.md) para entender los mensajes y [el registro de cambios](CHANGELOG.md) para ver qué cambió.

Pendiente: pruebas en hardware, micrófono virtual propio, Wi-Fi Direct/USB nativos, Opus/transporte de menor latencia, sincronización de relojes, ajustes DSP, instaladores y Linux.
