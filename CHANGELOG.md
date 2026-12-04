# Cambios

## 0.1.0-alpha.3

- Audio PC → Android independiente de cualquier destino de micrófono, mediante captura WASAPI directa y sin salida virtual.
- Entrada propia OscumaAudio Microphone: código de controlador PortCls/WaveRT derivado de SysVAD, limitado a captura, con ring PCM acotado, silencio por falta de audio y cursores independientes por cliente.
- Puente Windows con detección por identificador de hardware y contrato KS versionado, exclusión de productores mediante token/PID y cierre explícito de la entrada.
- Monitor de voz separado, opcional y apagado por defecto. El modo simultáneo con entrada propia no exige dos salidas físicas en Windows 10 cuando el monitor está apagado.
- Interfaz con detección del micrófono, estado de disponibilidad y acceso al instalador solo cuando existe el paquete requerido.
- Instalador para un futuro paquete firmado: valida hashes, pertenencia al catálogo e identidad, crea la instancia raíz y comunica errores o reinicio pendiente.
- Proyecto y workflow WDK separados de la aplicación, con fuentes upstream fijadas; artefactos del controlador sin firma separados de los paquetes de las apps.
- Pruebas de rutas, ABI del micrófono, ring nativo e integridad del paquete del instalador; se conserva la suite de sesiones TLS C#/Java.

**Límite de esta entrega:** aún no incluye un controlador firmado y probado en hardware. El código de la entrada y su puente no se presentan como un micrófono ya instalable. Las apps conservan escucha PC → Android y monitorización explícita de la voz.

## 0.1.0-alpha.2

- Micrófono y audio del PC simultáneos con controles independientes y botón para activar ambos.
- Separación de captura, reproducción y red para que una escritura bloqueada no retenga el audio de la otra dirección ni su apagado.
- Generaciones por dirección para descartar colas de una activación anterior, señales de vida y tiempos límite de red.
- Captura Windows con exclusión del propio proceso en sistemas compatibles, para permitir compartir una salida sin retorno digital directo.
- Android: servicio en primer plano, sesión durante bloqueo/cambio de app, notificación para desconectar y reducción de eco opcional.
- Interfaces de audio inyectables y pruebas de interoperabilidad entre las sesiones C# y Java.
- Corrección del paso de instalación del SDK Android en CI.

## 0.1.0-alpha.1

Primera base Windows/Android: interfaz, WASAPI, AudioRecord/AudioTrack, TLS con emparejamiento y protocolo PCM OAS1. La sesión Android terminaba al salir de la Activity.
