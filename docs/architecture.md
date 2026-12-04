# Arquitectura: dos direcciones independientes

Windows actúa como servidor y Android como cliente. Una conexión TLS transporta audio en ambos sentidos. El modo simultáneo no alterna entre grabar y escuchar: mantiene ambos recorridos activos en paralelo.

## Recorrido del sonido

**Micrófono del teléfono → PC:** `AndroidAudio` captura mediante `AudioRecord` y aplica la ganancia a las muestras efectivamente leídas. El trabajador de captura las convierte en PCM16 little endian y las coloca en una cola acotada. El único escritor TLS envía esas tramas. En Windows, el lector de red las encola y el trabajador de entrega llama a `WindowsAudioBackend`. Este escribe a `IntegratedMicrophone`, que alimenta el filtro KS del controlador propio. Windows expone su pin de captura como **OscumaAudio Microphone**, seleccionable por otras aplicaciones una vez instalado el controlador firmado. El monitor opcional usa esas mismas muestras con un nivel de reproducción independiente.

**Audio del PC → teléfono:** Windows captura directamente con WASAPI, encola PCM estéreo y lo envía desde su escritor TLS. Android recibe las tramas y su trabajador de reproducción alimenta `AudioTrack` sin bloquear esperando al otro sentido. Esta ruta no depende del controlador del micrófono ni crea una salida virtual.

## Niveles en los trabajadores de audio

La UI solo cambia valores compartidos. En Android, `AudioLevels` publica una instantánea inmutable mediante una referencia `volatile`; en Windows, los dos porcentajes se leen y escriben con `Volatile`. Modificar un nivel no cambia permisos, abre dispositivos ni reinicia la conexión. Los trabajadores usan el valor vigente al procesar el siguiente bloque.

1. En Android, `PcmGain.apply` procesa únicamente las muestras devueltas por `AudioRecord.read`, antes de serializarlas. La ganancia del micrófono admite 0–200 % y limita los resultados a −32768…32767, evitando que el desbordamiento invierta la señal. Al 100 % conserva las muestras; por encima puede recortar sus picos.
2. En Windows, el bloque de voz recibido llega intacto a `IntegratedMicrophone`. Si el monitor está habilitado, `LevelControlledPlayback` aplica su porcentaje de 0–100 % mediante `Pcm16Gain.ScaleCopy`. El escalado no modifica el bloque original: silenciar el monitor no silencia la entrada propia.
3. Para el sentido PC → Android, `WindowsAudioBackend` aplica el nivel de envío de 0–100 % al PCM capturado antes de encolarlo. Esto no cambia el volumen del dispositivo de salida de Windows.
4. El trabajador de reproducción Android aplica su volumen de 0–100 % con `AudioTrack.setVolume` antes de escribir nuevas muestras. La Activity nunca llama directamente a `AudioRecord` ni modifica el `AudioTrack` activo.

Un nivel de 0 % mantiene el recorrido activo y entrega silencio. Los interruptores de dirección conservan la responsabilidad de cerrar captura/reproducción e invalidar audio pendiente. Restablecer niveles devuelve ambos porcentajes locales al 100 % sin cambiar esos interruptores.

## Por qué cuatro tareas

En la alpha.1 el bucle Windows gestionaba envío, captura y reproducción. Android también mezclaba grabación y escritura TLS. Una escritura bloqueada por red podía retener audio y retrasar el apagado del micrófono.

Ahora cada sesión tiene un lector de red, un escritor de red, un trabajador de captura y un trabajador de reproducción. Los trabajadores de audio nunca escriben en sockets. El único escritor evita que dos hilos mezclen cabeceras y muestras en TLS. Las colas guardan seis tramas y descartan la más antigua si se llenan; no crecen sin límite.

## Estado y privacidad

`DuplexState` conserva los permisos locales y remotos. La máscara efectiva es el AND de ambos. Bit 0 = micrófono Android; bit 1 = audio Windows. La conexión empieza con permisos locales y remotos apagados.

