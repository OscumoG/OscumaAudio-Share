# Concentus — Opus administrado

Origen: <https://github.com/lostromb/concentus>

Revisión de las fuentes Java: `9edc8dcd3ae9f3fa4793c03ff3caeaec1add42c5`.
Se conservan sin modificar los 124 archivos de
`Java/Concentus/src/main/java/org/concentus` en `java/org/concentus`, incluidos sus
avisos de copyright y sus terminadores de línea originales.

Windows utiliza el paquete NuGet `Concentus` **2.2.2**, con selección explícita
del encoder/decoder administrado. No se distribuyen los binarios Opus nativos
que también existen en el repositorio upstream.

La licencia upstream íntegra se conserva en
[`docs/licenses/Concentus-LICENSE.txt`](../../docs/licenses/Concentus-LICENSE.txt)
y se incluye en los paquetes Windows y Android. Es una licencia permisiva de
estilo BSD con cláusula de no respaldo; no debe describirse como MIT. Los
titulares incluyen Xiph.Org Foundation, Skype, CSIRO, Microsoft y los autores
enumerados en el aviso.

[`upstream.lock.json`](upstream.lock.json) fija el commit, la dependencia NuGet,
el hash de la licencia y el SHA-256 exacto de cada archivo Java. Los wrappers de
OscumaAudio (`AudioPacketEncoder`/`AudioPacketDecoder` y `OpusWireCodec`) están
separados de esas fuentes. Los wrappers delimitan paquetes, agrupan PCM,
reinician el estado al cambiar la activación y validan los ajustes antes de
llamar al códec.

Las pruebas `JavaOpusCodecTest`, `OpusCodecTests` y `DuplexIntegration` ejercitan
los códecs reales y el intercambio C#↔Java. No se sustituye la compresión por un
simulador ni por una opción visual.
