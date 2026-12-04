# Cambios

## 0.1.0-alpha.4

- Android: ganancia del micrófono de 0 a 200 % y volumen del audio PC de 0 a 100 %, con porcentajes visibles, cambios en vivo y restablecimiento al 100 %.
- Windows: nivel de envío del PC y volumen del monitor independientes, de 0 a 100 %. El monitor conserva intactas las muestras entregadas al micrófono propio.
- Preferencias locales de niveles, dispositivos, puerto y modo de captura en Windows; niveles Android conservados al salir o recrear la pantalla. No se restauran autorizaciones de transmisión, activación del monitor ni códigos de emparejamiento.
- PCM16 con saturación al amplificar, validación de rangos y rechazo de ajustes dañados. Un nivel del 0 % silencia la señal; apagar la dirección sigue siendo la acción que libera la captura.
- **Actualizar dispositivos** renueva las salidas disponibles y la detección del micrófono, conservando la selección cuando sigue disponible.
- Pruebas Java/C# de niveles en vivo, independencia del monitor y persistencia, añadidas a la suite de sesiones TLS bidireccionales reales con dispositivos sintéticos.
- Ajustes de compilación WDK y ciclo de vida del stream nativo: comprobación de asignaciones DMA incompletas y fallos de mapeo, y drenaje de callbacks antes de liberar recursos. Harness de los cuerpos preparados con API sustituidas y sanitizadores; la compilación WDK y la validación en hardware se verifican por separado.
- Primer paquete x64 del controlador generado con WDK en Windows, con InfVerif e Inf2Cat aprobados y hashes del manifiesto verificados. Es un paquete de desarrollo sin firma de distribución.

**Estado de validación:** [detalle de pruebas y CI](docs/testing.md). Se mantiene pendiente el paquete de controlador firmado y validado en Windows.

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
