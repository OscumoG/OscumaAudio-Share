# Pruebas y límites de la alpha.2

## Ejecutar las pruebas

Requisitos: .NET 8 SDK, JDK 17 o superior en PATH y bash (Git Bash sirve en Windows).

```sh
bash scripts/test-duplex.sh
```

El script compila las clases Java de producción sin Android, compila las mismas clases C# de sesión usadas por Windows y conecta ambas implementaciones por TCP/TLS en loopback. Inyecta dispositivos de audio sintéticos; no enciende el micrófono del ordenador ni requiere Android/WASAPI para esta suite.

Para solo las validaciones C#:

```sh
dotnet run --project tests/ProtocolSmoke.csproj
```

## Cobertura ejecutada

- Audio mono Android → Windows y estéreo Windows → Android al mismo tiempo, validando bytes y orden de las muestras.
- Conexión inicial sin abrir captura ni reproducción y las 16 combinaciones de permisos locales/remotos.
- Apagado independiente de cada dirección desde ambos extremos, liberando únicamente sus dispositivos.
- Encendido/apagado rápido, rechazo de callbacks de una generación anterior y colas acotadas.
- Micrófono sintético sin muestras y salida sintética temporalmente no disponible, mientras la otra dirección sigue avanzando.
- Escritura TLS bloqueada por un receptor que deja de leer: se verifica el bloqueo con una escritura pendiente y un contador de envíos detenido, mientras el otro sentido sigue entregando PCM. Desactivar audio PC libera su captura en menos de 500 ms en la prueba sintética, independientemente de la escritura de red.
- Escrituras parciales en la salida de audio.
- Conexión pausada durante más de 10 segundos, mantenida por señales de vida.
- Desconexión iniciada en cada extremo, liberación de todos los dispositivos y apertura de una sesión nueva.
- Rechazo de secreto o huella de certificado incorrectos antes de abrir dispositivos.
- Tramas truncadas, tipos/bits desconocidos y longitudes inválidas, negativas o excesivas.

La suite se ejecuta en CI sobre Windows para incluir Schannel en el intercambio con Java; también se ejecutó localmente en Linux. La compilación local Windows se realiza con `EnableWindowsTargeting`; no ejecuta la interfaz ni WASAPI.

## Comprobar en hardware

| Caso | Pasos | Resultado esperado |
|---|---|---|
| Recepción sola | Denegar permiso de micrófono, activar solo audio PC en ambos | Se escucha el PC; indicador de captura Android apagado |
| Micrófono solo | Autorizar micrófono, activar solo esa dirección | Voz en el destino elegido en Windows |
| Ambas | Activar ambas, reproducir música y hablar | Música en Android y voz en el destino de Windows simultáneamente |
| Interruptores | Apagar alternativamente cada dirección | La otra continúa; se libera la dirección apagada |
| Windows 11 | Usar captura sin retorno propio y el mismo destino de reproducción | No hay retorno digital directo de la propia app |
| Windows 10 | Captura y destino de micrófono distintos | Ambas funcionan; una ruta que se realimenta queda bloqueada |
| Otra aplicación | Enviar a cable virtual y elegirlo como entrada en la app | El micrófono del teléfono llega a la app |
| Segundo plano | Bloquear, rotar y cambiar de app Android | La sesión sigue; controles reflejan el estado al volver |
| Detener | Acción de la notificación y quitar de recientes | Conexión cerrada, micrófono liberado |
| Caída de red | Cortar Wi-Fi o desconectar USB durante transmisión | Se detiene por error/timeout; no queda captura indefinida |
| Eco | Auriculares; luego AEC opcional según dispositivo | Evaluar el efecto, sin asumir supresión garantizada |
| Wi-Fi/USB | LAN, tethering USB y ADB reverse | Validar cada enlace por separado; no atribuir Wi-Fi Direct nativo |

Todavía no se han medido latencia audible, deriva en sesiones largas, rendimiento energético ni compatibilidad con fabricantes/controladores. No se presentan las pruebas sintéticas como validación de hardware. Un búfer pequeño solicitado no garantiza una latencia equivalente.
