# Cambios

## 0.1.0-alpha.13 · Destinos de micrófono en Windows

- **Destino del micrófono** muestra únicamente entradas de grabación de Windows, con sus nombres reales. Altavoces y salidas digitales ya no se ofrecen como micrófonos.
- La entrada elegida se conserva por separado de la ruta interna que recibe la voz. Steam Streaming Microphone y VB-CABLE base/A/B/C/D se enlazan cuando sus dos extremos están activos y la asociación es inequívoca; un micrófono físico o una entrada sin ruta compatible muestra el motivo y no habilita el envío de voz.
- Las selecciones antiguas de Steam/VB-CABLE se recuperan como la entrada correspondiente. Una entrada guardada que falte nunca se reemplaza por otra; borrar la selección no vuelve a elegir su salida anterior.
- Revalidación de la entrada y su pareja al abrir la entrega de audio, conservación de los bloqueos por canal y de las comprobaciones de retorno/monitor duplicado.
- Regresiones del selector web y nativo: IDs de captura separados, nombres localizados o renombrados, cables independientes, destinos ausentes/ambiguos y perfiles. Android reconoce el nuevo campo de Windows al importar perfiles; el protocolo de audio sigue siendo compatible.
- Se corrige la versión visible del panel Windows, que todavía mostraba alpha.11 en la compilación alpha.12.

## 0.1.0-alpha.12 · Windows y Android

- Escáner Android propio para QR: pantalla vertical, área de lectura cuadrada que se adapta al espacio disponible, guía sin la línea del visor de barras y enfoque continuo con alternativa automática según la cámara. Se mantiene la gestión de permisos y liberación de cámara de JourneyApps.
- QR del PC más grande, con margen blanco dentro del SVG y escala que conserva módulos nítidos. El tamaño se adapta a la ventana sin deformar el símbolo.
- Prueba de lectura de imágenes: el navegador genera capturas reales del QR para las tres rutas; ZXing decodifica sus píxeles y el parser Android verifica los datos. Se comprueban también el encuadre y el ciclo de vida de la actividad nativa. No sustituye una prueba de cámara y pantalla físicas.
- Se conservan el emparejamiento, los canales recordados y la licencia MIT de alpha.11. El formato de emparejamiento y el protocolo de audio siguen siendo compatibles.

## 0.1.0-alpha.11 · Windows y Android

- Licencia MIT para el código original del proyecto, incluida en ambas aplicaciones; se conservan las licencias y atribuciones de terceros.

- Emparejamiento persistente: identidad TLS/código estable en Windows protegido por DPAPI; PC autenticado y canales elegidos cifrados con Android Keystore en Android. Reabrir puede recuperar una sesión activa; pausar y desconectar explícitamente se respetan. Los perfiles exportables no contienen credenciales ni permisos de audio.
- Windows: la X y Alt+F4 cierran a la bandeja por defecto. El menú **Salir y desconectar** realiza el cierre completo; el apagado de Windows sigue funcionando. El instalador explica cómo cerrar una app que está en la bandeja.
- Android: **Continuar en segundo plano**, Home y quitar la tarea de recientes mantienen el servicio activo y su notificación de pausa/desconexión. No se resucita automáticamente un servicio detenido por Android.
- Destino del micrófono editable con el micrófono pausado, aunque el audio del PC continúe. La captura también puede cambiar con su canal pausado. Backend y controles aplican la misma ruta validada; no se limita el arreglo a habilitar el selector.
- Captura recomendada por una salida WASAPI, como Audio Share. Migración local única desde la captura global anterior, con aviso visible, para evitar agregar la fuente original y el resultado de TruckAudioSim. El modo global sigue disponible como opción avanzada.
- Protección contra aperturas, callbacks de error y tramas de generaciones anteriores al pausar/cambiar de dispositivo; la otra dirección conserva su transporte.
- Pruebas nuevas de almacenamiento cifrado, reanudación, permisos y segundo plano, migración de captura, selector por canal y sesiones TLS reales con cambios de ruta durante aperturas retrasadas. Se mantienen las regresiones del escáner QR de alpha.10.

