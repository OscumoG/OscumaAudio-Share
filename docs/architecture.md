# Arquitectura
Windows es servidor, Android cliente. Ambos comparten la misma semántica del protocolo, pero usan las API de audio de su plataforma. El código no requiere un backend de nube.

- Windows/Program.cs: ventana, selección de dispositivos, configuración y autorización de ambas direcciones.
- Windows/Session.cs: servidor TLS, control de sesión, colas acotadas y adaptación WASAPI.
- Windows/Protocol.cs: serialización y validación independiente de la interfaz.
- Android/MainActivity.java: controles, permisos, ciclo de vida.
- Android/Session.java: cliente TLS, hilos de lectura, captura y reproducción.
- Android/Protocol.java: serialización y validación equivalente.

## Flujo
El cliente valida el certificado, presenta el secreto y recibe confirmación. Cada parte anuncia sus permisos. Solo si ambos habilitan una dirección, el origen abre el dispositivo de captura y el destino reproduce. Al deshabilitarla se descartan los paquetes pendientes y se detiene el dispositivo correspondiente; puede haber una pequeña cola ya entregada al hardware. No se usa el micrófono del PC.

## Pendientes
1. Validación real en Windows y Android: permisos, reconexión, desconexión, cable virtual, silencio y pruebas de carga.
2. Servicio foreground de Android con notificación y acción detener, y reconexión explícita.
3. Wi-Fi Direct nativo (APIs de Android y Windows; compatibilidad de adaptadores), descubrimiento y emparejamiento por QR.
4. USB nativo sin ADB o tethering; investigar compatibilidad con modos USB Android y controladores Windows.
5. Opus, transporte de baja latencia, jitter buffer adaptativo, sincronización, DSP y ajustes de audio.
6. Linux con PipeWire/PulseAudio; no se incluye en esta fase.
7. Instalador, APK firmado de producción, identidad persistente y revisión de seguridad.
