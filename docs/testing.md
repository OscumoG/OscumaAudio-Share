# Pruebas y límites de la alpha.5

## Ejecutar las pruebas

Requisitos: .NET 8 SDK, JDK 17 o superior en PATH y bash (Git Bash sirve en Windows).

```sh
bash scripts/test-duplex.sh
```

El script compila las clases Java de producción sin Android, ejecuta las pruebas de niveles y estado del enlace Java, compila las mismas clases C# de sesión, preferencias y ADB usadas por Windows y conecta ambas implementaciones por TCP/TLS en loopback. Inyecta dispositivos de audio sintéticos y un ejecutor ADB simulado; no enciende el micrófono del ordenador ni requiere Android/WASAPI o un teléfono USB para esta suite. El cifrado, emparejamiento, tramas y trabajadores de sesión son los de producción.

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
- Niveles Java: rangos independientes, restablecimiento, valores guardados con tipo/rango incorrecto y lectura concurrente de instantáneas completas. La identidad al 100 % se comprueba con los 65536 valores posibles de PCM16; también se prueban silencio, atenuación, saturación y lecturas parciales sin alterar la cola no leída del búfer.
- Niveles C#: cambio del monitor sin reabrir su destino, independencia respecto al nivel enviado al teléfono y conservación del bloque original del micrófono. Incluye orden de muestras, saturación PCM16, silencio y rechazo de bloques incompletos.
- Preferencias Windows: lectura inicial, guardado y reemplazo, recuperación de valores inválidos, JSON malformado, esquema desconocido y archivo excesivo. Se comprueba la lista exacta de campos persistidos para excluir permisos de sesión, activación del monitor y secretos.
- Escucha del servidor limitada a `127.0.0.1` y sesión TLS C#/Java bidireccional real sobre esa dirección, verificando la restricción usada por el modo USB.
- Enlace Android sin framework: USB siempre elige loopback; LAN conserva la dirección manual; Wi-Fi Direct exige una dirección del grupo. Se prueban generaciones, callbacks tardíos, cancelación y comprobación del peer antes de adquirir o liberar la propiedad de un grupo.
- USB mediante ADB con ejecutor simulado: dispositivos autorizados/no disponibles, argumentos y selección por serie/transporte, creación y verificación, reutilización de mapeos existentes y conservación ante conflictos. También se cubren cambio de transporte al reconectar, cambio de destino, cancelación con resultado incierto y retirada limitada a un mapeo propio verificado.

La suite se ejecuta en CI sobre Windows para incluir Schannel en el intercambio con Java; también se ejecutó localmente en Linux. La compilación local Windows se realiza con `EnableWindowsTargeting`; no ejecuta la interfaz ni WASAPI. Las pruebas de niveles usan el procesamiento y la validación de producción, pero no ejecutan `SharedPreferences`, los controles de la Activity ni `AudioTrack.setVolume` en un teléfono. Las pruebas del enlace verifican las reglas de los helpers; no ejecutan emparejamiento WinRT, radios P2P, el ciclo de vida real de Android ni un cable USB.

## Compilación local y evidencia de CI

Para la alpha.5 se completaron localmente la compilación Windows con las proyecciones WinRT (**0 avisos y 0 errores**), `assembleDebug` de Android y la suite de sesiones TLS y nuevos helpers. `lintDebug` terminó con **0 errores y 40 avisos**. Estas comprobaciones no ejecutan la interfaz Windows ni prueban audio físico, Wi-Fi Direct o el túnel ADB en un teléfono.

