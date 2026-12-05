# Ajustes e interfaz — alpha.13

La interfaz HTML/CSS/JavaScript se empaqueta dentro del EXE y el APK. Windows la
muestra con WebView2 y Android con su WebView. El motor de audio sigue siendo
nativo: la página envía órdenes validadas a C# o Java, sin capturar audio en el
navegador ni cargar un sitio externo. No necesita Internet, CDN, fuentes remotas
ni una cuenta. Los mismos archivos de `ui/` se adaptan a una ventana de escritorio
o a la pantalla del teléfono.

## Panel y navegación

| Sección | Contenido |
| --- | --- |
| Panel principal | Estado, interruptores independientes, activar ambos, pausa, niveles, estadísticas y accesos a perfiles |
| Dispositivos | PCM/Opus, calidad de la fuente, rutas, niveles, reproducción, efectos del teléfono y grabación |
| Procesamiento | Ecualizador, ganancia, paso alto, puerta, compresor, limitador, AGC y ajustes estéreo |
| Conexión | Red local, Wi-Fi Direct, USB, puerto, emparejamiento y QR |
| Perfiles | Equilibrado, voz, juegos, música; exportación/importación de preferencias |
| Estadísticas | Pico/RMS, RTT, variación de llegada, caudales, colas, descartes y vaciados de AudioTrack |
| Preferencias | Tema, acento, densidad, texto, movimiento, inactividad, bandeja e inicio/atajos de Windows |

En el teléfono, Perfiles también se abre desde el panel principal. La barra de
navegación permanece en el borde inferior. Los controles tienen etiquetas de
accesibilidad, foco visible y manejo por teclado; la interfaz respeta la
preferencia del sistema para reducir movimiento.

## Audio simultáneo y cambios en vivo

Cada dirección necesita autorización local y del otro dispositivo. Un primer
emparejamiento comienza con los canales apagados. Una sesión recordada recupera
los canales que dejaste activos después de autenticar al mismo dispositivo.
Escanear un QR, elegir un perfil, importar un archivo o navegar no concede
autorizaciones nuevas. **Pausar todo** elimina las dos autorizaciones locales. Un volumen de
0 % solo entrega silencio: para cerrar el micrófono, apaga su interruptor.

El DSP se aplica en la fuente: el teléfono procesa su micrófono y Windows
procesa el audio del PC. Por eso los controles editables de procesamiento son
distintos en cada dispositivo. El receptor no repite los mismos efectos.

Los niveles y el DSP cambian durante la sesión. La calidad de la fuente se
selecciona antes de activarla y permanece fija hasta apagarla. Para cambiar
dispositivos, fuente de micrófono o efectos del sistema, pausa la dirección
indicada. En Windows puedes cambiar el destino y monitor con el micrófono
pausado, o cambiar la captura con el audio del PC pausado; la otra dirección
puede seguir activa. Cambiar puerto o tipo de conexión requiere detener el servidor.
La aplicación comunica el requisito y conserva el ajuste anterior si el cambio
no es válido.

## Entrada de micrófono en Windows

En **Dispositivos → Destino del micrófono → Dispositivo existente**, el selector
**Entrada de micrófono** muestra solamente entradas de grabación activas, con los
nombres reales de Windows. Elige la misma entrada que usarás en Discord, en el
juego o en la aplicación de llamadas. Por ejemplo, **Micrófono (Steam Streaming
Microphone)** o **CABLE Output (VB-Audio Virtual Cable)**.

La aplicación resuelve internamente cómo entregar audio a Steam Streaming
Microphone o VB-CABLE base/A/B/C/D. No necesitas elegir una salida en esa sección.
Los micrófonos físicos, los drivers que solo exponen captura y los buses de
Voicemeeter también pueden aparecer, pero esta revisión no tiene una ruta de
inyección automática para ellos: muestra la explicación y mantiene el canal de
micrófono deshabilitado. La lista no sustituye un destino ausente por otro.

Al actualizar, una selección antigua se conserva como entrada únicamente si se
encuentra una pareja reconocida y única. La captura del audio del PC y
**Escúchate en el PC** conservan sus selectores de salidas independientes.
[Destinos, migración y compatibilidad](microphone.md).

## Calidad y sonido

El motor utiliza PCM16 a 48 kHz, mono para voz y estéreo para el PC. Cada dirección
puede enviarse como PCM sin compresión u Opus. Opus ofrece bitrate objetivo,
complejidad, ancho de banda de audio y bloques de 10/20 ms. La calidad seleccionada
y la que utiliza la sesión se distinguen en el panel. Los límites concretos,
el orden de DSP y las extensiones del protocolo están en
[calidad, procesamiento y estadísticas](core-audio-settings.md).

El ecualizador ofrece diez bandas con ±12 dB. También hay ganancia previa,
paso alto, puerta de ruido, compresor, limitador y ganancia automática. Windows
añade balance y amplitud estéreo. Estos controles no sustituyen la ganancia
general del micrófono, el volumen del teléfono o el nivel del monitor.

Android permite seleccionar entrada, salida y fuente de captura; los efectos
de eco, ruido y AGC se muestran según lo que ofrece el teléfono. Si no puede
abrirse la ruta solicitada, se comunica el problema. La aplicación no afirma
que un dispositivo se esté usando cuando Android ha redirigido el audio.