## 0.1.0-alpha.10 · Android

- Corrige el cierre al abrir **Escanear QR**: el APK alpha.9 omitía las clases AndroidX que JourneyApps necesita para comprobar y pedir permiso de cámara. Se declaran explícitamente las dependencias de ejecución que faltan en el POM publicado de JourneyApps 4.3.0.
- Comprobación del DEX del APK distribuido: exige definiciones reales de las clases de permisos y de integración del escáner; las dependencias de las pruebas no pueden ocultar un APK incompleto.
- Pruebas de la actividad nativa del escáner con Robolectric, además de las comprobaciones del formulario y del contenido QR existentes.
- Android pasa a versionCode 10. Compatible con Windows alpha.9; el protocolo y los controles de audio conservan su comportamiento.

## 0.1.0-alpha.9

- Panel compartido HTML/CSS/JavaScript, empaquetado para Windows/WebView2 y Android/WebView, con navegación, tarjetas, medidores, tema claro/oscuro/sistema, cuatro acentos, densidad y escala de texto. Sin dependencias remotas de interfaz; fallback nativo básico en Windows si falta WebView2 Runtime.
- Puentes nativos con origen local fijo, navegación/red externa bloqueadas y órdenes/ajustes validados. Perfiles y preferencias no autorizan captura.
- DSP en la fuente: EQ de diez bandas, ganancia, paso alto, puerta, compresor, limitador y AGC; balance/amplitud de la señal estéreo Windows.
- Opus real mediante Concentus, negociado sobre OAS1/TLS: bitrate 16–300 kb/s en voz y 16–510 en escritorio, complejidad 0–10, límites de banda 4/6/8/12/20 kHz y bloques 10/20 ms. PCM sigue disponible; el motor interno conserva PCM16/48 kHz.
- Códigos `:T2` para Opus/telemetría y código compatible de PCM. RTT medido mediante ping/pong, pico/RMS, tráfico, variación de llegada, colas y descartes locales con unidades explícitas.
- Entrada/salida/fuente Android, efectos del dispositivo AEC/NS/AGC, búfer adaptativo basado en vaciados reales, notificación de pausa y cierre por inactividad.
- Captura Windows por aplicación compatible, con verificación de identidad/vida del proceso. La selección de proceso es de sesión.
- Perfiles equilibrado, voz, juegos y música; JSON validado y selectores de archivos nativos; QR local y escáner Android que solo rellena datos.
- Grabación WAV local y explícita, con colas limitadas, aislamiento de errores y conservación de encabezados/PCM; Windows puede guardar ambas direcciones en archivos separados.
- Bandeja, inicio con Windows, atajos y mantener para hablar opcionales. El desinstalador solo retira el inicio automático que pertenece a su instalación.
- Se corrigen los fallos de compilación/lint de alpha.8: colisión `InterfaceStyle.Label` y atributo Android exclusivo de API 27.
- Revisión de cierre y permisos: se invalidan autorizaciones Android tardías al pausar/desconectar, las grabaciones terminan antes de cerrar, los dispositivos ausentes no conservan una selección ajena y mantener para hablar se aplica también en la interfaz nativa.
- El formulario conserva el puerto guardado y los datos editados; USB mediante ADB muestra su dirección de loopback. RTT y medidores caducan cuando dejan de recibir muestras válidas.
- Nuevas pruebas de DSP/Opus, intercambio real C#/Java, negociación/privacidad, puentes, QR, preferencias, WAV, captura por proceso y navegador en tamaños de escritorio/teléfono. Las pruebas acústicas y de hardware siguen pendientes.

[Guía de ajustes](docs/settings.md) · [Motor, calidad y límites](docs/core-audio-settings.md) · [Verificación](docs/testing.md).

## 0.1.0-alpha.8

