# Destinos de la voz en Windows

OscumaAudio separa la captura del audio del PC de la publicación de la voz del teléfono. La primera utiliza WASAPI loopback sobre la salida elegida. Para la segunda puedes elegir **Dispositivo existente** o **Entrada propia OscumaAudio**. Desde Windows alpha.13, **Entrada de micrófono** muestra únicamente las entradas de grabación activas de Windows, con sus nombres reales. La selección cambia el destino Windows de las muestras recibidas; conserva el protocolo de red existente.

## Usar un dispositivo existente

Selecciona la entrada que también usarás en Discord, en el juego o en la aplicación de llamadas. OscumaAudio identifica por separado la ruta interna que puede alimentarla. Para Steam Streaming Microphone y VB-CABLE, el controlador virtual recibe la voz en su extremo de reproducción y la entrega a su extremo de grabación. Esa salida interna no aparece como opción en el selector de micrófonos.

1. Con el controlador virtual ya instalado, pulsa **Actualizar dispositivos** y elige **Dispositivo existente**. OscumaAudio no incluye, descarga ni instala controladores de terceros.
2. En **Entrada de micrófono**, selecciona por ejemplo **Micrófono (Steam Streaming Microphone)** o **CABLE Output (VB-Audio Virtual Cable)**. La lista comienza sin destino cuando no hay una selección guardada; no elige la primera entrada ni los altavoces predeterminados.
3. En Discord, el juego u otra aplicación, selecciona **esa misma entrada**. Conserva la salida habitual de Windows en tus altavoces o auriculares para capturar el audio del PC.
4. Si OscumaAudio reconoce una ruta disponible para esa entrada, conecta Android y activa el micrófono en ambos extremos. Puedes habilitar también audio PC si las rutas no producen retorno directo.

| Familia | Selección en OscumaAudio y en la otra aplicación | Entrega interna de voz |
|---|---|---|
| Steam Streaming Microphone | **Micrófono (Steam Streaming Microphone)** | Extremo de reproducción de Steam Streaming Microphone; nunca Steam Streaming Speakers |
| VB-CABLE | **CABLE Output (VB-Audio Virtual Cable)** | CABLE Input del mismo cable |
| VB-CABLE A/B/C/D | **CABLE-A Output**, **CABLE-B Output**, etc. | CABLE-A Input, CABLE-B Input, etc., conservando la identidad de cada cable |

Los nombres dependen del idioma y pueden haber sido renombrados. La lista conserva el nombre actual que proporciona Windows. El emparejamiento utiliza la identidad reconocida de la interfaz del controlador cuando está disponible y solo acepta una pareja inequívoca; no interpreta ni modifica la cadena del identificador de Windows para inventar otro endpoint.

### Entradas visibles y compatibilidad

La lista incluye **todas las entradas de grabación activas**, también micrófonos físicos y dispositivos que todavía no tienen una ruta de inyección compatible. Aparecer en la lista no garantiza que Windows permita escribir audio en esa entrada. Si no se encuentra una ruta compatible, la interfaz explica el motivo e impide iniciar el canal de micrófono; el audio del PC puede seguir funcionando.