Cada dirección tiene un contador de generación. Cuando cambia su estado, los callbacks y muestras de la activación anterior dejan de ser válidos. Así, apagar y encender rápidamente una dirección no reproduce la cola de su activación anterior. Las muestras que ya llegaron al dispositivo físico o a los buffers de red no se pueden retirar de forma retroactiva; OAS1 no incluye una generación dentro de cada trama.

Al detenerse una sesión se invalidan los dos estados, se cierran los sockets y los trabajadores liberan los dispositivos. Cada segundo se envía el estado, aunque no cambie, como señal de que la sesión sigue viva. Windows limita cada lectura completa a 10 segundos y cada escritura a 3 segundos; Android usa 10 segundos de inactividad de lectura y un vigilante de escrituras de 3 segundos. No son límites de latencia de audio.

## Archivos para orientarte

| Responsabilidad | Windows | Android |
|---|---|---|
| Interfaz y controles | `windows/Program.cs` | `MainActivity.java` |
| Sesión TLS y trabajadores | `windows/Session.cs` | `Session.java` |
| Permisos y generaciones | `windows/DuplexState.cs` | `DuplexState.java` |
| API de audio inyectable | `windows/IAudioBackend.cs` | `AudioDevices.java` |
| Dispositivos reales | `windows/WindowsAudioBackend.cs` | `AndroidAudio.java` |
| Niveles y procesamiento PCM | `windows/AudioLevels.cs` | `AudioLevels.java`, `PcmGain.java` |
| Preferencias locales | `windows/AppPreferences.cs` | `AudioService.java`, `MainActivity.java` |
| Reglas de captura, entrada y monitor | `windows/AudioRoutingOptions.cs` | Controles independientes de sesión |
| Puente hacia el micrófono del sistema | `windows/IntegratedMicrophone.cs`, `MicrophoneProtocol.cs` | PCM mono por OAS1 |
| Controlador de entrada propio | `drivers/windows/` | No se necesita controlador adicional en Android |
| Captura sin retorno propio | `windows/ProcessLoopbackCapture.cs` | Efecto nativo AEC opcional |
| Persistencia de sesión al salir de la pantalla | Proceso de escritorio | `AudioService.java` |
| Serialización | `windows/Protocol.cs` | `Protocol.java` |

Los archivos Android están en `android/app/src/main/java/com/oscuma/audioshare/`. La interfaz no toma decisiones de red ni escribe audio directamente. Las interfaces de dispositivos permiten probar las sesiones reales con audio sintético, sin sustituir el protocolo ni el cifrado.

## Preferencias y estado de sesión

Windows guarda puerto, identificadores de dispositivos, modo de captura y niveles en `%LOCALAPPDATA%\OscumaAudioShare\settings.json`. `AppPreferences` normaliza valores, limita el tamaño de lectura y rechaza esquemas desconocidos; `PreferencesFile` escribe un temporal y lo reemplaza al completar el guardado. La UI agrupa cambios próximos y guarda también al cerrar si quedan cambios del usuario. Abrir y cerrar sin editar conserva un archivo ilegible o de una versión futura. **Actualizar dispositivos** conserva los dispositivos seleccionados si siguen activos y, si faltan, elige una salida disponible.

Android guarda dirección, puerto y opción de eco al conectar, y guarda los niveles en `SharedPreferences` al ajustarlos. Los valores de nivel con tipo o rango inválido vuelven individualmente al 100 %. La Activity muestra primero los niveles guardados y, al vincularse, adopta el estado vigente de `AudioService`; una recreación de la pantalla no restaura una copia antigua sobre la sesión.

Estas preferencias nunca incluyen autorizaciones de transmisión, monitor habilitado, ruta del filtro KS ni código de emparejamiento. Los permisos locales de una sesión nueva empiezan apagados. La continuidad de una sesión Android al rotar la pantalla procede del servicio que sigue activo, no de guardar sus interruptores.

## Captura y destinos Windows

El modo de exclusión usa `ActivateAudioInterfaceAsync` y `PROCESS_LOOPBACK_MODE_EXCLUDE_TARGET_PROCESS_TREE`. Captura las aplicaciones de todos los dispositivos de reproducción, excluyendo OscumaAudio Share y sus procesos hijos. Así no vuelve a enviar directamente el micrófono que la propia app reproduce. Requiere build 20348 o posterior.

