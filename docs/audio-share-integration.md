# Integración del código de Audio Share

OscumaAudio Share incorpora código adaptado de [Audio Share, de mkckr0](https://github.com/mkckr0/audio-share). La base fijada es **v0.3.4**, commit **`342751fe675367483170b002ec6054e243966dc0`**. Las partes reutilizadas se ejecutan dentro de los motores de audio de Windows y Android.

El manifiesto [`third_party/audio-share/upstream.lock.json`](../third_party/audio-share/upstream.lock.json) identifica las fuentes originales, sus hashes SHA-256 calculados sobre los bytes originales y los archivos derivados. Los hashes respetan los finales de línea del repositorio upstream. Los archivos adaptados conservan el copyright de mkckr0, la cabecera Apache-2.0 y un aviso de sus modificaciones.

## Código reutilizado

| Fuente en Audio Share | Integración en OscumaAudio Share |
|---|---|
| `server-core/src/win32/audio_manager_impl.cpp`: `do_loopback_recording` y `set_format` | `windows/AudioShareLoopbackCapture.cs`, `AudioSharePcmConverter.cs` y `AudioShareCapturePump.cs` |
| `android-app/.../service/AudioPlayer.kt`: `onReceiveAudioFormat`, `onReceiveAudioData` y `handleRelease` | `android/app/src/main/java/com/oscuma/audioshare/AudioSharePlayback.java`, `AudioShareLoudness.java` y cálculo de búfer en `AudioSharePlaybackOptions.java` |
| `android-app/.../ui/screen/AudioScreen.kt` y `android-app/app/src/main/res/values/values.xml` | `AudioSharePlaybackOptions.java` y los controles correspondientes de `MainActivity.java` |

Los tres archivos de captura de Windows descomponen la implementación original para integrarla con los contratos de la aplicación y probar por separado el formato y los paquetes. La conversión continua de PCM, la adaptación de canales, los límites de trabajo y la cancelación son modificaciones de OscumaAudio Share. Esos helpers no existían con esta estructura en el proyecto original.

## Windows: captura del audio del PC

La captura de un dispositivo de reproducción seleccionado utiliza `AudioShareLoopbackCapture`. El flujo adaptado obtiene el formato de mezcla del dispositivo, comprueba el formato de captura, abre WASAPI compartido con loopback y lee los paquetes mediante el ciclo `GetNextPacketSize` → `GetBuffer` → `ReleaseBuffer`.

La adaptación mantiene la selección explícita del dispositivo. Si desaparece o deja de ser compatible, se informa del error sin redirigir la captura a otro dispositivo. El drenaje de paquetes, el tratamiento del indicador de silencio y la liberación de cada búfer quedan separados del envío por red.

El formato de red de OscumaAudio Share continúa siendo **PCM de 16 bits, 48 kHz y dos canales para PC → teléfono**. `AudioSharePcmConverter` interpreta el PCM capturado y lo adapta a ese contrato. El cambio incorpora explícitamente el flujo de captura y reconocimiento de formatos de Audio Share, con la conversión acotada que necesita la sesión de OscumaAudio Share.

El remuestreo utiliza la clase pública `WdlResampler` que ya forma parte de NAudio.Core 2.2.1. Se conserva su aviso específico de Cockos/WDL en [`licenses/NAudio-WDL-LICENSE.txt`](licenses/NAudio-WDL-LICENSE.txt). No se copia su código fuente dentro de estos helpers.

Cuando se activa la exclusión del audio del propio proceso se mantiene la ruta especializada `ProcessLoopbackCapture`. La ruta del micrófono del teléfono, su destino virtual existente o propio y el monitor independiente conservan sus comprobaciones y su ciclo de vida.

## Android: reproducción y ajustes

`AndroidAudio.openSpeaker()` utiliza `AudioSharePlayback`. La clase adapta la creación de `AudioTrack`, la escritura sin bloqueo, el efecto `LoudnessEnhancer` y la liberación de recursos de `AudioPlayer.kt` al trabajador de reproducción existente. `AudioShareLoudness` separa el ciclo de vida del efecto para poder comprobar también su ausencia o fallo. El micrófono continúa usando su trabajador y `AudioRecord` independientes.

Se incorporan los ajustes de reproducción de Audio Share:

| Ajuste | Rango | Valor inicial de OscumaAudio Share |
|---|---|---|
| Multiplicador del búfer mínimo de Android | 1–10 | 2; upstream utiliza 1 |
| Realce mediante `LoudnessEnhancer` | 0–3000 mB, en pasos de 100 mB | 0: desactivado |
| Volumen de reproducción | Se conserva el control de volumen de OscumaAudio Share | 100 % |

Un multiplicador mayor deja más margen al dispositivo a cambio de más audio en espera. El valor mínimo y el resultado dependen de Android y del hardware; no se atribuye una latencia medida a estos controles. El tamaño del búfer se calcula y valida al abrir la salida. Para aplicar un cambio de tamaño a una recepción activa, apaga y vuelve a activar **Recibir audio del PC**; compartir el micrófono puede continuar durante ese cambio.

El volumen y el realce se aplican en el trabajador de reproducción durante la sesión. El realce utiliza el efecto que expone Android y su disponibilidad depende del dispositivo. Si el fabricante no lo admite o su creación falla, se informa de su indisponibilidad y la reproducción continúa.

Los ajustes se guardan sin guardar permisos para transmitir audio ni secretos de sesión. Activar o desactivar la recepción del PC sigue siendo independiente de compartir el micrófono.

## Sesión y conexiones que se conservan

La comunicación continúa usando **OAS1 sobre TLS**, con el emparejamiento y la validación del certificado de OscumaAudio Share. Se mantienen las dos direcciones simultáneas, los interruptores independientes, las colas acotadas, Wi-Fi Direct y los modos USB existentes.

La portación no incorpora el protocolo TCP/UDP y Protobuf de Audio Share. Los ejecutables y APK de OscumaAudio Share deben utilizarse entre sí; esta integración no añade interoperabilidad con los clientes oficiales de Audio Share.

La captura directa del PC continúa utilizando una salida de audio disponible mediante WASAPI. La entrega de la voz del teléfono como micrófono de otras aplicaciones conserva los dispositivos y controladores ya admitidos por OscumaAudio Share.

## Licencias y distribución

La licencia Apache-2.0 completa se conserva en [`licenses/AudioShare-Apache-2.0.txt`](licenses/AudioShare-Apache-2.0.txt). [`licenses/AudioShare-NOTICE.txt`](licenses/AudioShare-NOTICE.txt) es el aviso de atribución preparado para esta distribución; la revisión upstream fijada no contiene un `NOTICE` separado.

El paquete Windows incluye ambos textos y el aviso WDL. El APK incluye los dos textos de Audio Share en `assets/licenses/` y los ofrece desde los créditos de la aplicación. Las comprobaciones de empaquetado comparan las copias con sus archivos canónicos.

Esta adaptación utiliza NAudio y las API de Android que ya estaban en la aplicación. No requiere incorporar WIL, Asio, Protobuf, Compose, Ktor ni el resto de dependencias de los ejecutables originales. La estructura de ventanas, los recursos gráficos y la distribución de Audio Share no se reutilizan.

## Validación y límites

La validación del proyecto separa las pruebas de conversión y paquetes, las sesiones C#/Java por TLS con audio sintético, la compilación Android y el instalador Windows. El resultado de CI y los escenarios concretos se registran en [`testing.md`](testing.md).

Las pruebas con dispositivos sintéticos permiten comprobar el formato, los límites y el cierre de las dos direcciones. La calidad audible, la latencia en un teléfono concreto, la eficacia del realce y el comportamiento de WASAPI con hardware real requieren comprobación en esos equipos. La integración no cambia el estado experimental de Wi-Fi Direct ni los requisitos de los transportes USB.
