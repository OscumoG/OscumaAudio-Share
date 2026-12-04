# OscumaAudio Share

**v0.1.0-alpha.5 · Windows + Android · audio en ambas direcciones**

Escucha el audio del PC en el teléfono mediante captura directa de Windows. Para enviar la voz del teléfono a Discord, juegos y otras aplicaciones, el proyecto incorpora una entrada propia: **OscumaAudio Microphone**. Los dos recorridos tienen interruptores independientes y pueden funcionar simultáneamente; conectar no activa la captura.

**Estado de esta alpha:** las aplicaciones Windows y Android se compilan y el transporte bidireccional tiene pruebas automáticas. El código del micrófono propio, su puente y el instalador están incluidos, pero **todavía no se distribuye un paquete de controlador firmado y validado en hardware**. Sin él, puedes escuchar el PC y probar la monitorización de voz; el teléfono aún no aparecerá como micrófono del sistema. La interfaz muestra esta diferencia y no ofrece instalar un paquete ausente.

Esta revisión incorpora **Wi-Fi Direct nativo y preparación de USB mediante ADB desde la interfaz**. Wi-Fi Direct es experimental hasta completar pruebas con adaptadores y teléfonos reales. USB mediante ADB requiere Android Platform-Tools instalado por separado, depuración USB y autorización del teléfono; no es un protocolo USB Accessory nativo.

## Las dos rutas

| Dirección | Implementación | Dispositivos virtuales |
|---|---|---|
| PC → teléfono | WASAPI loopback sobre la salida habitual; reproducción con AudioTrack en Android | No necesita salida virtual ni instalar el controlador del micrófono |
| Teléfono → aplicaciones Windows | AudioRecord → TLS → puente KS → OscumaAudio Microphone | Una entrada virtual propia; requiere su controlador firmado |
| Escuchar tu voz en el PC | Monitor opcional a auriculares/altavoces | No crea una entrada de micrófono; está apagado por defecto |

La voz no tiene que pasar por una salida de reproducción para llegar a la entrada propia. Por eso, con el controlador instalado y el monitor apagado, el modo simultáneo no exige dos dispositivos de salida, tampoco en Windows 10.

## Qué incluye

- Aplicación Windows x64 en C#/.NET 8, con objetivo Windows 10 2004 (build 19041) o posterior, y APK Android nativo desde Android 8.0 (API 26).
- Selector de red local/USB compartido, Wi-Fi Direct o USB mediante ADB. Preparar el enlace conserva el audio apagado.
- Controles independientes de micrófono y audio PC, **Activar ambos** y **Pausar todo**.
- Niveles ajustables durante la sesión, restablecimiento al 100 % y preferencias locales para la siguiente apertura.
- Captura, entrega de audio, recepción de red y envío de red en trabajadores independientes.
- TLS con certificado fijado por huella SHA-256 y código aleatorio por sesión; sin cuentas ni servidores externos.
- PCM de 48 kHz y 16 bits: mono hacia Windows y estéreo hacia Android.
- Captura de todas las aplicaciones, excluyendo el audio de OscumaAudio, en Windows compatible; captura de un dispositivo seleccionado como alternativa.
- Servicio Android en primer plano, notificación para desconectar, continuidad al bloquear la pantalla y reducción de eco opcional si el dispositivo la ofrece.
- Colas acotadas, invalidación de audio pendiente al desactivar una dirección y cierre por pérdida de conexión.
- Puente de micrófono que comprueba identificador, versión y formato del controlador; no reconoce dispositivos ajenos solo por su nombre.

## Empezar con el audio del PC

1. Conecta ambos dispositivos a la misma red local. En Windows elige **Red local / USB compartido**, deja **Escucharme en el PC** apagado y selecciona la salida que deseas capturar, o la captura de todas las aplicaciones si está disponible.
2. Pulsa **Iniciar servidor** y copia el código de emparejamiento.
3. En Android elige **Red local / IP manual** e introduce la IP del PC que muestra Windows para esa red, el puerto (49821 por defecto) y el código.
4. Conecta Android y activa solo **audio del PC** en ambos extremos. No hace falta instalar el micrófono propio ni conceder permiso de micrófono para esta dirección.

