# Instalador de la aplicación Windows

El instalador `OscumaAudioShare-Setup-x64-v0.1.0-alpha.7.exe` empaqueta la publicación autocontenida Windows x64. Es independiente del instalador del controlador que se encuentra en `scripts/install-microphone.ps1`: no instala drivers ni requiere elevación para instalar la aplicación en el perfil del usuario.

## Uso

1. Si OscumaAudio Share está abierta, elige **Salir y desconectar** en su icono junto al reloj y ejecuta el instalador. La **X** oculta el panel en la bandeja de forma predeterminada; no termina la aplicación.
2. Conserva la ubicación propuesta o elige una carpeta dedicada cuyo nombre final sea `OscumaAudioShare`.
3. El acceso de Inicio se crea siempre; puedes desmarcar el componente del escritorio.
4. Abre la aplicación desde su acceso directo. Conecta el teléfono y habilita cada dirección de audio cuando quieras utilizarla.

La ubicación predeterminada es `%LOCALAPPDATA%\Programs\OscumaAudioShare`. Se necesita Windows x64 nativo, Windows 10 2004/build 19041 o posterior. El runtime .NET está incluido; el APK alpha.7 incorpora los ajustes de reproducción de Audio Share. El protocolo sigue siendo compatible con el APK alpha.5.

La desinstalación está disponible en las aplicaciones instaladas de Windows y mediante `Uninstall.exe`. Conserva `%LOCALAPPDATA%\OscumaAudioShare\settings.json` y los archivos ajenos al paquete. Si quedan archivos adicionales, su carpeta también queda conservada. El programa instalado debe estar cerrado para reinstalar o desinstalar; el asistente informa del bloqueo sin terminar procesos por su cuenta.

Si la instalación o desinstalación falla, guarda el detalle en `%TEMP%\OscumaAudioShare-Setup-error.log`. Ese registro también permite diagnosticar ejecuciones silenciosas.

El `.exe` de desarrollo todavía no tiene firma Authenticode de distribución. No incluye ADB, drivers de terceros ni el paquete firmado del micrófono propio. La instalación no inicia una sesión de audio, no habilita captura y no modifica el cortafuegos.

## Compilar

Requisitos: .NET 8 SDK para publicar la app, Python 3.10 o posterior y NSIS 3.11 o posterior. El generador también se ejecuta desde Linux con la versión nativa de `makensis`; el resultado se ejecuta en Windows.

Publica primero la aplicación y copia README, CHANGELOG, avisos de terceros, `docs`, los avisos del runtime y `VERSION.txt` a la carpeta resultante. El workflow `build.yml` contiene los pasos completos, incluida la trazabilidad de revisión y ejecución.

```powershell
dotnet publish windows/OscumaAudioShare.csproj -c Release -r win-x64 --self-contained true -o publish/windows
# Completar las instrucciones, licencias y VERSION.txt como en build.yml.
python scripts/build-installer.py --payload publish/windows --output publish/installer/OscumaAudioShare-Setup-x64-v0.1.0-alpha.7.exe --makensis "C:\Program Files (x86)\NSIS\makensis.exe"
```

`--version` es opcional: por defecto se lee del proyecto Windows. El generador exige una publicación autocontenida, rechaza enlaces, nombres ambiguos de Windows y colisiones de mayúsculas, y genera una lista fija de archivos para instalar/desinstalar. Los archivos de desinstalación no se eligen mediante un manifiesto editable en el equipo instalado.

NSIS usa interfaz Unicode en español, compresión zlib y comprobación CRC forzada. El script controla el alcance por usuario mediante HKCU y rechaza carpetas ajenas no vacías, archivos bloqueados y junctions/reparse points en los directorios que utiliza.

## Validación

```sh
python -m unittest discover -s tests -p 'test_installer_payload.py' -v
```

El trabajo Windows de GitHub Actions compila el instalador y ejecuta `scripts/windows/test-app-installer.ps1` en un runner desechable. Comprueba hashes del payload, registro por usuario, accesos, reinstalación, bloqueos, rutas ajenas, junctions, conservación de preferencias y archivos adicionales, y desinstalación. No abre la aplicación ni prueba audio físico.

El test copia el desinstalador a una carpeta temporal y utiliza `/S _?=<directorio>` para esperar el proceso real. En NSIS, `_?=` y `/D=` deben ser el último parámetro y sus valores no se entrecomillan, aunque contengan espacios. Los comandos silenciosos se reservan aquí para la prueba automatizada; el usuario puede utilizar el asistente gráfico.

Consulta el resultado de la revisión exacta en [GitHub Actions](https://github.com/OscumoG/OscumaAudio-Share/actions/workflows/build.yml) y en la [PR #1](https://github.com/OscumoG/OscumaAudio-Share/pull/1). La prueba del instalador no valida drivers, radio Wi-Fi Direct, USB físico ni captura audible.

Referencias: [manual NSIS](https://nsis.sourceforge.io/Docs/), [parámetros de ejecución](https://nsis.sourceforge.io/Docs/Chapter3.html) y [licencia NSIS](https://nsis.sourceforge.io/License).