El modo de dispositivo usa WASAPI loopback con PCM48k/16bit/estéreo y conversión de formato de Windows. La entrada propia no reproduce la voz: puede funcionar al mismo tiempo sin exigir otro dispositivo de salida. Solo el monitor opcional puede crear retorno digital; si está activo en el mismo dispositivo capturado, la sesión exige exclusión de proceso o un destino de monitor distinto. La regla se valida en `AudioRoutingOptions` tanto desde la interfaz como desde `ServerSession`.

El puente enumera filtros KS de categoría audio y comprueba el identificador `ROOT\\OSCUMAAUDIO_MICROPHONE`; después consulta el contrato binario propio y su formato exacto. Un nombre visible o un dispositivo de otro producto no bastan. `BEGIN`, `WRITE` y `END` usan un token aleatorio; el controlador lo asocia al proceso productor. El ring PCM reside en memoria no paginada, está acotado a 100 ms y entrega silencio cuando falta audio. Cada cliente de captura tiene su cursor para no consumir las muestras de otro cliente.

El código del controlador deriva de SysVAD, con un solo endpoint de captura y cero endpoints de reproducción registrados. Sigue pendiente obtener y probar un paquete firmado para distribución. Si falta el controlador, la app permite PC → teléfono y monitorización explícita, pero no declara disponible un micrófono del sistema. [Detalles del contrato y del instalador](microphone.md).

## Ciclo de vida Android

La sesión pertenece a un servicio en primer plano, no a la Activity. La Activity se vincula al servicio para mostrar y modificar el estado. Rotar, bloquear la pantalla o cambiar de app no reinicia una sesión ni vuelve a solicitar permiso por su cuenta.

El servicio arranca por una acción del usuario con el tipo `connectedDevice`. Añade `microphone` solamente después de obtener permiso y activar el micrófono desde la pantalla visible; añade `mediaPlayback` al recibir audio. Una notificación permite desconectar. El servicio no se reinicia automáticamente después de que Android mate el proceso y se detiene al quitar la tarea de recientes. Un wakelock parcial se mantiene mientras el usuario tiene alguna dirección habilitada, y se libera al pausar o detener. Los fabricantes pueden imponer restricciones adicionales.

La reducción de eco se solicita a `AcousticEchoCanceler` asociado a `AudioRecord`; se informa si está disponible/activo. No es un DSP propio ni sustituye el uso de auriculares.

## Referencias de implementación

- [Microsoft: Application Loopback Capture Sample](https://learn.microsoft.com/en-us/samples/microsoft/windows-classic-samples/applicationloopbackaudio-sample/).
- [Microsoft: WASAPI loopback recording](https://learn.microsoft.com/en-us/windows/win32/coreaudio/loopback-recording).
- [Microsoft: Audio Driver Samples / SysVAD](https://learn.microsoft.com/en-us/windows-hardware/drivers/samples/audio-driver-samples).
- [Microsoft: AUDIOCLIENT_PROCESS_LOOPBACK_PARAMS](https://learn.microsoft.com/en-us/windows/win32/api/audioclientactivationparams/ns-audioclientactivationparams-audioclient_process_loopback_params).
- [Android: tipos de servicio en primer plano](https://developer.android.com/develop/background-work/services/fgs/service-types).
- [Android: AcousticEchoCanceler](https://developer.android.com/reference/android/media/audiofx/AcousticEchoCanceler).
- [Android: AudioRecord](https://developer.android.com/reference/android/media/AudioRecord).
- [Android: AudioTrack.setVolume](https://developer.android.com/reference/android/media/AudioTrack#setVolume(float)).
- [Android: SharedPreferences](https://developer.android.com/training/data-storage/shared-preferences).
- [NAudio v2.2.1: WasapiCapture](https://github.com/naudio/NAudio/blob/v2.2.1/NAudio.Wasapi/WasapiCapture.cs).