Para conectar sin una red compartida o mediante cable, sigue la [guía de conexiones](docs/connections.md). Los controles de audio funcionan igual en las tres rutas.

### Micrófono y audio al mismo tiempo

Cuando esté disponible e instalado el paquete firmado de OscumaAudio Microphone:

1. Pulsa **Actualizar dispositivos** en Windows y confirma que el micrófono aparece como compatible.
2. En Discord, el juego u otra aplicación, elige **OscumaAudio Microphone** como entrada. Mantén la salida de Windows en tus altavoces o auriculares habituales.
3. Conecta Android como se indica arriba y pulsa **Activar ambos** en Windows y **Activar micrófono + audio del PC** en Android. Autoriza el micrófono cuando Android lo solicite.
4. Apaga cualquier dirección para dejar funcionando la otra. **Pausar todo** conserva la conexión.

Para probar la llegada de voz mientras el controlador no está disponible, activa **Escucharme en el PC** y elige auriculares. La aplicación lo identifica como monitorización; no equivale a un micrófono seleccionable por otras apps.

| Micrófono | Audio PC | Resultado |
|---|---|---|
| Apagado | Apagado | Conectado, sin captura ni entrega de audio |
| Activado | Apagado | Teléfono → entrada de Windows, o monitor si ese es el destino configurado |
| Apagado | Activado | PC → teléfono; no necesita permiso de micrófono |
| Activado | Activado | Ambas direcciones simultáneas |

Cada dirección se activa únicamente cuando la habilitan ambos extremos. Un interruptor habilitado puede aparecer como «esperando permiso en Windows» si el PC aún no autorizó esa dirección.

Para cerrar la sesión, pulsa **Desconectar** en Android, su notificación, o **Detener y desconectar** en Windows. Quitar la tarea Android de aplicaciones recientes también detiene la sesión.

### Ajustar niveles y conservar preferencias

Los deslizadores muestran su porcentaje y se pueden ajustar sin desconectar ni reiniciar los dispositivos de audio. Todos comienzan al 100 %; **Restablecer niveles** devuelve los dos controles de esa aplicación al 100 %.

| Aplicación | Control | Rango | Afecta a |
|---|---|---|---|
| Android | Ganancia del micrófono | 0–200 % | La voz enviada a Windows, incluida su entrada propia y el monitor |
| Android | Volumen del audio del PC | 0–100 % | La reproducción del PC en el teléfono |
| Windows | Nivel enviado al teléfono | 0–100 % | El audio capturado del PC que se transmite |
| Windows | Volumen para escucharme en el PC | 0–100 % | Solo el monitor opcional de voz; no modifica la entrada propia |

El **0 % silencia la señal**, pero mantiene la dirección habilitada. Para detener la captura y liberar sus dispositivos, usa el interruptor del micrófono o del audio PC. La ganancia del micrófono al 200 % duplica la amplitud y satura en los límites de PCM16; una voz fuerte puede recortarse y distorsionarse.

Windows recuerda dispositivos seleccionados, puerto, modo de captura y niveles. Android recuerda dirección, puerto, opción de eco y niveles. No se guardan los interruptores de transmisión, la activación del monitor ni el código de emparejamiento. Abrir una sesión nueva siempre requiere habilitar sus direcciones. Al rotar Android o volver a su pantalla, los controles reflejan la sesión y los niveles actuales del servicio.

### Monitorización y eco

El micrófono propio no reproduce tu voz en los altavoces del PC. **Escucharme en el PC** es una opción separada y empieza apagada. Si activas el monitor y capturas el mismo dispositivo, se requiere la exclusión de OscumaAudio para evitar recapturarlo. La interfaz bloquea esa combinación cuando no es compatible.

La exclusión de proceso requiere Windows build 20348 o posterior (habitual en Windows 11); captura todas las salidas y excluye OscumaAudio y sus procesos hijos. Windows 10 de escritorio 19045 utiliza la captura del dispositivo seleccionado. Ninguno de los dos modos crea una salida virtual.

