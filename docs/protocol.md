# OAS1 — transporte local de audio

Una conexión TCP TLS por sesión, con un solo cliente. Puerto predeterminado 49821. El servidor crea un certificado por arranque y un secreto de 128 bits. El código contiene 32 caracteres hexadecimales de secreto, `:`, y 64 caracteres de huella SHA-256 del certificado. Android comprueba la huella y la validez del certificado antes de enviar el secreto. No guardes ni compartas el código públicamente.

## Tramas

Cabecera: 1 byte de tipo y 4 bytes de longitud big endian. Se aceptan únicamente las longitudes de la tabla antes de reservar memoria. PCM interleaved signed 16-bit little endian, 48 kHz. Las tramas de audio contienen como máximo 20 ms.

| Tipo | Contenido | Sentido |
|---|---|---|
| 1 | 2..1920 bytes, múltiplo de 2, PCM mono | Android → Windows |
| 2 | 4..3840 bytes, múltiplo de 4, PCM estéreo | Windows → Android |
| 3 | 1 byte: bit 0 micrófono Android, bit 1 audio Windows | Ambos |
| 4 | 32 bytes ASCII: secreto hexadecimal | Android → Windows, primera trama |
| 5 | Vacío: confirmación | Windows → Android |

Tipos, bits o longitudes desconocidos cierran la sesión. Tras autenticarse, cada receptor también rechaza tipos válidos en el sentido equivocado. Los permisos iniciales son cero y el estado efectivo es `local AND remoto`. Hay exactamente un escritor de tramas por extremo.

## Señales de vida y cierre

La alpha.2 repite la trama 3 cada segundo, aun sin cambios. Windows cancela una lectura completa sin terminar después de 10 segundos; Android usa un timeout de lectura de 10 segundos sin datos. Las escrituras que exceden 3 segundos provocan el cierre. La alpha.1 comparte el framing pero no manda estas señales: **actualiza los dos extremos a alpha.2**.

Los cambios de permiso tienen prioridad sobre las siguientes tramas de audio aún no enviadas. La red TCP no permite adelantar mensajes por delante de bytes que ya entraron al socket, por lo que también se aplica el apagado local directamente a los trabajadores de audio.

## Límites

OAS1 no negocia formato/códec, no lleva timestamps ni número de generación dentro de las tramas y usa TCP, que puede retener audio posterior si falta un segmento. Los contadores de generación de las apps invalidan colas y callbacks locales; no pueden identificar todo el audio antiguo que ya viaja por la red.

No hay Opus, jitter buffer adaptativo, control de deriva entre relojes ni mediciones de latencia de extremo a extremo. Mono PCM usa 768 kbit/s y estéreo PCM 1536 kbit/s: ambas direcciones suman 2304 kbit/s de muestras, más cabeceras y TLS. Estos valores son caudales de formato, no resultados medidos.