- Windows y Android: interfaz oscura con acentos morados, navegación Conexión / Audio / Ajustes, secciones agrupadas y estado de sesión persistente.
- Windows: cabecera con inicio/detención, controles de dispositivos y opciones de monitor agrupados, redimensionado de tarjetas, controles y etiquetas; conserva los eventos y reglas existentes de audio.
- Android: páginas desplazables, navegación persistente al recrear la actividad, estado consultable, controles de micrófono y escucha agrupados, y botón Pausar todo que usa el permiso de transmisión existente.
- Los motores de audio, TLS, OAS1, transporte y controlador no cambian. La compatibilidad de instalación Android depende de usar el certificado del APK previo; versionCode 8.
- Pendiente: verificar visualmente la interfaz en Windows y teléfonos reales, incluidos DPI y tamaños de fuente.

## 0.1.0-alpha.7

- Integra código de Audio Share de mkckr0, revisión `342751fe675367483170b002ec6054e243966dc0` / v0.3.4, adaptado de C++ a C# y de Kotlin a Java. Se conservan autoría, licencia Apache 2.0, avisos de modificación y trazabilidad de los archivos originales.
- Captura de endpoint Windows mediante una adaptación del ciclo WASAPI y negociación de formato de Audio Share. Convierte el PCM nativo al formato estéreo 48 kHz / 16 bits de OAS1, drena paquetes, trata silencio y libera recursos ante cancelación o error. La captura con exclusión del propio proceso conserva su implementación.
- Reproducción Android adaptada de `AudioPlayer.kt`: búfer de ×1 a ×10 del mínimo del dispositivo, volumen y realce `LoudnessEnhancer` de 0 a 3000 mB (0–30 dB). El realce comienza apagado; la ausencia de ese efecto conserva la reproducción normal.
- Ajustes Android persistidos y validados. El búfer se aplica al volver a activar la recepción, sin cambiar el micrófono; volumen y realce se aplican desde el trabajador de reproducción durante la sesión.
- TLS, emparejamiento, micrófono y audio PC simultáneos, destinos de voz existentes, Wi-Fi Direct y USB mantienen sus contratos. No se adopta el protocolo de red de Audio Share; sus clientes originales no son intercambiables con esta app.
- Licencias y atribución incluidas en Windows y en los assets del APK; el instalador exige los avisos y la CI compara los assets Android con los archivos canónicos.
- Windows y Android pasan a **alpha.7**. La compatibilidad básica OAS1 con el APK alpha.5 se mantiene, pero los controles nuevos requieren el APK actualizado.

**Validación:** [suite y límites](docs/testing.md). Las pruebas de PCM y efectos simulados no sustituyen la validación de WASAPI, AudioTrack o efectos OEM en hardware. El controlador de micrófono no cambia (0.1.0.4 / ABI 1).


## 0.1.0-alpha.6 · Windows

- Instalador `.exe` por usuario, en español, con accesos directos y desinstalación. Conserva ajustes y archivos adicionales; incluye .NET y no instala controladores. La compilación automatizada prueba instalación, reinstalación y retirada en Windows. Distribución de desarrollo sin firma digital.
- Alternativa temporal **Dispositivo existente (cable / mezclador virtual)** para entregar la voz del teléfono mediante WASAPI a un dispositivo de reproducción instalado. Otras aplicaciones seleccionan el extremo de grabación correspondiente, por ejemplo CABLE Input en OscumaAudio y CABLE Output en Discord.
- Selector de todas las salidas activas, sin filtros por fabricante o nombre. Empieza sin destino seleccionado; un dispositivo ausente no se reemplaza por los altavoces predeterminados. Se recuerdan el modo y el identificador, manteniendo apagados los permisos de audio al abrir una sesión nueva.
- Ruta existente independiente del controlador KS propio. Elegirla no abre la entrada propia ni utiliza el monitor como destino alternativo si falta el dispositivo elegido.
- Monitor opcional y nivel independiente: la voz entregada al cable conserva las muestras originales de la red. Se rechaza un monitor que apunte al mismo destino y se bloquea el modo simultáneo que recapturaría el cable o el monitor, salvo exclusión del proceso para ese retorno directo.
- Pruebas sintéticas de selección exclusiva, ausencia de fallback, conservación de PCM, cambios de nivel del monitor, liberación de destinos y fallos de apertura. El audio PC sigue capturándose directamente sin requerir una salida virtual.
- Android y OAS1 no cambian. La aplicación Windows alpha.6 utiliza el **APK alpha.5** compatible; esta entrega no necesita un APK nuevo.