Usa auriculares en el teléfono para reducir el eco acústico. La exclusión de proceso no elimina el sonido que un altavoz devuelve físicamente al micrófono ni el retorno generado por otras aplicaciones que monitorizan la voz. La reducción de eco de Android depende del fabricante y de la ruta de audio.

## Conexión Wi-Fi y USB

| Ruta | Preparación | Dirección utilizada |
|---|---|---|
| Red local / USB compartido | Misma red Wi-Fi, o **Compartir Internet por USB** activado en Android; introducir la IP manualmente | IP de la interfaz de Windows que comunica con el teléfono |
| Wi-Fi Direct · experimental | **Crear enlace Wi-Fi Direct** en Windows; **Buscar PCs cercanos** y **Enlazar PC** en Android; confirmar el teléfono en Windows | IPv4 real del grupo, obtenida automáticamente; Windows actúa como propietario del grupo |
| USB mediante ADB | **Detectar ADB instalado** o **Seleccionar adb.exe**, **Buscar teléfonos USB** y **Preparar USB** en Windows | Android conecta a `127.0.0.1`; ADB lo dirige al servidor Windows, también limitado a loopback |

El código de emparejamiento, TLS y los permisos independientes de micrófono y audio PC se mantienen en todas las rutas. En Wi-Fi Direct el servidor escucha solo en la IP local del grupo; en USB mediante ADB, solo en `127.0.0.1`. El modo red local escucha en las interfaces IPv4 del PC: permite la aplicación en el cortafuegos únicamente para la red que vas a usar.

La [guía de conexiones](docs/connections.md) explica los permisos, el cierre de enlaces y la conservación de mapeos ADB existentes. La app no incluye `adb.exe` ni modifica grupos Wi-Fi Direct ajenos.

## Compilar

### Aplicación Windows

.NET 8 SDK; el proyecto usa `net8.0-windows10.0.19041.0` para acceder a las API WinRT de Wi-Fi Direct. Esta revisión tiene como versión mínima Windows 10 2004 (build 19041):

```powershell
dotnet build windows/OscumaAudioShare.csproj -c Release
dotnet run --project windows/OscumaAudioShare.csproj
dotnet publish windows/OscumaAudioShare.csproj -c Release -r win-x64 --self-contained true -o artifacts/windows
```

La carpeta publicada incluye `OscumaAudioShare.exe`, sus dependencias y los scripts de instalación. Conserva la carpeta completa. No necesita un .NET instalado por separado. Compilar desde Linux es posible; ejecutar WASAPI, la interfaz y el puente KS requiere Windows.

La compilación de la aplicación no instala ni genera por sí sola el controlador. Consulta [el micrófono propio](docs/microphone.md), [su proyecto WDK](drivers/windows/README.md) y [los requisitos del instalador](scripts/windows/README.md). Los artefactos de controlador sin firma se mantienen separados de las descargas de la aplicación.

### Android

JDK 17, Gradle 8.9 y Android SDK 35:

```sh
gradle -p android :app:assembleDebug :app:lintDebug --no-daemon
```

APK de desarrollo: `android/app/build/outputs/apk/debug/app-debug.apk`. Usa firma de depuración; no es una distribución para tiendas. `targetSdk` es 34 y `compileSdk` es 35.

### Pruebas y CI

Consulta [las pruebas y sus límites](docs/testing.md). GitHub Actions construye Windows x64 y el APK de desarrollo y ejecuta las sesiones reales C#/Java con audio sintético. Un workflow separado prepara y compila el controlador WDK sin instalarlo ni firmarlo para distribución.

## Recorrido por el código y pendientes

Lee [las conexiones](docs/connections.md), [la arquitectura](docs/architecture.md), [el protocolo de red](docs/protocol.md) y [el registro de cambios](CHANGELOG.md).

Pendiente: validar el controlador en Windows y completar su firma/distribución; pruebas audibles y de Wi-Fi Direct/USB en hardware; USB Accessory nativo sin depuración; Opus, sincronización de relojes y DSP avanzado; perfiles/configuración extensa; instalador final y Linux. El controlador mantiene la versión 0.1.0.4 y ABI 1. Las pruebas sintéticas no miden latencia audible ni compatibilidad de dispositivos.