| Revisión | Comprobación | Evidencia remota confirmada |
|---|---|---|
| `e2ae7db` · alpha.4 | Aplicaciones Windows y Android, incluida suite TLS Windows/Java | [Ejecución 47244766374 completada correctamente](https://github.com/OscumoG/OscumaAudio-Share/actions/runs/47244766374) |
| `e2ae7db` · alpha.4 | Pruebas nativas, controlador x64, InfVerif e Inf2Cat | [Ejecución 47244766296 completada correctamente](https://github.com/OscumoG/OscumaAudio-Share/actions/runs/47244766296); paquete de controlador sin firma de distribución |

La tabla conserva evidencia de la alpha.4. Para una descarga de la alpha.5, comprueba el SHA indicado en `VERSION.txt` de su paquete y el resultado de esa misma revisión en el workflow [Build Windows and Android](https://github.com/OscumoG/OscumaAudio-Share/actions/workflows/build.yml) y la [PR #1](https://github.com/OscumoG/OscumaAudio-Share/pull/1). Los resultados locales descritos arriba no sustituyen esa comprobación remota. Una compilación o un test con dispositivos sintéticos no valida la captura audible, el emparejamiento físico ni la instalación del controlador.

## Controlador e instalación

El proyecto [drivers/windows](../drivers/windows/README.md) tiene su propio workflow WDK y pruebas nativas del ring PCM. La preparación aplica cambios a una revisión fijada de SysVAD. Las pruebas del ring cubren bytes exactos, varios lectores, desbordamiento, silencio por falta de muestras e invalidación de generaciones; no cargan código kernel.

La alpha.5 no modifica el controlador ni su contrato: mantiene versión **0.1.0.4 y ABI 1**. La evidencia WDK previa no equivale a una validación del controlador instalado ni de los nuevos enlaces de red.

El harness `drivers/windows/tests/lifecycle_tests.py` extrae los cuerpos preparados de ambas funciones de asignación DMA y del destructor del stream. Los compila con g++ y ASan/UBSan usando sustitutos de las API de Windows. Los ocho casos de asignación correcta/fallida —incluidos MDL incompletos y errores de mapeo— y la comprobación de drenaje de callbacks antes de liberar el miniport pasaron localmente. Su ejecución también está incorporada al trabajo Linux del workflow del controlador. Prueba esos cuerpos de código; no ejecuta PortCls, IRQL, planificación concurrente real ni carga un controlador. Los comandos de preparación y ejecución están en [las instrucciones nativas](../drivers/windows/README.md).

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
| Niveles en vivo | Durante ambas direcciones, mover los cuatro niveles y restablecerlos | Los valores cambian sin reconectar; el restablecimiento deja los niveles locales al 100 % |
| Silencio y captura | Poner micrófono al 0 % y después apagar su interruptor | Al 0 % se envía silencio y la captura sigue; el interruptor libera el micrófono |
| Monitor independiente | Capturar la entrada propia desde otra app y variar el monitor de 0 a 100 % | Cambia solo la escucha local; la voz entregada a la otra app conserva su nivel |
| Preferencias | Cambiar niveles/ruta/puerto, cerrar y abrir; rotar Android durante una sesión | Se restauran preferencias válidas; una sesión nueva comienza apagada, sin monitor ni código guardados; rotar conserva el estado del servicio |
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
| Red local / USB compartido | Elegir la interfaz correcta y conectar por su IPv4 | Ambas direcciones funcionan sobre ese enlace; no se requiere depuración USB para compartir Internet por USB |
| Wi-Fi Direct | Crear en Windows, buscar/enlazar desde Android, confirmar y conectar audio | Windows es propietario del grupo; IPv4 real en ambos extremos; sin captura antes de activarla. Verificar también pérdida de grupo y cierre antes/después de iniciar audio |
| USB mediante ADB | Autorizar un teléfono por cable, prepararlo y probar retirada/reconexión | Sesión por loopback; otro teléfono o transporte exige preparación nueva; mapeos ajenos conservados. Comprobar también cierre con dispositivo desconectado |

Estos casos de hardware están pendientes, incluido Wi-Fi Direct nativo, que se ofrece como experimental. Todavía no se han medido latencia audible, deriva en sesiones largas, rendimiento energético ni compatibilidad con fabricantes/controladores. No se presentan las pruebas sintéticas como validación de hardware. Un búfer pequeño solicitado no garantiza una latencia equivalente. Consulta [cómo preparar cada conexión](connections.md) antes de realizar estas pruebas.