El búfer Android tiene un multiplicador de 1 a 10. El modo adaptativo aumenta
su tamaño dentro del margen reservado cuando AudioTrack registra vaciados;
no es un transporte UDP ni una corrección de deriva entre relojes. El realce
de reproducción ofrece 0–30 dB y puede provocar saturación a valores altos.

## Perfiles y archivos de ajustes

- **Equilibrado:** base neutral, PCM y procesamiento apagado.
- **Voz:** procesamiento y calidad orientados a conversación.
- **Juegos:** perfil con bloques Opus de 10 ms y dinámica moderada.
- **Música:** PCM y procesamiento neutral como punto de partida.

Los perfiles se aplican al dispositivo actual. Puedes modificarlos después;
el panel identifica la configuración personalizada. No alteran la autorización
para transmitir ni instalan componentes.

La exportación usa JSON con aplicación, versión de esquema y ajustes. Windows
abre su selector de archivos y Android el selector del sistema. También se
puede ver o pegar JSON desde el panel. La importación valida nombres, tipos,
rangos y tamaño antes de aplicar cambios. Omite campos exclusivos de la otra
plataforma; rechaza secretos y permisos de captura. El arranque automático y
los atajos globales requieren su propia activación local.

## Conexión y QR

Windows muestra direcciones del enlace seleccionado, puerto y el código de
su identidad guardada. Restablecer el emparejamiento crea una identidad nueva. El QR contiene esos datos mediante el esquema `oscumaaudio://pair`,
incluido el modo de conexión; se genera localmente. Android abre la cámara solo
al elegir **Escanear QR**. Escanear rellena el formulario, sin conectar, cambiar
permisos ni iniciar el micrófono.

Los códigos ampliados terminan en `:T2` y permiten negociar Opus y telemetría.
Para clientes anteriores se puede consultar el código compatible de PCM.
La identidad del certificado sigue fijada por su huella SHA-256 y la conexión
sigue cifrada con TLS. El código no aparece en perfiles ni registros de pruebas.

Wi-Fi Direct y USB mantienen sus asistentes. En Windows, el túnel ADB escucha
solo en localhost; el usuario selecciona una instalación de Platform-Tools.
En Android, la red USB compartida sigue siendo otra opción. Consulta
[conexiones](connections.md) para los requisitos de cada modalidad.

## Captura por aplicación y grabación

Windows recomienda una salida concreta mediante WASAPI. Con TruckAudioSim
elige la misma salida física que su opción Headphones/output, para compartir
el resultado procesado. El modo avanzado de todas las salidas puede sumar
la fuente original que entra a TruckAudioSim y su reproducción procesada.
También se puede elegir una aplicación compatible. La captura por proceso requiere Windows con la API de
process loopback (build 20348 o posterior). Incluye el árbol del proceso elegido,
identifica su PID y hora de creación y se detiene si el proceso termina. La
selección del proceso es de sesión; no se guarda un PID para reutilizarlo después.

La grabación WAV es local y explícita. Windows permite voz, audio del PC o ambos
en archivos separados. Android permite grabar una dirección y exportarla con
el selector de archivos. Solo se graban muestras de canales autorizados. El
trabajador de disco tiene una cola limitada; un error o sobrecarga detiene la
grabación sin detener la transmisión. Las pausas no añaden silencio a los WAV.

## Personalización y comodidad

Hay tema oscuro, claro o del sistema; acentos morado, azul, menta y rosa;
densidad cómoda/compacta; texto entre 85 y 125 % y reducción de animaciones.
La desconexión por inactividad cuenta el tiempo con ambos canales apagados.
El valor 0 la desactiva.

En Windows la X cierra a la bandeja por defecto; **Salir y desconectar** en
el icono termina el proceso. Minimizar a la bandeja se configura por separado.
Al abrir Windows puede recuperarse una sesión recordada, con sus canales
elegidos y después de autenticar al teléfono. Android puede mantenerse en
segundo plano sin ventana, con pausa y desconexión en la notificación. Consulta
[emparejamiento y reanudación](remembered-sessions.md). Los atajos opcionales son
Ctrl+Alt+M para micrófono, Ctrl+Alt+A para audio del PC y Ctrl+Alt+P para pausar.
Mantener Ctrl+Alt+Espacio sirve para hablar si habilitas esa opción. Si un atajo
ya está ocupado, se informa y no se presenta como registrado. La desinstalación
retira el inicio automático únicamente cuando apunta a esa instalación.

## Alcance actual

La alpha.9 incorpora un conjunto funcional amplio de los ajustes propuestos.
La transmisión FLAC, PCM de 24/32 bits o 96 kHz, selección de frecuencia interna,
UDP, recuperación de datagramas, RNNoise, HRTF, mezcla de varios teléfonos,
descubrimiento LAN automático y reconexión persistente con dispositivos de
confianza aún requieren sus propias implementaciones y pruebas. No aparecen
como opciones funcionales. Tampoco se ha medido la latencia audible ni la
compatibilidad física de todos los teléfonos, cables y controladores.

Windows necesita Microsoft Edge WebView2 Runtime para el panel web. Si falta,
la aplicación conserva la interfaz nativa básica y muestra la causa. El SDK
incluido no es un instalador del runtime. Android necesita Android System
WebView actualizado; si no está disponible o es demasiado antiguo, la app
explica cómo actualizarlo desde una pantalla nativa. El desarrollo para Linux y la firma
de distribución del controlador propio permanecen pendientes.
