# OscumaAudio Share
**v0.1.0-alpha.1 — Windows + Android**

Prototipo local de audio bidireccional. Sin cuentas ni servidor intermediario. Cada dirección necesita autorización explícita en los dos dispositivos, y las dos se pueden activar o desactivar por separado.

## Estado
- Windows: WinForms (.NET 8), captura del audio de un dispositivo de reproducción por WASAPI loopback, recepción del micrófono en una salida elegida.
- Android: aplicación nativa Java, AudioRecord / AudioTrack, permisos de micrófono, conexión y dos interruptores independientes.
- Transporte: TCP con TLS y emparejamiento por huella SHA-256 y secreto aleatorio por sesión. PCM 48 kHz, 16 bits, mono hacia Windows y estéreo hacia Android.
- Red local: IP manual, Wi-Fi o una red USB. Para desarrollo también se puede usar ADB reverse. No hay descubrimiento automático, Wi-Fi Direct nativo ni USB nativo todavía.
- La captura se detiene al desactivar la dirección o cerrar la sesión. En Android también se desconecta al salir de la actividad; no hay servicio en segundo plano todavía.
- No incluye un controlador de micrófono virtual. Para usar el micrófono del teléfono en Discord u otras aplicaciones se necesita un cable de audio virtual independiente instalado por el usuario (seleccionar su entrada de reproducción en Windows y su salida de grabación en la aplicación).
- No está validado todavía en hardware real. Los artefactos de CI son compilaciones de desarrollo, no una versión de producción.

## Compilar
Windows 10/11 con .NET 8 SDK:
```powershell
dotnet build windows/OscumaAudioShare.csproj
dotnet run --project windows/OscumaAudioShare.csproj
```

Android: JDK 17, Gradle 8.9, Android SDK 35. Abrir la carpeta android en Android Studio o ejecutar:
```sh
gradle -p android :app:assembleDebug
```
APK: android/app/build/outputs/apk/debug/app-debug.apk. Min SDK 26 (Android 8.0). CI: builds independientes de Windows y Android en GitHub Actions.

## Probar
1. Seleccionar en Windows el dispositivo de reproducción que se quiere capturar y la salida donde se reproducirá el micrófono remoto. Para ambas direcciones simultáneas, usar salidas distintas (por ejemplo altavoces + cable virtual), para evitar realimentación digital.
2. Pulsar Iniciar. La app muestra IP, puerto y código de emparejamiento de un solo arranque. Permitir el tráfico TCP entrante únicamente en una red privada de confianza.
3. En Android introducir la IP del PC, puerto y código. Conectar. El código contiene un secreto y la huella del certificado; compartirlo solo entre tus dispositivos.
4. Activar en ambos extremos la dirección deseada. Conectar no inicia la captura. Para escuchar el audio del PC en el teléfono sin usar su micrófono, activar solo esa dirección.
5. Alternar cada interruptor y verificar que la otra dirección permanece operativa. Desconectar y comprobar que se libera el micrófono.
6. En pruebas de USB con depuración autorizada, ejecutar adb reverse tcp:49821 tcp:49821 y conectar Android a 127.0.0.1, puerto 49821. Alternativamente usar tethering USB e introducir la IP de esa interfaz de Windows. Son soluciones IP sobre USB, no un protocolo USB nativo.
7. Usar auriculares en Android cuando ambas direcciones estén activas para evitar eco acústico.

Más detalles: [protocolo](docs/protocol.md) y [arquitectura](docs/architecture.md).
