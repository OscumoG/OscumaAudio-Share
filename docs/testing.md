# Pruebas y límites: Windows y Android alpha.13

## Selector de entradas de micrófono · alpha.13

`MicrophoneDestinationTests` ejercita el resolvedor de producción con catálogos
sintéticos de entradas y salidas separados: Steam Streaming Microphone localizado
y renombrado, VB-CABLE base y variantes A/B/C/D, entradas físicas, extremos
ausentes y asociaciones ambiguas. La migración de un render guardado exige una
única entrada reconocida y nunca reemplaza una captura guardada por otro destino.
Estas pruebas verifican la decisión de ruta, sin abrir WASAPI ni un controlador.

La suite de navegador ejecuta los archivos reales de `ui/` con el puente nativo
simulado. El catálogo incluye las salidas de Steam/Realtek y CABLE Input en la
captura del PC, y las entradas Steam/Realtek y CABLE Output en el destino del
micrófono. Comprueba la lista exacta de entradas, el envío exclusivo del ID de
captura `existingMicrophoneId`, selección vacía, limpieza de una selección nula
procedente del host y el bloqueo independiente de cada canal. No expone un campo
seleccionable para el render interno `existingDeviceId`.

El selector y el emparejamiento interno son comprobaciones distintas: un
micrófono físico o un bus de mezclador puede enumerarse correctamente sin una
ruta compatible para recibir voz. Tampoco basta con que coincidan marcas o un
contenedor de dispositivo. Las comprobaciones no demuestran captura audible en
Discord, funcionamiento real de Steam/VB-CABLE ni continuidad al desconectar un
driver; esos casos permanecen en la matriz de hardware al final de este documento.

### Comprobaciones de esta corrección

La compilación Release de Windows con .NET 8 SDK 8.0.428 terminó sin errores ni
advertencias en Linux con Windows targeting. Pasaron las 19 secciones C# y la
suite de navegador completa, incluidos los casos de importación que borran una
entrada y la migración que conserva por separado captura y reproducción.
También se verificaron las fuentes vendorizadas, licencias y assets locales.

El instalador de esta entrega se genera localmente con NSIS 3.11 a partir de una
publicación autocontenida win-x64. Esta revisión todavía no ejecutó el instalador
ni WASAPI en Windows real. La suite Java↔C# completa, Android y los casos nativos
del instalador permanecen pendientes del workflow de esta revisión.

## Lectura del QR · alpha.12

La actividad genérica de JourneyApps imponía orientación horizontal. Su marco
predeterminado podía quedar rectangular y el decodificador recortaba la imagen a
ese mismo marco. El lector ya aceptaba QR, pero la presentación parecía la de un
código de barras. La actividad de emparejamiento ahora solicita orientación
vertical y comparte un marco cuadrado adaptable entre la guía y el recorte real.
Conserva la gestión de permisos y del ciclo de vida de cámara de JourneyApps.

Los once casos de `QrCaptureActivityTest` comprueban permisos y liberación de la
cámara, cancelación ante callbacks tardíos, orientación, foco admitido por el
dispositivo y geometría de la guía. Un PNG real del QR anterior, con credenciales
sintéticas, atraviesa el recorte calculado por `CameraPreview`, `SourceData` y el
decodificador configurado por la actividad para rotaciones 0/90/180/270 grados,
tanto en disposición vertical como horizontal. Otro caso rechaza Code128 para
verificar que el lector sigue limitado a QR. Sumados a los siete casos de sesión
recordada, se ejecutan dieciocho pruebas Android bajo Robolectric.