**Estado de validación:** [pruebas y evidencia por revisión](docs/testing.md). La compatibilidad audible con cables/mezcladores reales sigue pendiente. Un endpoint exclusivamente de captura necesita un mecanismo de alimentación específico; no se promete inyección genérica en todos los drivers. La entrada propia mantiene versión 0.1.0.4, ABI 1 y los requisitos de firma e instalación existentes.

## 0.1.0-alpha.5

- Selector de conexión en Windows y Android: red local/USB compartido, Wi-Fi Direct y USB mediante ADB. Las dos direcciones de audio conservan sus interruptores, niveles y funcionamiento simultáneo.
- Wi-Fi Direct nativo: Windows crea el grupo como propietario; Android descubre equipos e inicia el emparejamiento PBC. Windows solicita confirmación del teléfono antes de aceptarlo. Se usan las direcciones IPv4 reales del grupo, sin una IP fija ni introducción manual en Android.
- El servidor escucha en la IP local del grupo para Wi-Fi Direct y en `127.0.0.1` para USB mediante ADB. El modo red local conserva la escucha en las interfaces IPv4 del PC. Preparar el enlace no abre dispositivos de audio ni sustituye el código de emparejamiento TLS.
- USB asistido desde Windows: detección o selección de `adb.exe`, búsqueda de teléfonos autorizados, preparación y retirada del túnel para el puerto seleccionado. Android usa loopback automáticamente. Android Platform-Tools no se incluye; se necesitan depuración USB y autorización del teléfono.
- Los mapeos ADB preexistentes compatibles se reutilizan sin adquirir su propiedad; los incompatibles no se sobrescriben. La retirada de uno creado por la app comprueba dispositivo, transporte y destino. ADB no ofrece retirada condicional atómica; un cierre con tiempo límite puede dejar pendiente un mapeo sin servidor de audio activo.
- Cierre y cancelación de solicitudes Wi-Fi Direct, descarte de callbacks antiguos y liberación de recursos propios. Android conserva la negociación y el grupo mediante un servicio en primer plano al pulsar **Enlazar PC**, incluso antes de conectar el audio; su notificación permite desconectar. La pérdida del enlace detiene la sesión.
- Pruebas de selección de dirección, generaciones y propiedad del grupo Android; pruebas de preparación/retirada ADB con ejecutor simulado; sesión TLS real C#/Java con comprobación de escucha limitada a loopback.
- Objetivo Windows actualizado a `net8.0-windows10.0.19041.0` para las proyecciones WinRT. [Nueva guía de conexiones](docs/connections.md) con las rutas y los controles de ambas aplicaciones.

**Estado de validación:** código compilado y pruebas locales de transporte y helpers completadas; Wi-Fi Direct sigue **experimental hasta su validación en hardware**. USB mediante ADB no es USB Accessory nativo. El audio del PC sigue sin necesitar una salida virtual. El controlador del micrófono no cambia: versión 0.1.0.4, ABI 1, firma de distribución y pruebas en Windows pendientes. [Detalle de pruebas y CI](docs/testing.md).

## 0.1.0-alpha.4

