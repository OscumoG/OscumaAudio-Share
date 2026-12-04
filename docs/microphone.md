# Entrada propia de micrófono en Windows

OscumaAudio separa la captura del audio del PC de la publicación de la voz del teléfono. La primera utiliza WASAPI loopback sobre las salidas habituales. La segunda necesita una entrada que otras aplicaciones puedan abrir como micrófono: **OscumaAudio Microphone**.

## Estado de la implementación

La alpha.5 incluye el puente C#, el contrato KS, el código del controlador, su proyecto de preparación/compilación WDK y el instalador. Aún no incluye un paquete firmado de distribución ni una prueba audible del controlador en Windows. El resultado WDK se verifica por separado de las apps; consulta [la evidencia y sus límites](testing.md). Sin ese paquete, la interfaz permite escuchar el PC y usar el monitor opcional; no anuncia una entrada lista para Discord o juegos.

Las nuevas conexiones Wi-Fi Direct y USB mediante ADB cambian el enlace de red, no el recorrido del sonido: el controlador conserva **versión 0.1.0.4 y ABI 1**. La escucha del PC sigue usando WASAPI sin una salida virtual y no requiere instalar esta entrada.

El controlador deriva de SysVAD con un solo endpoint de captura. No registra un endpoint de reproducción, no requiere redirigir la salida predeterminada de Windows y no utiliza un controlador de otro producto. El proyecto y sus modificaciones están bajo MS-PL; véase [el proyecto nativo](../drivers/windows/README.md).

## Camino de la voz

1. Android obtiene PCM mono de 48 kHz/16 bits mediante `AudioRecord`, aplica la ganancia elegida de 0–200 % con saturación PCM16 y lo envía por la conexión TLS ya emparejada.
2. `ServerSession` recibe y encola las muestras. Su trabajador de entrega funciona independientemente de la captura del audio PC y del escritor TLS.
3. `IntegratedMicrophone` abre el filtro KS propio y escribe bloques de como máximo 1920 bytes (20 ms). Recibe el PCM original de la red; el control de volumen del monitor no modifica esas muestras.
4. El controlador guarda PCM en un ring no paginado de 9600 bytes (100 ms de capacidad máxima).
5. Los streams WaveRT de captura leen ese ring. Cada uno tiene su cursor; varias aplicaciones no se quitan muestras entre ellas. Cuando no hay PCM se entrega silencio.

Estos tamaños limitan memoria y acumulación; no son una promesa de latencia audible. La red, los dispositivos y el motor de audio aportan sus propios búferes. La sincronización de relojes y la compensación de deriva siguen pendientes.

## Detección y contrato

La aplicación enumera interfaces KS de categoría audio y compara el identificador de hardware completo `ROOT\OSCUMAAUDIO_MICROPHONE`. Abre únicamente una ruta que vuelva a superar esa comprobación; después valida `GETINFO`. Los filtros de topología de la misma instancia no se aceptan si no responden el contrato.

**Actualizar dispositivos** vuelve a enumerar las salidas y comprueba la entrada propia cuando no hay sesión activa. El inicio del servidor permanece bloqueado durante esa comprobación para que la sesión use un resultado completo.

GUID de propiedades: `f30d5e5b-0c8b-4fd0-a073-e8a4bed47d15`. ABI little endian, versión 1. Los tamaños y campos se definen en `windows/MicrophoneProtocol.cs` y `drivers/windows/src/OscumaMicProtocol.h`.

| Propiedad | ID | Contenido |
|---|---|---|
| GETINFO | 0 | Respuesta de 48 bytes: firma, versión, formato, límites, estado y contadores |
| BEGIN | 1 | Cabecera de 16 bytes con firma, versión y token aleatorio no nulo |
| WRITE | 2 | Cabecera de 24 bytes seguida de 2 a 1920 bytes PCM; longitud par y campo reservado a cero |
| END | 3 | Cabecera de sesión de 16 bytes; invalida las muestras pendientes |

El controlador asocia el token al PID obtenido del IRP de Windows. Una sesión diferente no puede escribir ni terminar una concesión activa. La concesión expira tras tres segundos sin escritura: la próxima lectura entrega silencio y otro productor puede reclamar la entrada. Un propietario detenido puede renovar únicamente si nadie lo ha sustituido. El token no convierte el acceso local en una barrera entre aplicaciones confiables: la interfaz de audio está accesible a aplicaciones locales autenticadas y no incluye todavía un servicio intermediario con autorización por aplicación.

`END` y los cambios de generación invalidan las muestras antiguas. Un cierre abrupto no genera un tono de prueba. El código que toma el spin lock y alimenta WaveRT debe residir en memoria no paginada; la entrega no realiza red, asignaciones ni esperas bloqueantes. Las pruebas del ring se ejecutan sin cargar el kernel.

## Monitor de voz

**Escucharme en el PC** envía una copia a auriculares o altavoces y está apagado inicialmente. No es necesario para que otra aplicación capture la entrada propia. Puede usarse solo, sin el controlador, para probar el transporte de la voz; en ese caso la interfaz lo llama monitorización y no lo presenta como micrófono del sistema.

Su volumen de 0–100 % se ajusta durante la sesión en un recorrido separado. Al 0 % solo se silencia la escucha local: la entrada de Windows sigue recibiendo la voz. La ganancia del micrófono en Android sí afecta a ambos destinos; al 200 % puede recortar los picos. Para cerrar la captura se apaga el interruptor de micrófono. El nivel del monitor se recuerda para la siguiente apertura, pero su activación no se guarda.

En Windows 10, entrada propia y captura del PC pueden compartir el equipo sin exigir dos salidas físicas. La restricción de dispositivos distintos solo se aplica cuando se ha activado un monitor que sería recapturado. En Windows compatible, la captura con exclusión del propio proceso permite evitar ese retorno directo.

## Distribución e instalación

La aplicación buscará `microphone-driver` junto al ejecutable, con `OscumaAudioMicrophone.inf`, `.sys`, `.cat` y `manifest.json`. El manifiesto se genera después de la firma definitiva. [El contrato de paquete y las comprobaciones del instalador](../scripts/windows/README.md) describen su estructura.

El instalador verifica los hashes, la firma y la pertenencia de los archivos al catálogo con las API de confianza de Windows. Después crea o reutiliza únicamente la instancia raíz propia e instala el controlador con SetupAPI. El botón se habilita cuando existe el paquete y solicita elevación al pulsarlo; no intenta instalar durante el arranque ni durante una sesión de audio.

Los artefactos WDK sin firma se guardan por separado para desarrollo. No sirven como paquete distribuible: falta la firma aceptada por Windows y validar instalación, captura, suspensión, reconexión y compatibilidad real. La compilación de la app y la suite TLS no sustituyen esas comprobaciones.

## Referencias

- [Microsoft: WASAPI loopback](https://learn.microsoft.com/en-us/windows/win32/coreaudio/loopback-recording).
- [Microsoft: ejemplos de controladores de audio / SysVAD](https://learn.microsoft.com/en-us/windows-hardware/drivers/samples/audio-driver-samples).
- [Microsoft: política de firma de controladores](https://learn.microsoft.com/en-us/windows-hardware/drivers/install/kernel-mode-code-signing-policy--windows-vista-and-later-).
- [Microsoft: opciones de firma de controladores](https://learn.microsoft.com/en-us/windows-hardware/drivers/dashboard/driver-signing-offerings).
