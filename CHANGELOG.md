# Cambios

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