WASAPI permite leer un micrófono físico, pero no sustituir su señal con muestras recibidas por red: [Microsoft documenta el error al solicitar un cliente de reproducción sobre un endpoint de captura](https://learn.microsoft.com/en-us/windows/win32/api/audioclient/nf-audioclient-iaudioclient-getservice). Un driver que solo expone captura, como una entrada virtual sin extremo escribible reconocido, necesita una integración específica. No se promete compatibilidad directa con cualquier controlador, incluido WO Mic.

Voicemeeter también aparece entre las entradas de grabación si está instalado, pero alpha.13 **no configura automáticamente sus rutas**. Sus tiras de entrada y buses B1/B2/B3 se conectan mediante el mezclador, por lo que compartir marca o interfaz no demuestra una pareja directa. Esa entrada permanece sin ruta disponible en esta revisión. La [guía de entradas/salidas de Voicemeeter](https://voicemeeter.com/quick-tips-voicemeeter-virtual-inputs-and-outputs-windows-10-and-up/) explica esa diferencia.

El modo y la entrada se recuerdan. Al actualizar desde una versión anterior, la selección del extremo de reproducción se migra a su entrada solo cuando existe una pareja única y reconocida. Una entrada guardada tiene prioridad sobre el identificador antiguo. Si falta cualquiera de los extremos, o la asociación resulta ambigua, no se sustituye por otra entrada ni por los altavoces del sistema. Revisa el estado y pulsa **Actualizar dispositivos** después de conectar o habilitar el dispositivo.

### Audio simultáneo y monitor

La captura del audio del PC sigue siendo directa y no exige redirigir su salida predeterminada al cable. Para el modo simultáneo, conserva la salida habitual del PC y elige una entrada virtual separada para la voz. Si capturas el extremo interno al que se entrega la voz, se exige la exclusión del propio proceso para no reenviarla al teléfono. El monitor opcional tampoco puede usar ese mismo extremo: la aplicación rechaza la configuración para evitar dos copias superpuestas.

La integración requiere que el extremo interno pueda abrirse con el formato y el modo compartido usados por la app. La [documentación de VB-CABLE](https://vb-audio.com/Cable/) describe su recorrido entre ambos extremos; [Apollo Microphone documenta una implementación equivalente para Steam Streaming Microphone](https://github.com/logabell/apollo-microphone/blob/master/docs/configuration.md#mic_backend). Esta última es evidencia de ese proyecto, no una garantía de Valve ni una prueba física de OscumaAudio. Las pruebas de audio audible con controladores reales están pendientes; consulta [Pruebas y límites](testing.md).

## Entrada propia: estado de la implementación

La ruta **Entrada propia OscumaAudio** conserva el puente C#, el contrato KS, el código del controlador, su proyecto de preparación/compilación WDK y el instalador. Aún no incluye un paquete firmado de distribución ni una prueba audible del controlador en Windows. El resultado WDK se verifica por separado de las apps; consulta [la evidencia y sus límites](testing.md). Mientras falta ese paquete puedes elegir un dispositivo existente o el monitor opcional; la entrada propia no se anuncia como lista para Discord o juegos.

El controlador conserva **versión 0.1.0.4 y ABI 1**. El modo existente no cambia sus comprobaciones de identidad ni relaja los requisitos de firma del instalador. La escucha del PC sigue usando WASAPI sin una salida virtual y no requiere instalar ninguna entrada de micrófono.

El controlador deriva de SysVAD con un solo endpoint de captura. No registra un endpoint de reproducción, no requiere redirigir la salida predeterminada de Windows y no utiliza un controlador de otro producto. El proyecto y sus modificaciones están bajo MS-PL; véase [el proyecto nativo](../drivers/windows/README.md).

## Camino de la voz por la entrada propia

1. Android obtiene PCM mono de 48 kHz/16 bits mediante `AudioRecord`, aplica la ganancia elegida de 0–200 % con saturación PCM16 y lo envía por la conexión TLS ya emparejada.
2. `ServerSession` recibe y encola las muestras. Su trabajador de entrega funciona independientemente de la captura del audio PC y del escritor TLS.
3. `IntegratedMicrophone` abre el filtro KS propio y escribe bloques de como máximo 1920 bytes (20 ms). Recibe el PCM original de la red; el control de volumen del monitor no modifica esas muestras.
4. El controlador guarda PCM en un ring no paginado de 9600 bytes (100 ms de capacidad máxima).
5. Los streams WaveRT de captura leen ese ring. Cada uno tiene su cursor; varias aplicaciones no se quitan muestras entre ellas. Cuando no hay PCM se entrega silencio.

Estos tamaños limitan memoria y acumulación; no son una promesa de latencia audible. La red, los dispositivos y el motor de audio aportan sus propios búferes. La sincronización de relojes y la compensación de deriva siguen pendientes.

## Detección y contrato de la entrada propia

La aplicación enumera interfaces KS de categoría audio y compara el identificador de hardware completo `ROOT\OSCUMAAUDIO_MICROPHONE`. Abre únicamente una ruta que vuelva a superar esa comprobación; después valida `GETINFO`. Los filtros de topología de la misma instancia no se aceptan si no responden el contrato.

**Actualizar dispositivos** vuelve a enumerar las entradas y salidas por separado y comprueba la entrada propia cuando no hay sesión activa. El inicio del servidor permanece bloqueado durante esa comprobación para que la sesión use un resultado completo.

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

**Escucharme en el PC** envía una copia a auriculares o altavoces y está apagado inicialmente. No es necesario para que otra aplicación capture la entrada propia o la salida del cable virtual. Puede usarse solo, sin ninguno de esos destinos, para probar el transporte de la voz; en ese caso la interfaz lo llama monitorización y no lo presenta como micrófono del sistema.

Su volumen de 0–100 % se ajusta durante la sesión en un recorrido separado. Al 0 % solo se silencia la escucha local: el destino de voz elegido sigue recibiendo las muestras originales de la red. La ganancia del micrófono en Android sí afecta a la entrada propia o al cable y al monitor; al 200 % puede recortar los picos. Para cerrar la captura se apaga el interruptor de micrófono. El nivel del monitor se recuerda para la siguiente apertura, pero su activación no se guarda.

En Windows 10, entrada propia y captura del PC pueden compartir el equipo sin exigir dos salidas físicas. Con un cable existente, la captura del PC y el destino del cable deben ser distintos si no se usa exclusión de proceso. La misma restricción se aplica a un monitor que sería recapturado. La exclusión evita el retorno directo producido por OscumaAudio, pero no el eco acústico ni la monitorización que haga otra aplicación o mezclador.

## Distribución e instalación del controlador propio

La aplicación buscará `microphone-driver` junto al ejecutable, con `OscumaAudioMicrophone.inf`, `.sys`, `.cat` y `manifest.json`. El manifiesto se genera después de la firma definitiva. [El contrato de paquete y las comprobaciones del instalador](../scripts/windows/README.md) describen su estructura.

El instalador verifica los hashes, la firma y la pertenencia de los archivos al catálogo con las API de confianza de Windows. Después crea o reutiliza únicamente la instancia raíz propia e instala el controlador con SetupAPI. El botón se habilita cuando existe el paquete y solicita elevación al pulsarlo; no intenta instalar durante el arranque ni durante una sesión de audio.

Los artefactos WDK sin firma se guardan por separado para desarrollo. No sirven como paquete distribuible: falta la firma aceptada por Windows y validar instalación, captura, suspensión, reconexión y compatibilidad real. La compilación de la app y la suite TLS no sustituyen esas comprobaciones.

## Referencias

- [Microsoft: IAudioClient::GetService y error de tipo de endpoint](https://learn.microsoft.com/en-us/windows/win32/api/audioclient/nf-audioclient-iaudioclient-getservice).
- [Apollo Microphone: implementación del backend de Steam Streaming Microphone](https://github.com/logabell/apollo-microphone/blob/master/docs/configuration.md#mic_backend).
- [Microsoft: WASAPI y distinción entre reproducción y captura](https://learn.microsoft.com/en-us/windows/win32/coreaudio/wasapi).
- [VB-Audio: VB-CABLE](https://vb-audio.com/Cable/).
- [VB-Audio: entradas y salidas virtuales de Voicemeeter](https://voicemeeter.com/quick-tips-voicemeeter-virtual-inputs-and-outputs-windows-10-and-up/).
- [WO Mic: flujo entre aplicación, cliente y dispositivo virtual](https://wolicheng.com/womic/).
- [Microsoft: WASAPI loopback](https://learn.microsoft.com/en-us/windows/win32/coreaudio/loopback-recording).
- [Microsoft: ejemplos de controladores de audio / SysVAD](https://learn.microsoft.com/en-us/windows-hardware/drivers/samples/audio-driver-samples).
- [Microsoft: política de firma de controladores](https://learn.microsoft.com/en-us/windows-hardware/drivers/install/kernel-mode-code-signing-policy--windows-vista-and-later-).
- [Microsoft: opciones de firma de controladores](https://learn.microsoft.com/en-us/windows-hardware/drivers/dashboard/driver-signing-offerings).
