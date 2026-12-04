# Calidad, procesamiento y estadísticas — alpha.9

## Qué se ejecuta realmente

Cada fuente procesa su propia señal: el teléfono procesa el micrófono y Windows
procesa su captura del escritorio. El receptor no vuelve a aplicar el mismo DSP.
Esto evita duplicar compresión, ganancia o ecualización y conserva la
independencia de las dos direcciones.

El formato interno de captura, monitor, controlador y grabación sigue siendo
**PCM16 de 48 kHz**, mono para voz y estéreo para escritorio. La salida habitual
de Windows se captura con WASAPI, sin exigir una salida virtual adicional.
El destino que recibe la voz en Windows conserva su configuración independiente.

## Calidad del transporte

| Opción | Valores implementados | Aplicación |
| --- | --- | --- |
| Códec de la fuente | PCM u Opus | Siguiente activación de esa dirección |
| Bitrate Opus | Voz: 16–300 kb/s; escritorio: 16–510 kb/s | Objetivo VBR; el caudal real depende de la señal |
| Complejidad Opus | 0–10; inicial 5 | Más complejidad implica más trabajo de CPU |
| Ancho de banda máximo | 4, 6, 8, 12 o 20 kHz | Límite de frecuencia de audio, **no** frecuencia de muestreo |
| Duración de trama Opus | 10 o 20 ms | Agrupa muestras antes de codificar |

El modo inicial es PCM. Elegir Opus requiere un emparejamiento ampliado `T2` en
ambos extremos. Una selección de Opus no se sustituye silenciosamente por PCM
en una sesión antigua. Se informa que debe volver a conectarse con el código
ampliado. PCM y Opus pueden coexistir: por ejemplo, micrófono Opus y escritorio
PCM. Los ajustes de calidad se fijan al activar la fuente; cambiar la selección
durante la transmisión afecta a su próxima activación. La interfaz diferencia
la selección de la calidad activa.

El encoder conserva fragmentos hasta completar la trama configurada. Al pausar
esa dirección se descarta ese estado. Cada nueva activación lleva un
identificador de flujo que obliga al decoder a reiniciarse; no se reproduce un
fragmento retenido de una activación anterior. Las colas de captura y recepción
siguen acotadas a seis bloques. Opus reduce los bytes enviados pero no elimina
las esperas propias de TCP ni garantiza una latencia audible determinada.

