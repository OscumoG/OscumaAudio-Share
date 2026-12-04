# Pruebas y límites de la alpha.3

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
- Rutas independientes: audio PC sin controlador ni destino de voz; micrófono propio sin salida virtual; ambas direcciones en Windows 10 con monitor apagado; detección de retorno solo cuando el monitor está activo.
- Contrato KS con fixtures binarios: GUID, versión, formato, tamaños, token no nulo, bits desconocidos y PCM acotado. Se prueba el serializador real del puente; no se simula la detección de un controlador instalado.
- Manifiesto del instalador: nombres exactos, hashes inválidos, archivos ausentes y modificación de INF, SYS o CAT. Las pruebas usan la misma validación de archivos que el instalador y no invocan instalación ni API criptográficas de Windows.

La suite se ejecuta en CI sobre Windows para incluir Schannel en el intercambio con Java; también se ejecutó localmente en Linux. La compilación local Windows se realiza con `EnableWindowsTargeting`; no ejecuta la interfaz ni WASAPI.

## Controlador e instalación

El proyecto [drivers/windows](../drivers/windows/README.md) tiene su propio workflow WDK y pruebas nativas del ring PCM. La preparación aplica cambios a una revisión fijada de SysVAD. Las pruebas del ring cubren bytes exactos, varios lectores, desbordamiento, silencio por falta de muestras e invalidación de generaciones; no cargan código kernel.

Compilar la aplicación, el helper o el ring no demuestra que un `.sys` funcione. La compilación WDK y la validación del INF se comprueban por separado en Windows. Sus artefactos se identifican como **sin firma** y no se incluyen como controlador instalable en el paquete de la app.

Pendiente en un equipo Windows autorizado: firma de distribución, pertenencia al catálogo bajo la política de Windows, instalación/actualización con SetupAPI, enumeración KS, apertura de captura desde otra app, suspensión/reanudación, varios clientes, desconexión y cierre abrupto del productor. El instalador conserva la política de ejecución de PowerShell; la distribución final necesita un instalador firmado o incorporar el helper a un ejecutable firmado.

## Comprobar en hardware

| Caso | Pasos | Resultado esperado |
|---|---|---|
| Recepción sola | Denegar permiso de micrófono, activar solo audio PC en ambos | Se escucha el PC; indicador de captura Android apagado |
| Controlador ausente | Iniciar sin paquete del micrófono y activar audio PC | Audio PC disponible; micrófono del sistema marcado como no disponible |
| Micrófono solo | Instalar paquete firmado, autorizar micrófono, activar solo esa dirección | Voz en OscumaAudio Microphone; no se reproduce por los altavoces |
| Ambas | Con el controlador, activar ambas, reproducir música y hablar | Música en Android y voz en la entrada de Windows simultáneamente |
| Interruptores | Apagar alternativamente cada dirección | La otra continúa; se libera la dirección apagada |
| Windows 11 | Activar el monitor y captura con exclusión de OscumaAudio | No hay retorno digital directo del monitor |
| Windows 10 | Micrófono propio y monitor apagado, una sola salida física | Ambas direcciones no exigen dispositivos de salida distintos |
| Monitor en Windows 10 | Monitor y captura del mismo dispositivo sin exclusión | Se explica y bloquea la combinación que se realimentaría |
| Otra aplicación | Elegir OscumaAudio Microphone como entrada | La voz del teléfono llega a la app, sin cable de reproducción intermedio |
| Varios clientes | Dos apps capturan la entrada propia | Ambas reciben la voz, sin dividirse los bloques de PCM |
| Productor detenido | Apagar micrófono o cerrar proceso Windows | Silencio, sin tono de prueba ni reproducción de una cola anterior |
| Segundo plano | Bloquear, rotar y cambiar de app Android | La sesión sigue; controles reflejan el estado al volver |
| Detener | Acción de la notificación y quitar de recientes | Conexión cerrada, micrófono liberado |
| Caída de red | Cortar Wi-Fi o desconectar USB durante transmisión | Se detiene por error/timeout; no queda captura indefinida |
| Eco | Auriculares; luego AEC opcional según dispositivo | Evaluar el efecto, sin asumir supresión garantizada |
| Wi-Fi/USB | LAN, tethering USB y ADB reverse | Validar cada enlace por separado; no atribuir Wi-Fi Direct nativo |

Todavía no se han medido latencia audible, deriva en sesiones largas, rendimiento energético ni compatibilidad con fabricantes/controladores. No se presentan las pruebas sintéticas como validación de hardware. Un búfer pequeño solicitado no garantiza una latencia equivalente.
