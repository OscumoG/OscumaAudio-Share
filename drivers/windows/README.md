# OscumaAudio Microphone para Windows

Controlador **solo de captura**: crea `OscumaAudio Microphone` para que las aplicaciones de Windows reciban el micrófono del teléfono. No crea altavoces ni una salida virtual. El audio PC → teléfono continúa usando la captura WASAPI de la aplicación.

Esta carpeta contiene código de controlador, preparación reproducible de fuentes y compilación WDK. La [compilación nativa x64 de `8fee347`](https://github.com/OscumoG/OscumaAudio-Share/actions/runs/47244287795) generó el `.sys` y completó InfVerif e Inf2Cat; se verificaron los hashes del manifiesto del paquete. **Todavía requiere firma de distribución y validación real con PortCls, dispositivos y aplicaciones.** El artefacto `unsigned` es de desarrollo y el instalador de producción lo rechaza. No se presenta como controlador instalado, firmado, certificado o ya probado en Discord.

## Componentes

| Archivo | Función |
| --- | --- |
| `upstream.lock.json` | Commit y SHA-256 de cada archivo de Microsoft SysVAD que se usa como base. |
| `prepare.py` | Descarga solamente las fuentes fijadas, valida cada hash y aplica cambios con anclas estrictas. |
| `overlay/minipairs.h` | Registra un único par WaveRT/topología de micrófono y cero dispositivos de reproducción. |
| `src/OscumaMicProtocol.h` | ABI binaria compartida con el cliente C#. |
| `src/OscumaMicRing.h` | Búfer circular acotado con cursor independiente para cada cliente de captura. |
| `src/OscumaMicLease.h` | Sesión de productor único, renovación y vencimiento. |
| `src/OscumaMicKernel.cpp` | Propiedades KS, copia de PCM, bloqueo corto y llenado DMA con audio o silencio. |
| `OscumaAudioMicrophone.vcxproj` | Proyecto C++ nativo PortCls/KMDF, x64. |
| `OscumaAudioMicrophone.inx` | INF revisable, solo interfaces de captura, hardware ID y nombre de dispositivo. |

Base: [Microsoft Windows-driver-samples / SysVAD](https://github.com/microsoft/Windows-driver-samples/tree/bc620750290b6bd463a8168ade5e54255ab9cac7/audio/sysvad), commit `bc620750290b6bd463a8168ade5e54255ab9cac7`. Los archivos originales y derivados conservan la licencia **MS-PL** y sus avisos, disponibles en `LICENSE-MS-PL.txt`. No es MIT. Los archivos fuente propios de esta carpeta también se distribuyen con MS-PL para mantener compatible el derivado.

## Preparación y pruebas portables

Desde la raíz del repositorio, con Python 3.10 o posterior:

```sh
python drivers/windows/prepare.py
g++ -std=c++17 -Wall -Wextra -Werror -fsanitize=address,undefined -fno-omit-frame-pointer -g -Idrivers/windows/src drivers/windows/tests/ring_tests.cpp -o /tmp/oscuma-driver-core
/tmp/oscuma-driver-core
python drivers/windows/tests/lifecycle_tests.py
```

La preparación descarga alrededor de 1.8 MB, sin el SDK, y verifica el contenido antes de aplicar cambios. Para reutilizar un checkout local del mismo commit:

```sh
python drivers/windows/prepare.py --upstream /ruta/a/Windows-driver-samples
```

Las pruebas cubren ABI, longitudes malformadas, alineación de muestras, 5000 paquetes con dos lectores, múltiples vueltas del anillo, desbordamiento, lector nuevo, silencio por falta de datos, invalidación al silenciar y propiedad/renovación/vencimiento de sesión. No sustituyen pruebas de controlador en Windows. El directorio `.build/` es generado.

`lifecycle_tests.py` extrae los cuerpos preparados de las dos asignaciones DMA y del destructor, los compila con g++ y ASan/UBSan en un directorio temporal y ejecuta ocho casos de éxito/fallo más la comprobación del orden de cierre. Usa sustitutos de las API para provocar MDL parciales y fallos de mapeo; no ejecuta el kernel ni comprueba IRQL o concurrencia real. Si el entorno ejecuta bajo `ptrace` y LeakSanitizer no puede iniciarse, se puede usar `ASAN_OPTIONS=detect_leaks=0` en esa ejecución; las comprobaciones de direcciones y comportamiento indefinido siguen activas.

## Compilación nativa

Usar Windows x64 con Visual Studio 2026 y herramientas C++, MSBuild, Python 3 y NuGet CLI en `PATH`. El proyecto restaura SDK/WDK `10.0.28000.3231` fijados en `packages.config`; no usa `dotnet build` para el controlador. GitHub Actions tiene el workflow `Build capture-only Windows microphone driver`, que usa el runner `windows-2025-vs2026` y esas mismas versiones.

```powershell
./drivers/windows/build.ps1 -Configuration Release
```

Produce, si todos los pasos terminan correctamente, `drivers/windows/artifacts/package/` con:

```text
OscumaAudioMicrophone.inf
OscumaAudioMicrophone.sys
OscumaAudioMicrophone.cat
manifest.json
LICENSE-MS-PL.txt
DRIVER-README.md
UNSIGNED-DEVELOPMENT.txt
```

`InfVerif` comprueba el INF y `Inf2Cat` genera un catálogo **sin firma** para Windows 10 2004+ y Windows 11 x64. El INF usa `ROOT\OSCUMAAUDIO_MICROPHONE`, clase Media `{4d36e96c-e325-11ce-bfc1-08002be10318}` y servicio `OscumaAudioMicrophone`. KMDF mínimo 1.31; no se compila ARM64 en este paso.

El archivo `.inx` no tiene sustituciones pendientes de arquitectura o KMDF. El script copia su contenido revisado al INF final. El proyecto selecciona explícitamente el `StampInf` x64 del paquete WDK restaurado: esa versión de NuGet no contiene una herramienta `StampInf` x86 y la selección automática falla con un host MSBuild x86. Se comprueba que la herramienta exista antes de compilar; no se omite el procesamiento de INF. El `.binlog` de MSBuild queda en `artifacts/build.binlog`. El código original de procesamiento de reproducción permanece en clases compartidas de SysVAD por compatibilidad de interfaces, pero no se registra ni anuncia ninguna salida ni pin de reproducción utilizable.

El derivado mantiene el objetivo mínimo Windows 10 2004. La preparación excluye funciones de postura, grupos de recursos, JackDescription3 y el modo far-field que el micrófono fijo no registra y que requieren tipos posteriores del SDK; también protege las ramas sideband que no se habilitan en este proyecto. Los enteros de la ABI usan tipos del WDK bajo `/kernel` y `stdint.h` únicamente en las pruebas portables, evitando mezclar la CRT de aplicaciones con la del controlador.

## Protocolo con la aplicación

La aplicación enumera interfaces `KSCATEGORY_AUDIO`, valida el hardware ID exacto y consulta la propiedad propia para localizar el filtro WaveRT. No confía solo en el nombre visible del dispositivo. Las solicitudes usan `IOCTL_KS_PROPERTY`, GUID `f30d5e5b-0c8b-4fd0-a073-e8a4bed47d15`, y el **buffer de salida de DeviceIoControl como Value incluso para SET**, conforme al contrato KS.

Todos los enteros son little endian, con tamaños fijos. No se transmiten punteros. Audio: PCM16, 48 000 Hz, mono. Un paquete contiene de 2 a 1920 bytes de PCM, siempre par.

| ID | Operación | Value |
| --- | --- | --- |
| 0 | GETINFO / GET | 48 bytes: ocho `uint32` (`magic`, versión, Hz, canales, bits, máximo PCM, capacidad del anillo, flags), seguidos de dos `uint64` (bytes de underrun y descartados). |
| 1 | BEGIN / SET | 16 bytes: `uint32 magic`, `uint32 version`, `uint64 token`. |
| 2 | WRITE / SET | Cabecera de BEGIN + `uint32 pcmBytes`, `uint32 reserved=0`, después PCM; longitud exacta `24 + pcmBytes`. |
| 3 | END / SET | La misma cabecera de 16 bytes de BEGIN. |

`magic=0x494D414F` (`OAMI`), versión 1, máximo PCM 1920, anillo 9600. Flags GETINFO: bit 0 listo, bit 1 productor con sesión vigente; los demás bits son cero. SET correcto devuelve `ValueSize=0`.

BEGIN adquiere el productor con un token aleatorio no nulo y el PID que obtiene el kernel de la solicitud. Otro productor recibe ocupado durante 3000 ms desde BEGIN/WRITE. BEGIN repetido por el mismo propietario es idempotente mientras siga vigente. WRITE renueva la sesión; después de una pausa larga puede reanudarla si nadie la ha tomado. Un nuevo BEGIN puede adquirir una sesión vencida; el antiguo propietario ya no puede escribir ni finalizar la nueva. END descarta los datos pendientes. GETINFO no expone el token.

El búfer está embebido en el miniport asignado de memoria no paginable. La ruta del temporizador conserva el reloj y las notificaciones WaveRT de SysVAD; reemplaza el generador senoidal por `Consume`. Cada cliente de captura tiene su propio cursor. Un cliente que se conecta comienza como máximo 20 ms detrás del último PCM disponible; uno retrasado descarta muestras antiguas cuando excede 100 ms. La falta de PCM produce ceros. No hay esperas de red ni asignaciones de memoria en esta ruta. Las copias bajo spin lock se dividen en como máximo 1920 bytes y el código que corre con el bloqueo no es paginable.

La preparación también refuerza el ciclo de vida del stream: cancela y espera al temporizador antes de liberar el miniport o los recursos que usa su callback. Ambas rutas de asignación DMA rechazan un MDL de tamaño insuficiente o un fallo de mapeo, liberando sus páginas antes de devolver el error. Esto sigue los contratos de [`ExDeleteTimer`](https://learn.microsoft.com/en-us/windows-hardware/drivers/ddi/wdm/nf-wdm-exdeletetimer), [`AllocatePagesForMdl`](https://learn.microsoft.com/en-us/windows-hardware/drivers/ddi/portcls/nf-portcls-iportwavertstream-allocatepagesformdl) y [`MapAllocatedPages`](https://learn.microsoft.com/en-us/windows-hardware/drivers/ddi/portcls/nf-portcls-iportwavertstream-mapallocatedpages).

Las propiedades KS copian y validan el valor acotado antes de adquirir el bloqueo; no retienen memoria del solicitante. La ACL permite los clientes de audio normales. El token/PID evita que otra aplicación interrumpa una sesión vigente; **no es una frontera de confianza contra todas las aplicaciones locales**: una aplicación local autorizada puede reclamar un dispositivo sin productor. Un servicio intermediario con autorización por usuario sería una ampliación posterior si se necesita esa política.

## Firma e instalación de producción

La compilación no instala nada ni cambia las protecciones de Windows. La distribución debe pasar por el proceso de firma de controladores de Microsoft y las pruebas correspondientes. Las credenciales, certificados y alta de Hardware Developer Program no se pueden sustituir por un hash o por una firma creada localmente. El flujo de atestación no equivale a certificación WHCP/HLK.

Después de recibir un paquete legítimamente firmado, se conserva el INF/SYS/CAT firmado, se vuelve a generar el manifiesto porque la firma modifica el catálogo y se coloca el directorio junto a la aplicación como `microphone-driver/`:

```powershell
./drivers/windows/write-manifest.ps1 -PackageDirectory ./microphone-driver
./scripts/install-microphone.ps1 -PackageDirectory ./microphone-driver
```

El instalador requiere privilegios de administrador, catálogo confiable y pertenencia real de INF/SYS al catálogo. Crea el dispositivo raíz mediante SetupAPI y actualiza el controlador; agregar el INF al almacén por sí solo no crea el endpoint. El manifiesto detecta cambios de archivos pero no prueba firma ni confianza. No se instruye a desactivar Secure Boot, integridad de memoria o comprobación de firmas.

Antes de publicar un controlador instalable quedan pruebas con un Windows real: carga y descarga, múltiples aplicaciones simultáneas, suspensión/reanudación, cierre inesperado del productor, permisos de micrófono, cambios de tasa solicitados por aplicaciones, Driver Verifier/HLK y latencia bajo carga. El controlador acepta un único formato nativo; las aplicaciones en modo compartido dependen del motor de audio de Windows para conversiones. La deriva de reloj teléfono/PC puede requerir adaptación adicional del remuestreo en la aplicación para sesiones muy largas.

## Documentación primaria

- [Propiedades de audio personalizadas y PortCls](https://learn.microsoft.com/en-us/windows-hardware/drivers/audio/audio-property-handlers).
- [Contrato IOCTL_KS_PROPERTY](https://learn.microsoft.com/en-us/windows-hardware/drivers/ddi/ks/ni-ks-ioctl_ks_property).
- [WDK con NuGet y MSBuild](https://learn.microsoft.com/en-us/windows-hardware/drivers/install-the-wdk-using-nuget).
- [Ejemplo oficial de GitHub Actions para WDK](https://github.com/microsoft/Windows-driver-samples/blob/bc620750290b6bd463a8168ade5e54255ab9cac7/.github/Build-with-GitHub.md).
- [Inf2Cat: versiones y catálogo sin firma](https://learn.microsoft.com/en-us/windows-hardware/drivers/devtest/inf2cat).
- [Requisitos de firma de controladores](https://learn.microsoft.com/en-us/windows-hardware/drivers/dashboard/code-signing-reqs).
- [Modalidades de firma, atestación y WHCP](https://learn.microsoft.com/en-us/windows-hardware/drivers/dashboard/driver-signing-offerings).