Los encoders y decoders utilizan las implementaciones administradas de
[Concentus](https://github.com/lostromb/concentus), sin cargar una biblioteca
Opus nativa encontrada en el equipo. Su procedencia y licencia se documentan en
[third_party/concentus](../third_party/concentus/README.md). Los parámetros de
Opus se basan en la [documentación del códec](https://opus-codec.org/docs/opus_api-1.5/group__opus__encoder.html).

## DSP en vivo

Los ajustes validados se publican como instantáneas inmutables. Cada trabajador
de audio aplica la instantánea al siguiente bloque; las bandas del ecualizador
se copian para impedir que la interfaz modifique un filtro en ejecución.
Activar o editar DSP no activa la captura ni modifica permisos de transmisión.
El DSP apagado conserva los bytes PCM originales.

| Procesamiento | Ajustes reales |
| --- | --- |
| Ganancia previa | −24 a +24 dB |
| Ecualizador | Diez bandas: 31, 63, 125, 250, 500 Hz; 1, 2, 4, 8, 16 kHz; ±12 dB |
| Paso alto | 0 desactiva; hasta 300 Hz |
| Puerta de ruido | Activación y umbral −90 a 0 dBFS; histéresis y envolvente suavizada |
| Compresor | Activación, umbral −60 a 0 dBFS, relación 1:1 a 12:1 |
| Limitador | Techo de pico de −1 dBFS, sin anticipación |
| Ganancia automática | Objetivo −30 a −3 dBFS; ganancia acotada a ×0,25–4 |
| Balance estéreo | −100 izquierda a +100 derecha |
| Anchura estéreo | 0 % mezcla a mono; 100 % conserva; hasta 200 % amplía la componente lateral |

Los filtros conservan su historial entre bloques de una misma configuración.
Una edición de los parámetros de DSP reinicia el estado de la cadena al límite
de bloque; no se afirma que esa transición sea inaudible. Las dos vías del
estéreo tienen filtros independientes y comparten los detectores de dinámica.
La implementación de los biquads utiliza las fórmulas del
[Audio EQ Cookbook de Robert Bristow-Johnson, publicado por W3C](https://www.w3.org/TR/audio-eq-cookbook/).

El limitador es de pico por muestra: no es un medidor ni un limitador de
**pico real** con sobremuestreo. La puerta de ruido tampoco equivale a RNNoise.
Android ofrece además los efectos de eco, reducción de ruido y AGC que exponga
su dispositivo. Su disponibilidad y resultado se comprueban en el teléfono;
no se presentan como un algoritmo RNNoise incorporado.

## Telemetría medida

- **Pico/RMS en dBFS:** calculados sobre PCM de la fuente transmitida o recibido
  después de decodificar. Una dirección apagada muestra silencio; un medidor
  sin muestras recientes caduca tras 500 ms. No mide volumen acústico.
- **Bytes y bytes por segundo:** tramas de aplicación, incluidos sus cinco bytes
  de cabecera. No incluyen las cabeceras de TLS, TCP, IP o Wi-Fi.
- **Cola y descartes:** bloques pendientes y descartes por desbordamiento de las
  colas locales. Un descarte no se etiqueta como pérdida de un paquete de red.
- **Variación de llegada:** media suavizada de la diferencia entre el intervalo
  de recepción y la duración PCM del bloque anterior. Incluye programación del
  sistema y entrega de TCP; no es una medición de latencia unidireccional.
- **RTT:** tiempo local entre un ping y el eco de su identificador, transportados
  por el mismo TLS de la sesión. Se negocia antes de usarlo. Un identificador
  inesperado o repetido no genera una medida. Hay una solicitud pendiente y una
  respuesta pendiente como máximo. Una solicitud vence a los tres segundos;
  las respuestas tardías se descartan y el valor vuelve a estar ausente tras
  tres segundos sin una respuesta válida reciente. RTT no es latencia de
  micrófono a altavoz.

Los búferes y underruns que Android informa pertenecen a su `AudioTrack`.
Un valor no disponible permanece ausente; no se inventan latencias o porcentajes
de pérdida para llenar el panel.

## Compatibilidad del protocolo

El código normal conserva `secreto:huella` y el intercambio original de
autenticación. Los códigos ampliados añaden `:T1` (telemetría) o `:T2`
(telemetría y Opus). Android nuevo acepta los tres formatos; para un APK anterior
se utiliza el código normal. El servidor acepta ambos tipos de autenticación.
No hay cambio de certificado, eliminación del pinning ni degradación a texto
plano.

| Tipo nuevo | Longitud | Contenido |
| --- | --- | --- |
| 6 | 36 bytes | Secreto ASCII de 32 bytes + capacidades uint32 big endian |
| 7 | 4 bytes | Capacidades aceptadas, uint32 big endian |
| 8 / 9 | 8 bytes | Ping / pong; identificador opaco que se devuelve intacto |
| 10 / 11 | 9–1283 bytes | Voz / escritorio Opus; int64 big endian de flujo + paquete Opus |

Capacidad 1 habilita ping/pong y capacidad 2 habilita Opus. Se rechazan bits
desconocidos, direcciones incorrectas, longitudes fuera de rango y tramas de
extensiones no negociadas. El decoder acepta únicamente 480 o 960 muestras por
canal, es decir, 10 o 20 ms a 48 kHz. Cada extremo conserva un único escritor TLS.
El estado efectivo de audio sigue siendo `permiso local AND permiso remoto`.

## Alcance y comprobación

Las pruebas ejecutan DSP y encoders/decoders de producción. Verifican bypass
exacto, saturación sin desbordamiento, respuesta de EQ/paso alto con tonos,
continuidad entre bloques, puerta/dinámica, estéreo, descarte de fragmentos al
pausar, longitud y nivel de audio Opus, intercambio C#↔Java y sesiones TLS reales
con dispositivos de audio sintéticos. Incluyen reproducción bloqueada,
interruptores independientes, permisos iniciales apagados, certificados y
secretos incorrectos y un escritor TLS sometido a presión de red.

La latencia audible, el consumo de CPU/batería y la calidad en micrófonos,
auriculares, radios o controladores concretos necesitan pruebas físicas.
Esta entrega no incorpora FLAC de transmisión, PCM de 24/32 bits o 96 kHz,
transporte UDP, recuperación de datagramas, corrección de deriva entre relojes,
RNNoise, HRTF ni mezcla de varios teléfonos. No se ofrecen como controles
funcionales. Esas opciones requieren su propio motor, negociación y validación;
el soporte de Opus no las implementa de forma implícita.
