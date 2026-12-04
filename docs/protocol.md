# OAS1 — protocolo de transporte inicial
Una conexión TCP TLS por sesión, con un solo cliente. Puerto predeterminado 49821. El servidor crea un certificado efímero y un secreto de 128 bits. El código de emparejamiento contiene secreto hexadecimal de 32 caracteres, dos puntos, y huella SHA-256 del certificado de 64 caracteres. Android verifica exactamente la huella antes de enviar el secreto. No se debe compartir el código públicamente.

## Tramas
Cabecera: 1 byte de tipo + 4 bytes de longitud unsigned big endian. Payload máximo 3840 bytes. PCM interleaved signed 16-bit little endian a 48 kHz.

| Tipo | Payload | Sentido |
|---|---|---|
| 1 | 2..1920 bytes, múltiplo de 2, mono | Android -> Windows |
| 2 | 4..3840 bytes, múltiplo de 4, estéreo | Windows -> Android |
| 3 | 1 byte: bit 0 micrófono Android, bit 1 audio Windows | Ambos |
| 4 | 32 bytes ASCII del secreto hexadecimal | Android -> Windows, primera trama |
| 5 | vacío | Windows -> Android, confirmación de autenticación |

Bits desconocidos y longitudes inválidas son errores. El estado inicial de los dos permisos es cero. La máscara efectiva es AND de la máscara local y la remota. No se capturan ni reproducen datos cuando la dirección correspondiente no está activa. Las colas de audio son acotadas; se descarta audio antiguo cuando se saturan.

La primera versión usa TCP (puede sufrir head-of-line blocking); no hay Opus, timestamps, sincronización de relojes, control de deriva ni negociación de formatos. Versionar el protocolo antes de cambiar el framing. No es una medición de latencia.
