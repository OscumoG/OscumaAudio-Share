# OscumaAudio Share

**Windows y Android v0.1.0-alpha.13 · interfaz web local · PCM/Opus · audio en ambas direcciones**

**Alpha.13:** el destino del micrófono muestra únicamente entradas de grabación, con los mismos nombres que Windows y tus aplicaciones. Resuelve internamente Steam Streaming Microphone y VB-CABLE base/A/B/C/D; migra el destino anterior cuando encuentra una pareja única. Las entradas sin ruta de inyección reconocida muestran una explicación y mantienen ese canal deshabilitado. [Destinos y compatibilidad](docs/microphone.md) · [Pruebas y límites](docs/testing.md).

**Alpha.12:** escáner Android específico para QR, con pantalla vertical, encuadre cuadrado adaptable y enfoque continuo con alternativa automática. Windows muestra un QR más grande, con margen blanco incluido en la imagen y módulos nítidos. La verificación cruza imágenes reales del panel con el decodificador ZXing y el parser de emparejamiento de Android. [Cómo escanear](docs/connections.md#escanear-el-qr-del-pc) · [Pruebas y límites](docs/testing.md).

**Alpha.11:** recuerda el emparejamiento y los canales elegidos, cierra Windows a la bandeja, mantiene Android en segundo plano y permite cambiar el destino del micrófono con ese canal pausado. La captura recomendada usa una salida WASAPI para evitar mezclar la fuente original y el resultado de TruckAudioSim. Conserva la corrección del escáner QR de alpha.10. [Reanudación y segundo plano](docs/remembered-sessions.md) · [Pruebas](docs/testing.md).

Una interfaz **HTML, CSS y JavaScript compartida**, empaquetada dentro de las dos aplicaciones: panel principal, dispositivos, procesamiento, conexión, perfiles, estadísticas y preferencias. Diseño adaptable, tema oscuro/claro/sistema, cuatro acentos, tamaño de texto y navegación por teclado. El audio y los permisos siguen en el motor nativo C#/Java; no se carga un sitio externo. [Guía de ajustes y uso](docs/settings.md).

![Panel compartido de OscumaAudio Share](docs/images/alpha9-panel-windows.png)

Vista de los archivos reales del panel, renderizados en un navegador de pruebas
sin una sesión de audio. [Vista para teléfono](docs/images/alpha9-panel-android.png).

Escucha el audio del PC en el teléfono mediante captura directa de Windows. Para enviar la voz del teléfono a Discord, juegos y otras aplicaciones, puedes elegir una **entrada virtual compatible ya instalada**. El proyecto también conserva su entrada propia **OscumaAudio Microphone**. Los dos recorridos tienen interruptores independientes y pueden funcionar simultáneamente; conectar no activa la captura.

**Estado de esta alpha:** incorpora código de [Audio Share, de mkckr0](https://github.com/mkckr0/audio-share), fijado en v0.3.4 y adaptado a C# y Java. La captura del dispositivo Windows usa su ciclo WASAPI y negociación de formato; Android incorpora su reproductor con búfer y realce configurables. Se conservan los avisos de autoría y Apache 2.0. [Qué código se reutilizó y cómo se conecta](docs/audio-share-integration.md).

Micrófono y audio del PC pueden funcionar simultáneamente en **PCM u Opus**, con calidad por dirección y procesamiento en la fuente. OAS1 sobre TLS incorpora extensiones negociadas para Opus y RTT; el código ampliado termina en `:T2`. Para un APK anterior utiliza el código compatible de PCM. Los clientes originales de Audio Share usan otro protocolo y no son intercambiables con OscumaAudio Share. El destino de voz puede seguir siendo un cable virtual existente; el controlador propio continúa pendiente de firma de distribución y validación física.

Conserva Wi-Fi Direct nativo y preparación de USB mediante ADB desde la interfaz. Wi-Fi Direct es experimental hasta completar pruebas con adaptadores y teléfonos reales. USB mediante ADB requiere Android Platform-Tools instalado por separado, depuración USB y autorización del teléfono; no es un protocolo USB Accessory nativo. [Pruebas y límites](docs/testing.md).

## Las dos rutas

| Dirección | Implementación | Dispositivos virtuales |
|---|---|---|
| PC → teléfono | WASAPI loopback sobre la salida habitual; reproducción con AudioTrack en Android | No necesita salida virtual ni instalar el controlador del micrófono |
| Teléfono → aplicaciones Windows, dispositivo existente | AudioRecord → TLS → WASAPI → extremo interno resuelto → entrada de grabación seleccionada en ambas aplicaciones | Steam Streaming Microphone o VB-CABLE con ambos extremos disponibles; no requiere el controlador propio |
| Teléfono → aplicaciones Windows, entrada propia | AudioRecord → TLS → puente KS → OscumaAudio Microphone | Una entrada virtual propia; requiere su controlador firmado |
| Escuchar tu voz en el PC | Monitor opcional a auriculares/altavoces | No crea una entrada de micrófono; está apagado por defecto |

El selector del modo existente muestra la entrada de grabación. El motor utiliza su extremo interno de reproducción reconocido para entregar la voz. El audio PC → teléfono sigue capturándose directamente y no necesita una salida virtual. La ruta de entrada propia usa KS sin pasar por reproducción; con su controlador instalado y el monitor apagado, no exige dos salidas físicas para el modo simultáneo.

## Qué incluye

- Panel web local en WebView2 (Windows) y WebView (Android), sin CDN ni servicios externos. Windows conserva una interfaz nativa básica si falta WebView2 Runtime.
- PCM u Opus por fuente: bitrate, complejidad, ancho de banda de audio y bloques de 10/20 ms; motor interno PCM16/48 kHz.
- DSP en vivo: EQ de diez bandas, ganancia, paso alto, puerta, compresor, limitador, AGC y balance/amplitud estéreo en Windows.
- Perfiles equilibrado, voz, juegos y música; JSON validado para importar y exportar preferencias sin secretos ni permisos de captura.
- QR generado localmente en Windows y escáner nativo explícito en Android. El escaneo rellena los datos y deja los canales apagados.
- Selección de entrada/salida/fuente en Android, AEC/NS/AGC del dispositivo y búfer adaptativo basado en vaciados de AudioTrack.
- Captura por aplicación en Windows compatible y grabación local WAV de canales autorizados.
- Estadísticas reales de pico/RMS, RTT, variación de llegada, tráfico y colas. No se presentan como latencia audible ni pérdida de paquetes.
- La X de Windows cierra a la bandeja por defecto; **Salir y desconectar** termina el proceso. Android puede continuar sin ventana, con controles en su notificación. Inicio con Windows, atajos y mantener para hablar opcionales.
- Aplicación Windows x64 en C#/.NET 8, con objetivo Windows 10 2004 (build 19041) o posterior, y APK Android nativo desde Android 8.0 (API 26).
- Destino de voz seleccionable: **Entrada propia OscumaAudio** o **Dispositivo existente**. Este último muestra todas las entradas de grabación activas, con ruta automática para Steam Streaming Microphone y VB-CABLE base/A/B/C/D. Las demás entradas indican si necesitan una integración todavía no disponible.
- Selector de red local/USB compartido, Wi-Fi Direct o USB mediante ADB. Preparar el enlace conserva el audio apagado.
- Controles independientes de micrófono y audio PC, **Activar ambos** y **Pausar todo**.
- Niveles ajustables durante la sesión, restablecimiento al 100 % y preferencias locales para la siguiente apertura.
- Reproducción Android adaptada de Audio Share: búfer de ×1 a ×10 del mínimo del dispositivo y realce de 0 a 30 dB, apagado por defecto. El búfer se aplica al volver a habilitar la recepción; volumen y realce pueden cambiar durante la sesión.
- Captura del endpoint Windows adaptada de Audio Share, con conversión al PCM de OAS1, tratamiento de silencio y liberación de cada paquete WASAPI.
- Captura, entrega de audio, recepción de red y envío de red en trabajadores independientes.
- TLS con certificado fijado por huella SHA-256 e identidad persistente protegida por DPAPI en Windows y Android Keystore en el teléfono; sin cuentas ni servidores externos. El emparejamiento no se exporta en perfiles.
- PCM de 48 kHz y 16 bits: mono hacia Windows y estéreo hacia Android.
- Captura recomendada del dispositivo de reproducción elegido, usando WASAPI como Audio Share. La captura de una aplicación y la captura global de todas las salidas siguen disponibles en Windows compatible.
- Servicio Android en primer plano, notificación para desconectar, continuidad al bloquear la pantalla y reducción de eco opcional si el dispositivo la ofrece.
- Colas acotadas, invalidación de audio pendiente al desactivar una dirección y cierre por pérdida de conexión.
- Puente de micrófono que comprueba identificador, versión y formato del controlador; no reconoce dispositivos ajenos solo por su nombre.

## Empezar con el audio del PC

1. Conecta ambos dispositivos a la misma red. En **Conexión**, elige **Red local**. Este modo también sirve para una red compartida por USB. En **Dispositivos** de Windows, selecciona **Salida de Windows · recomendado** y el dispositivo donde escuchas el resultado de tus aplicaciones; deja apagado el monitor de voz.
2. Pulsa **Iniciar servidor** y, en **Conexión**, abre **Mostrar QR** o copia el código de emparejamiento.
3. En Android, abre **Conexión → Escanear QR** o introduce la dirección del PC, el puerto (49821 por defecto) y el código. Comprueba los datos y pulsa **Conectar al PC**.
4. Activa **Audio del PC** en ambos extremos. No hace falta instalar el micrófono propio ni conceder permiso de micrófono para esta dirección.

Para conectar sin una red compartida o mediante cable, sigue la [guía de conexiones](docs/connections.md). Los controles de audio funcionan igual en las tres rutas.

### Usar un micrófono virtual existente

1. Con tu controlador virtual ya instalado, pulsa **Actualizar dispositivos** en Windows y elige **Dispositivo existente**.
2. En **Entrada de micrófono**, elige **Micrófono (Steam Streaming Microphone)** o **CABLE Output (VB-Audio Virtual Cable)**, por ejemplo. La lista contiene únicamente entradas de grabación y empieza sin destino cuando no hay una selección guardada.
3. En Discord, el juego u otra aplicación, selecciona **la misma entrada**. OscumaAudio resuelve por separado su extremo interno de entrega; mantén la salida habitual de Windows en tus altavoces o auriculares para capturar el audio PC.
4. Conecta Android, activa el micrófono en ambos extremos y autorízalo en el teléfono. Para escuchar también el PC, pulsa **Activar ambos** en las dos aplicaciones.

La selección antigua se migra solo si identifica una pareja inequívoca. Si falta la entrada o su extremo interno, la app informa del problema y no cambia de destino por su cuenta. Los micrófonos físicos, los drivers que solo exponen captura y los buses de Voicemeeter pueden aparecer en la lista, pero esta versión no dispone de una ruta automática para alimentarlos y no permite iniciar el micrófono con ellos. [Guía de destinos y compatibilidad](docs/microphone.md).

### Usar la entrada propia

Cuando esté disponible e instalado el paquete firmado, elige **Entrada propia OscumaAudio**, pulsa **Actualizar dispositivos** y confirma que aparece como compatible. Selecciona **OscumaAudio Microphone** como entrada de Discord o el juego. La ruta propia conserva sus comprobaciones de identidad, contrato y firma.

**Escucharme en el PC** sigue siendo un monitor opcional, apagado inicialmente. Puede servir para probar la llegada de voz sin ninguna entrada virtual; no crea una entrada para otras aplicaciones. Apaga cualquier dirección para dejar funcionando la otra. **Pausar todo** conserva la conexión.

| Micrófono | Audio PC | Resultado |
|---|---|---|
| Apagado | Apagado | Conectado, sin captura ni entrega de audio |
| Activado | Apagado | Teléfono → destino de voz elegido, o monitor si ese es el único destino configurado |
| Apagado | Activado | PC → teléfono; no necesita permiso de micrófono |
| Activado | Activado | Ambas direcciones simultáneas |

Cada dirección se activa únicamente cuando la habilitan ambos extremos. Un interruptor habilitado puede aparecer como «esperando permiso en Windows» si el PC aún no autorizó esa dirección.

Para cerrar la sesión, pulsa **Desconectar** en Android, su notificación, o **Detener y desconectar** en Windows. Home, **Continuar en segundo plano** y quitar la tarea Android de recientes mantienen el servicio activo. Para terminarlo, utiliza **Desconectar** o los controles del sistema de Android. En Windows, la X oculta la ventana y **Salir y desconectar** desde la bandeja cierra el proceso.

### Ajustar niveles y conservar preferencias

Los deslizadores muestran su porcentaje y se pueden ajustar sin desconectar ni reiniciar los dispositivos de audio. Todos comienzan al 100 %; **Restablecer niveles** devuelve los dos controles de esa aplicación al 100 %.

| Aplicación | Control | Rango | Afecta a |
|---|---|---|---|
| Android | Ganancia del micrófono | 0–200 % | La voz enviada a Windows: dispositivo existente o entrada propia y monitor |
| Android | Volumen del audio del PC | 0–100 % | La reproducción del PC en el teléfono |
| Windows | Nivel enviado al teléfono | 0–100 % | El audio capturado del PC que se transmite |
| Windows | Volumen para escucharme en el PC | 0–100 % | Solo el monitor opcional; no modifica la voz entregada al cable ni a la entrada propia |

El **0 % silencia la señal**, pero mantiene la dirección habilitada. Para detener la captura y liberar sus dispositivos, usa el interruptor del micrófono o del audio PC. La ganancia del micrófono al 200 % duplica la amplitud y satura en los límites de PCM16; una voz fuerte puede recortarse y distorsionarse.

Windows y Android recuerdan dispositivos, niveles y preferencias, además del emparejamiento y los canales que dejaste activados. Al reabrir se recupera la última sesión si seguía activa; el audio solo comienza después de autenticar al dispositivo recordado y conservar los permisos necesarios. **Pausar todo** guarda los canales apagados; **Desconectar** también desactiva la reanudación automática. El monitor de voz sigue siendo opcional y no se activa al importar perfiles. [Detalles de almacenamiento y reanudación](docs/remembered-sessions.md).

### Monitorización y eco

El micrófono propio no reproduce tu voz en los altavoces del PC. El modo existente escribe al extremo interno correspondiente a la entrada elegida. Para ambas direcciones, ese destino y el monitor opcional deben ser distintos del dispositivo capturado, salvo que se use la exclusión de OscumaAudio. La interfaz bloquea las combinaciones que recapturarían directamente la voz. El monitor tampoco puede apuntar al mismo destino que el cable, porque entregaría dos copias de la voz.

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

## Instalar la aplicación Windows

Ejecuta **OscumaAudioShare-Setup-x64-v0.1.0-alpha.13.exe**. El asistente está en español, instala la aplicación para tu usuario y crea un acceso en Inicio; el acceso de escritorio es opcional. Por defecto utiliza `%LOCALAPPDATA%\Programs\OscumaAudioShare`. Incluye el runtime de .NET y no necesita instalarlo por separado. El panel web requiere Microsoft Edge WebView2 Runtime; si falta, se abre la interfaz nativa básica con una explicación. El runtime WebView2 no está incluido en este instalador.

Puedes desinstalarla desde las aplicaciones instaladas de Windows o con `Uninstall.exe` dentro de su carpeta. Se conservan tus preferencias y los archivos adicionales que hayas colocado allí. Para reinstalar, cierra primero OscumaAudio y utiliza la misma ubicación; para una instalación nueva, elige una carpeta vacía llamada `OscumaAudioShare`.

Es un instalador de desarrollo **sin firma digital de distribución**. No incluye ni instala controladores de micrófono, ADB o cables virtuales. La opción **Dispositivo existente** utiliza una entrada virtual compatible que ya tengas instalada. Un APK anterior conserva la compatibilidad de transporte mediante el código PCM compatible; Opus y el panel nuevo requieren alpha.9 en ambos dispositivos. También se conserva la distribución portátil ZIP.

La [guía del instalador](installer/windows/README.md) explica su compilación y las comprobaciones en Windows.

## Compilar

### Aplicación Windows

.NET 8 SDK; el proyecto usa `net8.0-windows10.0.19041.0` para acceder a las API WinRT de Wi-Fi Direct. Esta revisión tiene como versión mínima Windows 10 2004 (build 19041):

```powershell
dotnet build windows/OscumaAudioShare.csproj -c Release
dotnet run --project windows/OscumaAudioShare.csproj
dotnet publish windows/OscumaAudioShare.csproj -c Release -r win-x64 --self-contained true -o artifacts/windows
```

La carpeta publicada incluye `OscumaAudioShare.exe`, sus dependencias y los scripts de instalación. Conserva la carpeta completa. No necesita un .NET instalado por separado. Compilar desde Linux es posible; ejecutar WASAPI, la interfaz y el puente KS requiere Windows.

La compilación de la aplicación no instala ni genera por sí sola un controlador. Consulta [los destinos del micrófono](docs/microphone.md), [el proyecto WDK propio](drivers/windows/README.md) y [los requisitos del instalador](scripts/windows/README.md). Los artefactos propios sin firma se mantienen separados de las descargas; los controladores de terceros se obtienen e instalan por separado.

### Android

JDK 17, Gradle 8.9 y Android SDK 35:

```sh
gradle -p android :app:testDebugUnitTest :app:assembleDebug :app:lintDebug --no-daemon
python scripts/check-android-qr-apk.py android/app/build/outputs/apk/debug/app-debug.apk
```

APK de desarrollo: `android/app/build/outputs/apk/debug/app-debug.apk`, versión **alpha.13** (versionCode 13). Incluye el panel local en `assets/ui/` y las licencias en `assets/licenses/`. Usa firma de depuración; no es una distribución para tiendas. Los entornos de desarrollo y los trabajos de CI pueden utilizar certificados distintos: Android solo permite actualizar una instalación con una firma compatible. Si rechaza el APK por ese motivo, exporta los ajustes disponibles antes de desinstalar la versión anterior. `targetSdk` es 34 y `compileSdk` es 35.

### Pruebas y CI

Consulta [las pruebas y sus límites](docs/testing.md). GitHub Actions comprueba el panel compartido con un navegador, construye Windows x64 y el APK de desarrollo y ejecuta las sesiones reales C#/Java con audio sintético, PCM y Opus. El instalador se prueba en Windows antes de publicar su artefacto. Un workflow separado prepara y compila el controlador WDK sin instalarlo ni firmarlo para distribución.

## Recorrido por el código y pendientes

Lee [los ajustes](docs/settings.md), [la calidad/DSP](docs/core-audio-settings.md), [las conexiones](docs/connections.md), [la arquitectura](docs/architecture.md), [el protocolo de red](docs/protocol.md) y [el registro de cambios](CHANGELOG.md).

Pendiente: validar el controlador en Windows y completar su firma/distribución; pruebas audibles y de Wi-Fi Direct/USB en hardware; USB Accessory nativo sin depuración; FLAC, formatos internos de 24/32 bits o 96 kHz, UDP, sincronización de relojes, RNNoise, HRTF, múltiples teléfonos y reconexión/descubrimiento LAN; firma de la distribución Windows y Linux. El controlador mantiene la versión 0.1.0.4 y ABI 1. Las pruebas sintéticas no miden latencia audible ni compatibilidad de dispositivos.

## Licencia

El código original de OscumaAudio Share se distribuye bajo la [licencia MIT](LICENSE), copyright 2026 OscumoG. Los componentes de terceros y el código adaptado mantienen sus licencias, encabezados y atribuciones propios, incluidos Apache-2.0 para las adaptaciones de Audio Share y MS-PL donde corresponda en el controlador. Consulta [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) y los archivos de `docs/licenses/`. La licencia MIT del proyecto se incluye en el instalador Windows y en los créditos del APK.