- Android: ganancia del micrófono de 0 a 200 % y volumen del audio PC de 0 a 100 %, con porcentajes visibles, cambios en vivo y restablecimiento al 100 %.
- Windows: nivel de envío del PC y volumen del monitor independientes, de 0 a 100 %. El monitor conserva intactas las muestras entregadas al micrófono propio.
- Preferencias locales de niveles, dispositivos, puerto y modo de captura en Windows; niveles Android conservados al salir o recrear la pantalla. No se restauran autorizaciones de transmisión, activación del monitor ni códigos de emparejamiento.
- PCM16 con saturación al amplificar, validación de rangos y rechazo de ajustes dañados. Un nivel del 0 % silencia la señal; apagar la dirección sigue siendo la acción que libera la captura.
- **Actualizar dispositivos** renueva las salidas disponibles y la detección del micrófono, conservando la selección cuando sigue disponible.
- Pruebas Java/C# de niveles en vivo, independencia del monitor y persistencia, añadidas a la suite de sesiones TLS bidireccionales reales con dispositivos sintéticos.
- Ajustes de compilación WDK y ciclo de vida del stream nativo: comprobación de asignaciones DMA incompletas y fallos de mapeo, y drenaje de callbacks antes de liberar recursos. Harness de los cuerpos preparados con API sustituidas y sanitizadores; la compilación WDK y la validación en hardware se verifican por separado.
- Primer paquete x64 del controlador generado con WDK en Windows, con InfVerif e Inf2Cat aprobados y hashes del manifiesto verificados. Es un paquete de desarrollo sin firma de distribución.

**Estado de validación:** [detalle de pruebas y CI](docs/testing.md). Se mantiene pendiente el paquete de controlador firmado y validado en Windows.

## 0.1.0-alpha.3

- Audio PC → Android independiente de cualquier destino de micrófono, mediante captura WASAPI directa y sin salida virtual.
- Entrada propia OscumaAudio Microphone: código de controlador PortCls/WaveRT derivado de SysVAD, limitado a captura, con ring PCM acotado, silencio por falta de audio y cursores independientes por cliente.
- Puente Windows con detección por identificador de hardware y contrato KS versionado, exclusión de productores mediante token/PID y cierre explícito de la entrada.
- Monitor de voz separado, opcional y apagado por defecto. El modo simultáneo con entrada propia no exige dos salidas físicas en Windows 10 cuando el monitor está apagado.
- Interfaz con detección del micrófono, estado de disponibilidad y acceso al instalador solo cuando existe el paquete requerido.
- Instalador para un futuro paquete firmado: valida hashes, pertenencia al catálogo e identidad, crea la instancia raíz y comunica errores o reinicio pendiente.
- Proyecto y workflow WDK separados de la aplicación, con fuentes upstream fijadas; artefactos del controlador sin firma separados de los paquetes de las apps.
- Pruebas de rutas, ABI del micrófono, ring nativo e integridad del paquete del instalador; se conserva la suite de sesiones TLS C#/Java.

**Límite de esta entrega:** aún no incluye un controlador firmado y probado en hardware. El código de la entrada y su puente no se presentan como un micrófono ya instalable. Las apps conservan escucha PC → Android y monitorización explícita de la voz.

## 0.1.0-alpha.2

- Micrófono y audio del PC simultáneos con controles independientes y botón para activar ambos.
- Separación de captura, reproducción y red para que una escritura bloqueada no retenga el audio de la otra dirección ni su apagado.
- Generaciones por dirección para descartar colas de una activación anterior, señales de vida y tiempos límite de red.
- Captura Windows con exclusión del propio proceso en sistemas compatibles, para permitir compartir una salida sin retorno digital directo.
- Android: servicio en primer plano, sesión durante bloqueo/cambio de app, notificación para desconectar y reducción de eco opcional.
- Interfaces de audio inyectables y pruebas de interoperabilidad entre las sesiones C# y Java.
- Corrección del paso de instalación del SDK Android en CI.

## 0.1.0-alpha.1

Primera base Windows/Android: interfaz, WASAPI, AudioRecord/AudioTrack, TLS con emparejamiento y protocolo PCM OAS1. La sesión Android terminaba al salir de la Activity.