El QR anterior de alpha.11 se decodificó correctamente en ocho capturas nítidas
del navegador; no se reprodujo un símbolo corrupto ni un URI incompatible.
Su tamaño y margen sí podían mejorarse: el margen CSS equivalía a unos 3,25
módulos, mientras que el nuevo SVG incluye cuatro módulos blancos por cada lado.
Este margen corresponde a la [zona libre especificada por DENSO WAVE](https://www.qrcode.com/en/howto/code.html).
La ventana amplia muestra un QR de 366 px, frente a 220 px antes. El tamaño se
ajusta a la ventana y a su escala de pantalla sin deformar los módulos.

La prueba de interoperabilidad captura los píxeles del botón **Mostrar QR** real
con Chromium. No reemplaza el generador ni inyecta un resultado de escaneo.
ZXing Core 3.4.1, la dependencia de la aplicación Android, detecta y decodifica
esos PNG; después `PairingRequest` comprueba los campos de emparejamiento.
Se cubren LAN, Wi-Fi Direct y USB, ventanas de 320/390/768/1280 px y escalas de
pantalla 1 y 2. Los ocho casos usan códigos y huellas sintéticos.

El job de interfaz guarda las imágenes; Android las recibe y ejecuta:

```sh
OAS_QR_FIXTURES_DIR=.tests-out/qr-images node tests/web-interface.test.cjs
python3 scripts/check-qr-images.py .tests-out/qr-images
```

El segundo comando requiere que Gradle ya haya resuelto la dependencia ZXing y
que el JDK esté disponible. Respeta `GRADLE_USER_HOME` y `JAVA_HOME`; admite
`--zxing-jar` si el JAR está en otro directorio. No descarga imágenes ni utiliza
servicios de reconocimiento externos. La suite web comprueba además contraste,
margen completo, tamaño cuadrado, DPI 1/1,25/2 y que mostrar el QR no conecte ni
active audio. El reconocimiento desde una cámara, los reflejos y el enfoque de
cada teléfono siguen requiriendo una comprobación física.


## Reanudación, segundo plano y rutas · alpha.11

La suite de Windows verifica identidad TLS estable entre dos servidores,
secreto incorrecto rechazado, almacenamiento cifrado, datos dañados, escritura
atómica y rotación del emparejamiento. El protector DPAPI real se comprueba
cuando la suite corre en Windows; en Linux se usa un protector autenticado
inyectado. Las conexiones TLS utilizan el código de producción.

Las pruebas de rutas comprueban la migración local al endpoint WASAPI, la
preservación de preferencias y la selección avanzada posterior. Los selectores
usan las autorizaciones locales de cada canal: cambiar el destino del micrófono
con el audio del PC activo no activa la voz. Cada apertura conserva su ruta.
Seis escenarios de SessionRoutingTests ejercitan el servidor TLS real con
aperturas de captura/reproducción retenidas: fallo cancelado, éxito tardío
liberado y fallo vigente propagado. La otra dirección sigue transportando audio.

Android incluye siete pruebas de reanudación bajo Robolectric para autenticación,
permisos, pausa, desconexión, notificación y permanencia en segundo plano, además
de la cobertura del escáner QR. Una prueba JVM adicional utiliza el cifrado
AES-GCM de producción para comprobar IV distintos, alteraciones y clave errónea.
Estas pruebas no sustituyen Android Keystore, micrófonos o restricciones de
batería en teléfonos físicos.

El navegador ejecuta los archivos empaquetados y comprueba los selectores
independientes por canal, cierre a bandeja, petición de segundo plano, conexión
con código vacío para un PC recordado y confirmación al olvidar. Conserva la
cobertura de las siete páginas a tamaños de teléfono/escritorio y texto al 125 %.

La causa de la duplicación con TruckAudioSim se basa en el alcance documentado
de process loopback y la configuración de dos endpoints del programa. El
arreglo selecciona el endpoint WASAPI de salida. La comprobación auditiva con
TruckAudioSim, hardware real y la configuración concreta del usuario queda
pendiente; no se afirma haber medido ni escuchado ese equipo.

## Corrección del escáner Android alpha.10

El APK distribuido de alpha.9 contenía referencias a AndroidX, pero ninguna
definición de esas clases. El POM publicado por JourneyApps 4.3.0 solo declara
ZXing Core y omite sus dependencias de implementación AndroidX. El código real
de `CaptureManager.openCameraWithPermission()` llama a `ContextCompat` al
reanudar el escáner, incluso si el permiso de cámara ya está concedido.

Se reprodujo `NoClassDefFoundError: androidx/core/content/ContextCompat`
ejecutando ese método del AAR real con el classpath incompleto de alpha.9.
Esta reproducción aísla el enlace de clases en JVM; no utiliza una cámara física.
Además, las dos pruebas iniciales de `CaptureActivity` bajo Robolectric con
Android 14/API 34 y recursos reales fallaron con el mismo error en
`CaptureManager.openCameraWithPermission()` al ejecutar `onResume()`.
La solución declara las dependencias AndroidX en la aplicación.

`scripts/check-android-qr-apk.py` inspecciona las **definiciones** de todos los
DEX del APK, no solo sus referencias. El APK alpha.9 entregado falla por cinco
clases ausentes: `ContextCompat`, `ActivityCompat`, `Fragment`,
`FragmentActivity` y `ActivityResultContract`. Esta comprobación se ejecuta
en CI sobre el mismo archivo que se publica como artefacto.

Las pruebas Android de `QrCaptureActivityTest` ejecutan la actividad real de
JourneyApps con recursos Android bajo Robolectric. Son complementarias al
análisis del APK: las dependencias de pruebas pueden añadir clases a su propio
classpath que no forman parte de la aplicación distribuida. El reconocimiento
óptico, la vista previa y el comportamiento de la cámara de cada fabricante
requieren comprobación en un teléfono.

Con las dependencias corregidas pasan los cinco casos de Android 14/API 34:
inflado y petición de permiso, cancelación, denegación con explicación,
permiso concedido con liberación al pausar y devolución de un resultado QR
sintético por el callback real del escáner hasta `PairingRequest`.

```sh
gradle -p android :app:testDebugUnitTest :app:assembleDebug :app:lintDebug --no-daemon
python scripts/check-android-qr-apk.py android/app/build/outputs/apk/debug/app-debug.apk
```

Android alpha.10 conserva la compatibilidad con Windows alpha.9. Escanear
solo prepara los datos; conectar y habilitar cada canal siguen siendo acciones
explícitas del usuario.

## Validación de alpha.9

La nueva suite ejecuta el DSP, los encoders/decoders PCM/Opus y sesiones TLS
reales entre C# y Java con dispositivos de audio sintéticos. Se comprueban la
autenticación original y ampliada, el rechazo de extensiones no negociadas,
el RTT, la continuidad del micrófono bajo contrapresión y el apagado
independiente de los canales. Las pruebas de DSP usan tonos para verificar
respuesta de EQ/paso alto, continuidad de filtros, dinámica, saturación,
estéreo y bypass exacto. Las de Opus verifican muestras, duración, señal,
fragmentos descartados al pausar e interoperabilidad entre ambas bibliotecas.

Los puentes y preferencias tienen pruebas de origen, rutas, campos/rangos,
importaciones sin permisos/secretos, QR, identidad de procesos, inicio con
Windows y escritura/finalización de archivos WAV sin sobrescritura. El
inventario de fuentes Concentus y QR tiene hashes fijados y licencias verificadas.

El navegador ejecuta **los archivos de `ui/` que se empaquetan** con un puente
nativo de prueba. Comprueba las órdenes de ambos hosts, máscaras de canales,
DSP por fuente, límites de Opus, perfiles/tema, texto no ejecutable procedente
de nombres de dispositivos y QR. Verifica las siete secciones a anchos 320, 390,
768 y 1280 px, en ambas plataformas, con texto al 125 % y con fuentes de
métricas diferentes (sistema y DejaVu Sans). También retrasa las
respuestas nativas para comprobar que una segunda pulsación no vuelva a
activar un canal a partir de una máscara antigua; Pausar todo sigue disponible.
No se simula una conexión física en la vista de diseño.

Comandos de verificación:

```sh
bash scripts/test-duplex.sh
python scripts/verify-vendored.py
python -m unittest discover -s tests -p 'test_installer_payload.py' -v
dotnet build windows/OscumaAudioShare.csproj -c Release
gradle -p android :app:assembleDebug :app:lintDebug --no-daemon
npm ci --prefix tests/web --ignore-scripts
node tests/web/node_modules/playwright/cli.js install --with-deps chromium --only-shell
node tests/web-interface.test.cjs
```

Para usar un navegador de pruebas ya instalado, `OAS_BROWSER_EXECUTABLE` admite
su ruta. Los archivos de Playwright pertenecen únicamente a las pruebas y no
se incluyen en EXE/APK. El workflow tiene trabajos de interfaz, Windows e
Android; el paquete Windows se publica después de la instalación/desinstalación
real, que ahora también verifica la propiedad de la entrada de inicio automático.

La compilación local Windows pasó con 0 advertencias y 0 errores; Android pasó
assembleDebug y lintDebug. La validación nativa del instalador corresponde al
CI Windows. Las pruebas de navegador no ejecutan el contenedor WebView2 de
Windows ni la WebView de un teléfono físico. Tampoco certifican la cámara,
WASAPI, AudioTrack, AEC/NS/AGC del fabricante, dispositivos virtuales, radios
Wi-Fi Direct, USB o latencia acústica. Las secciones siguientes conservan la
evidencia y los casos de hardware de versiones anteriores.

## Ejecutar las pruebas

Requisitos: .NET 8 SDK, JDK 17 o superior en PATH y bash (Git Bash sirve en Windows).

```sh
bash scripts/test-duplex.sh
```

El script compila las clases Java de producción sin Android, ejecuta las pruebas de niveles y estado del enlace Java, compila las mismas clases C# de sesión, preferencias, composición de destinos y ADB usadas por Windows y conecta ambas implementaciones por TCP/TLS en loopback. Inyecta dispositivos de audio sintéticos y un ejecutor ADB simulado; no enciende el micrófono del ordenador ni requiere Android/WASAPI o un teléfono USB para esta suite. El cifrado, emparejamiento, tramas y trabajadores de sesión son los de producción.

Para solo las validaciones C#:

```sh
dotnet run --project tests/ProtocolSmoke.csproj
```

## Integración de Audio Share (alpha.7)

La captura Windows y reproducción Android incluyen ports atribuidos de Audio Share v0.3.4; [procedencia y mapa de archivos](audio-share-integration.md). La suite usa el convertidor y el bombeo de paquetes de producción, además de las opciones de reproducción y control de efectos Android sin framework. No presenta esas pruebas como una ejecución de los dispositivos físicos.

- Conversión de formatos PCM/float, canales, continuidad entre bloques, resampling y límites de salida hacia OAS1.
- Silencio WASAPI, liberación de paquetes y cancelación a través de una fuente de captura sintética.
- Tamaño y alineación del búfer Android, valores persistidos inválidos y manejo de efectos no disponibles o fallidos.
- Sesiones TLS C#/Java dúplex, escrituras parciales y cambios independientes de ambas direcciones sobre las implementaciones existentes.
- Compilación/lint Android y comprobación byte a byte de licencia y atribución dentro del APK. El instalador Windows exige los avisos de Audio Share y WDL en su payload.

La validación local de alpha.7 completó la compilación Windows Release con **0 avisos y 0 errores**, la suite TLS completa y `assembleDebug`/`lintDebug` de Android (**0 errores, 50 avisos de lint**). También se compararon los dos assets de licencia con sus fuentes y se verificó la firma del APK.

Para el resultado de la revisión entregada, usa el SHA de `VERSION.txt` y la evidencia de esa revisión en la [PR #1](https://github.com/OscumoG/OscumaAudio-Share/pull/1). La apertura real de endpoints, la latencia audible, los efectos OEM y el audio prolongado quedan para pruebas con PC/teléfono.

## Cobertura de la suite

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
- Rutas independientes: audio PC sin controlador ni destino de voz; micrófono propio sin salida virtual; ambas direcciones en Windows 10 con monitor apagado. El modo existente exige su propio ID, no cae a KS ni al monitor y no se presenta como una entrada de sistema verificada por el mero nombre del endpoint.
- Retorno directo: se bloquea el modo simultáneo si la captura del PC coincide con el cable o con el monitor, salvo exclusión de proceso. Un cable y monitor en el mismo destino se rechazan incluso con exclusión. Configuraciones de voz inactivas no bloquean escuchar únicamente el PC.
- Composición `MicrophonePlayback` de producción con destinos sintéticos: apertura solo del endpoint elegido, entrega de PCM sin alterar al cable, nivel del monitor independiente y modificable sin reabrir dispositivos. Incluye rechazo antes de abrir destinos para rutas inválidas, conservación del error de apertura, cierre de lo ya abierto si falla el monitor, cierre de todos los destinos aunque uno falle y descarte de escrituras después del cierre.
- Contrato KS con fixtures binarios: GUID, versión, formato, tamaños, token no nulo, bits desconocidos y PCM acotado. Se prueba el serializador real del puente; no se simula la detección de un controlador instalado.
- Manifiesto del instalador: nombres exactos, hashes inválidos, archivos ausentes y modificación de INF, SYS o CAT. Las pruebas usan la misma validación de archivos que el instalador y no invocan instalación ni API criptográficas de Windows.
- Niveles Java: rangos independientes, restablecimiento, valores guardados con tipo/rango incorrecto y lectura concurrente de instantáneas completas. La identidad al 100 % se comprueba con los 65536 valores posibles de PCM16; también se prueban silencio, atenuación, saturación y lecturas parciales sin alterar la cola no leída del búfer.
- Niveles C#: cambio del monitor sin reabrir su destino, independencia respecto al nivel enviado al teléfono y conservación del bloque original del micrófono. Incluye orden de muestras, saturación PCM16, silencio y rechazo de bloques incompletos.
- Preferencias Windows: lectura inicial, guardado y reemplazo, recuperación de valores inválidos, JSON malformado, esquema desconocido y archivo excesivo. Se comprueba la lista exacta de campos persistidos para excluir permisos de sesión, activación del monitor y secretos.
- Escucha del servidor limitada a `127.0.0.1` y sesión TLS C#/Java bidireccional real sobre esa dirección, verificando la restricción usada por el modo USB.
- Enlace Android sin framework: USB siempre elige loopback; LAN conserva la dirección manual; Wi-Fi Direct exige una dirección del grupo. Se prueban generaciones, callbacks tardíos, cancelación y comprobación del peer antes de adquirir o liberar la propiedad de un grupo.
- USB mediante ADB con ejecutor simulado: dispositivos autorizados/no disponibles, argumentos y selección por serie/transporte, creación y verificación, reutilización de mapeos existentes y conservación ante conflictos. También se cubren cambio de transporte al reconectar, cambio de destino, cancelación con resultado incierto y retirada limitada a un mapeo propio verificado.

La suite se ejecuta en CI sobre Windows para incluir Schannel en el intercambio con Java; también se ejecutó localmente en Linux. La compilación local Windows se realiza con `EnableWindowsTargeting`; no ejecuta la interfaz ni WASAPI. Las pruebas de destinos existentes ejecutan la composición real con fábricas de audio sustituidas: no abren un driver de terceros ni demuestran que su extremo de grabación entregue voz a otra aplicación. Las pruebas de niveles no ejecutan `SharedPreferences`, los controles de la Activity ni `AudioTrack.setVolume` en un teléfono. Las pruebas del enlace verifican las reglas de los helpers; no ejecutan emparejamiento WinRT, radios P2P, el ciclo de vida real de Android ni un cable USB.

## Evidencia anterior y trazabilidad de CI

Windows alpha.6 cambia únicamente el destino de la voz y su selección. Android y OAS1 no cambian; el APK alpha.5 sigue siendo compatible. Para esa base alpha.5 se completaron localmente la compilación Windows con las proyecciones WinRT (**0 avisos y 0 errores**), `assembleDebug` de Android y la suite TLS. El último `lintDebug` del APK entregado terminó con **0 errores y 40 avisos**. Esos resultados históricos no se presentan como validación de la nueva ruta WASAPI a terceros.

Para Windows alpha.6, la compilación local Release terminó con **0 avisos y 0 errores** y pasaron las pruebas C#, incluidas las nuevas reglas de rutas, composición `MicrophonePlayback` y preferencias del destino existente. Estas pruebas usan destinos sintéticos y no ejecutan la interfaz ni abren un cable virtual real.

| Revisión | Comprobación | Evidencia remota confirmada |
|---|---|---|
| `b9a14f4` · alpha.6 | Aplicaciones, TLS y ejecutable NSIS con instalación/reinstalación/desinstalación real en Windows | [Ejecución 47255484967 completada correctamente](https://github.com/OscumoG/OscumaAudio-Share/actions/runs/47255484967) |
| `64ded628` · alpha.5 | Aplicaciones Windows y Android, suite TLS Windows/Java y helpers de conexión | [Ejecución 47248088626 completada correctamente](https://github.com/OscumoG/OscumaAudio-Share/actions/runs/47248088626); APK compatible con Windows alpha.6 |
| `e2ae7db` · alpha.4 | Aplicaciones Windows y Android, incluida suite TLS Windows/Java | [Ejecución 47244766374 completada correctamente](https://github.com/OscumoG/OscumaAudio-Share/actions/runs/47244766374) |
| `e2ae7db` · alpha.4 | Pruebas nativas, controlador x64, InfVerif e Inf2Cat | [Ejecución 47244766296 completada correctamente](https://github.com/OscumoG/OscumaAudio-Share/actions/runs/47244766296); paquete de controlador sin firma de distribución |

La tabla conserva la evidencia de las revisiones anteriores. Para la descarga actual, comprueba el SHA indicado en `VERSION.txt` y el resultado de esa misma revisión en el workflow [Build Windows and Android](https://github.com/OscumoG/OscumaAudio-Share/actions/workflows/build.yml) y la [PR #1](https://github.com/OscumoG/OscumaAudio-Share/pull/1). Allí se identifica la validación de las rutas, composición de destinos y preferencias nuevas. Una compilación o un test con dispositivos sintéticos no valida audio audible, compatibilidad de un driver, emparejamiento físico ni instalación del controlador propio.

## Controlador e instalación

### Instalador de la aplicación

El paquete `.exe` de Windows se genera desde la publicación autocontenida con NSIS. El generador tiene pruebas de nombres y rutas de Windows, colisiones de mayúsculas, enlaces, archivos reservados, inventario incompleto y escape de nombres que contienen `$`.

El job Windows de `build.yml` también ejecuta instalación silenciosa, reinstalación y desinstalación en un directorio desechable con espacios. Comprueba hashes de todos los archivos, registro HKCU, accesos directos y ausencia de inicio automático de la app en modo silencioso. Prueba rechazo de archivos bloqueados, carpeta ajena y junctions, y conservación de preferencias y archivos adicionales. Solo publica el artefacto del instalador cuando estas comprobaciones terminan correctamente. Consulta la ejecución de la revisión exacta en la PR y `VERSION.txt`; estas pruebas no equivalen a audio físico ni a instalar un controlador.

La distribución del instalador todavía no tiene firma Authenticode. La [guía de instalación](../installer/windows/README.md) describe el alcance, la compilación y la prueba; el instalador de la aplicación no modifica los requisitos del controlador propio.

### Controlador de micrófono

El proyecto [drivers/windows](../drivers/windows/README.md) tiene su propio workflow WDK y pruebas nativas del ring PCM. La preparación aplica cambios a una revisión fijada de SysVAD. Las pruebas del ring cubren bytes exactos, varios lectores, desbordamiento, silencio por falta de muestras e invalidación de generaciones; no cargan código kernel.

La alpha.7 no modifica el controlador propio ni su contrato: mantiene versión **0.1.0.4 y ABI 1**. Tampoco relaja comprobaciones de firma o instalación. La evidencia WDK previa no equivale a una validación del controlador instalado ni de la ruta a dispositivos de terceros.

El harness `drivers/windows/tests/lifecycle_tests.py` extrae los cuerpos preparados de ambas funciones de asignación DMA y del destructor del stream. Los compila con g++ y ASan/UBSan usando sustitutos de las API de Windows. Los ocho casos de asignación correcta/fallida —incluidos MDL incompletos y errores de mapeo— y la comprobación de drenaje de callbacks antes de liberar el miniport pasaron localmente. Su ejecución también está incorporada al trabajo Linux del workflow del controlador. Prueba esos cuerpos de código; no ejecuta PortCls, IRQL, planificación concurrente real ni carga un controlador. Los comandos de preparación y ejecución están en [las instrucciones nativas](../drivers/windows/README.md).

Compilar la aplicación, el helper o el ring no demuestra que un `.sys` funcione. La compilación WDK y la validación del INF se comprueban por separado en Windows. Sus artefactos se identifican como **sin firma** y no se incluyen como controlador instalable en el paquete de la app.

Pendiente en un equipo Windows autorizado: firma de distribución, pertenencia al catálogo bajo la política de Windows, instalación/actualización con SetupAPI, enumeración KS, apertura de captura desde otra app, suspensión/reanudación, varios clientes, desconexión y cierre abrupto del productor. El instalador conserva la política de ejecución de PowerShell; la distribución final necesita un instalador firmado o incorporar el helper a un ejecutable firmado.

## Comprobar en hardware

| Caso | Pasos | Resultado esperado |
|---|---|---|
| Recepción sola | Denegar permiso de micrófono, activar solo audio PC en ambos | Se escucha el PC; indicador de captura Android apagado |
| Controlador propio ausente | Iniciar sin su paquete y activar audio PC | Audio PC disponible; entrada propia marcada como no disponible; el modo existente sigue seleccionable |
| Cable existente | Elegir CABLE Output en OscumaAudio y en una grabadora o Discord; activar micrófono en ambos extremos | Voz en la otra app mediante su CABLE Input interno, sin requerir el driver propio |
| Steam Streaming Microphone | Elegir su entrada de micrófono en OscumaAudio y en la grabadora; verificar que Steam Streaming Speakers no aparece en ese selector | Voz en la grabadora mediante el extremo interno de Steam Streaming Microphone |
| Entradas sin ruta | Elegir micrófono físico, driver con solo captura o un bus Voicemeeter | Entrada visible con explicación y micrófono deshabilitado; audio del PC independiente |
| Migración del destino | Abrir ajustes antiguos que seleccionaban el render de Steam/VB-CABLE; repetir sin su entrada o con pareja ambigua | Solo una pareja reconocida migra; una entrada guardada conserva prioridad y no se sustituye |
| Cable y audio simultáneos | Capturar la salida física habitual, entregar voz al cable y activar ambas direcciones | Audio PC en Android y voz en la otra aplicación simultáneamente |
| Selección explícita | Abrir sin destino existente guardado o deshabilitar el dispositivo guardado antes de actualizar dispositivos | Destino sin selección disponible; no se usa la salida predeterminada ni se cae al monitor/KS |
| Dispositivo retirado | Deshabilitar o retirar el cable seleccionado antes de activar voz y durante una sesión | Error de audio comunicado; no se cambia a otra salida ni se reproduce voz allí |
| Monitor y cable | Elegir CABLE Output como entrada y su CABLE Input interno como salida del monitor | Se bloquea la voz duplicada, también con exclusión de proceso |
| Retorno del cable | Elegir CABLE Output como entrada y CABLE Input como captura del PC sin exclusión | Cada dirección puede usarse sola; activar ambas explica y bloquea el retorno |
| Monitor independiente del cable | Grabar el extremo de captura del cable y variar el monitor entre 0 y 100 % | La copia del cable conserva sus muestras; cambia solo la escucha local |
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

Estos casos de hardware están pendientes, incluido el emparejamiento de entradas con su ruta WASAPI interna para Steam Streaming Microphone y VB-CABLE y Wi-Fi Direct nativo, que se ofrece como experimental. Todavía no se han medido latencia audible, deriva en sesiones largas, rendimiento energético ni compatibilidad con fabricantes/controladores. No se presentan las pruebas sintéticas como validación de hardware. Un búfer pequeño solicitado no garantiza una latencia equivalente. Consulta [los destinos de voz](microphone.md) y [cómo preparar cada conexión](connections.md) antes de realizar estas pruebas.
