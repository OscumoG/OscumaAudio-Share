# OAS1 — transporte local de audio

Una conexión TCP TLS por sesión, con un solo cliente. Puerto predeterminado 49821. El servidor crea un certificado por arranque y un secreto de 128 bits. El código contiene 32 caracteres hexadecimales de secreto, `:`, y 64 caracteres de huella SHA-256 del certificado. Android comprueba la huella y la validez del certificado antes de enviar el secreto. No guardes ni compartas el código públicamente.

Desde alpha.9, el código ampliado añade `:T2` para negociar telemetría y Opus.
El formato sin sufijo conserva la autenticación y PCM de versiones anteriores;
`:T1` negocia solo telemetría. La elección no elimina TLS ni la comprobación de
la huella. [Implementación de calidad y estadísticas](core-audio-settings.md).

## Tramas

Cabecera: 1 byte de tipo y 4 bytes de longitud big endian. Se aceptan únicamente las longitudes de la tabla antes de reservar memoria. PCM interleaved signed 16-bit little endian, 48 kHz. Las tramas de audio contienen como máximo 20 ms.

| Tipo | Contenido | Sentido |
|---|---|---|
| 1 | 2..1920 bytes, múltiplo de 2, PCM mono | Android → Windows |
| 2 | 4..3840 bytes, múltiplo de 4, PCM estéreo | Windows → Android |
| 3 | 1 byte: bit 0 micrófono Android, bit 1 audio Windows | Ambos |
| 4 | 32 bytes ASCII: secreto hexadecimal | Android → Windows, primera trama |
| 5 | Vacío: confirmación | Windows → Android |
| 6 | 36 bytes: secreto ASCII de 32 + capacidades uint32 big endian | Android → Windows, autenticación ampliada |
| 7 | 4 bytes: capacidades aceptadas uint32 big endian | Windows → Android |
| 8 / 9 | 8 bytes: ping / pong con identificador opaco | Ambos, solo con capacidad de telemetría |
| 10 / 11 | 9..1283 bytes: ID de flujo int64 big endian y paquete Opus | Voz / escritorio, solo con capacidad Opus |

Tipos, bits o longitudes desconocidos cierran la sesión. Tras autenticarse, cada receptor también rechaza tipos válidos en el sentido equivocado. Los permisos iniciales son cero y el estado efectivo es `local AND remoto`. Hay exactamente un escritor de tramas por extremo.

Las capacidades reconocidas son 1 (telemetría) y 2 (Opus). No se envía una
extensión sin negociación y se rechaza si llega sin autorización. PCM y Opus
pueden coexistir en sentidos diferentes. El motor trabaja a 48 kHz/PCM16; el
decoder Opus acepta 480 o 960 muestras por canal (10/20 ms). El ID de flujo
reinicia el decoder entre activaciones; el encoder descarta su bloque parcial
al pausar. El bitrate, complejidad y banda son ajustes del encoder de la fuente.

## Señales de vida y cierre

La alpha.2 repite la trama 3 cada segundo, aun sin cambios. Windows cancela una lectura completa sin terminar después de 10 segundos; Android usa un timeout de lectura de 10 segundos sin datos. Las escrituras que exceden 3 segundos provocan el cierre. La alpha.1 comparte el framing pero no manda estas señales: **actualiza los dos extremos a alpha.2**.

Los cambios de permiso tienen prioridad sobre las siguientes tramas de audio aún no enviadas. La red TCP no permite adelantar mensajes por delante de bytes que ya entraron al socket, por lo que también se aplica el apagado local directamente a los trabajadores de audio.

## Límites

La sesión básica sin extensiones no negocia códec ni lleva identificadores de
flujo en su PCM. La extensión Opus sí identifica sus activaciones. TCP puede
retener audio posterior si falta un segmento; el encoder Opus no resuelve esa
espera. Los contadores de generación invalidan colas y callbacks locales; no
pueden identificar todo el PCM antiguo que ya viaja por la red.

Android puede adaptar el búfer de AudioTrack a sus vaciados. No hay transporte
UDP, recuperación de datagramas ni corrección de deriva entre relojes. El RTT
por TLS no es una medición de latencia acústica de extremo a extremo. Mono PCM
usa 768 kbit/s y estéreo PCM 1536 kbit/s: ambas direcciones suman 2304 kbit/s de
muestras, más cabeceras y TLS. Son caudales de formato, no resultados medidos.
