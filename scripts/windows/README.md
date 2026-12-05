# Instalación del micrófono integrado (Windows x64)

El instalador acepta únicamente el paquete de `OscumaAudio Microphone`, con el identificador `ROOT\OSCUMAAUDIO_MICROPHONE`. Crea la instancia raíz mediante SetupAPI y después pide a Windows instalar o actualizar su controlador. Agregar un INF al almacén de controladores, por sí solo, no crea esa instancia.

Esta ruta necesita un paquete de producción firmado. Los artefactos `driver-unsigned-x64` que genera la compilación de desarrollo sirven para revisión y validación; **no se presentan como un micrófono ya instalable o listo**. El audio del PC hacia Android se captura mediante WASAPI loopback y no necesita este controlador ni una salida virtual.

## Paquete requerido

La aplicación busca la carpeta `microphone-driver` junto a su ejecutable. Debe contener estos cuatro archivos, obtenidos de la misma compilación y proceso de firma:

- `OscumaAudioMicrophone.inf`
- `OscumaAudioMicrophone.sys`
- `OscumaAudioMicrophone.cat`
- `manifest.json`

El manifiesto tiene esta estructura; los valores entre corchetes son marcadores, no hashes válidos:

```json
{
  "schemaVersion": 1,
  "hardwareId": "ROOT\\OSCUMAAUDIO_MICROPHONE",
  "files": {
    "OscumaAudioMicrophone.inf": "[SHA256 de 64 caracteres hexadecimales]",
    "OscumaAudioMicrophone.sys": "[SHA256 de 64 caracteres hexadecimales]",
    "OscumaAudioMicrophone.cat": "[SHA256 de 64 caracteres hexadecimales]"
  }
}
```

El manifiesto debe generarse **después de la firma definitiva**. Sus hashes detectan archivos mezclados, incompletos o modificados; la confianza procede de la firma del catálogo y de la pertenencia verificada del INF y SYS a ese catálogo. Editar el manifiesto para que coincidan nuevos hashes no permite instalar un controlador sin firma válida.

## Invocación explícita

El botón de instalación debe abrir un proceso elevado únicamente cuando la persona lo pulse y acepte UAC. Para ejecutar manualmente desde Windows PowerShell 5.1 de 64 bits, ya abierto como administrador:

```powershell
powershell.exe -NoProfile -File .\scripts\install-microphone.ps1 -PackageDirectory .\microphone-driver
```

Se requiere Windows PowerShell **Desktop 5.1** porque el directorio temporal se crea con sus permisos de acceso establecidos desde el inicio mediante las API de .NET Framework. PowerShell 7 no es el entorno de este script.

La política de ejecución de scripts del equipo sigue vigente. Si bloquea el script, la instalación no se realiza. Este proyecto no la elude ni cambia Secure Boot, integridad de código, modo de pruebas o certificados del equipo. Una distribución final deberá entregar el instalador con firma de código o incorporar este helper a un ejecutable de instalación firmado.

## Qué comprueba

1. Identidad y estructura del manifiesto: exactamente los nombres INF, SYS y CAT esperados, cada uno con un SHA-256 válido.
2. Copia a una carpeta temporal privada para administradores y SYSTEM dentro de ProgramData; rechazo de enlaces en las rutas de preparación.
3. Hashes de los tres archivos y clase MEDIA/identificador del INF. Los archivos permanecen abiertos sin permitir escritura ni eliminación durante la validación y la instalación.
4. Firma de catálogo y pertenencia de INF y SYS mediante `CryptCATAdminCalcHashFromFileHandle2` y `WinVerifyTrust`, con la política `DRIVER_ACTION_VERIFY` y comprobación de revocación. No basta con que exista un CAT ni con comprobar solamente su firma.
5. Reutilización de la instancia raíz propia, o creación mediante `DIF_REGISTERDEVICE`; instalación mediante `UpdateDriverForPlugAndPlayDevices`, sin forzar degradaciones de versión.
6. Resultado de Windows, necesidad de reinicio y estado de inicio de la instancia. Si falla una instalación nueva, intenta retirar únicamente la instancia vacía que acaba de crear.

El inicio del dispositivo no garantiza que el puente de audio esté preparado: la aplicación vuelve a detectar el endpoint y consulta la versión del protocolo antes de ofrecerlo como destino de micrófono. Un reinicio pendiente, un error de firma o un dispositivo que no inicia se muestran como estados pendientes o de error.

No incluye desinstalación automatizada todavía. Cuando exista un paquete firmado, la prueba en Windows debe cubrir la instalación inicial, actualización, reinicio requerido, fallo de firma, retiro desde Administrador de dispositivos y captura real desde otra aplicación.

## Validación disponible

El helper es código C# 5 compatible con `Add-Type` de Windows PowerShell 5.1. Puede compilarse y probar su validación de manifiestos en Linux con .NET, sin acceder a las API nativas. Eso no ejecuta la validación criptográfica de Windows, no instala el controlador y no reemplaza una prueba de audio en hardware real.

Referencias de las API utilizadas:

- [WinVerifyTrust](https://learn.microsoft.com/en-us/windows/win32/api/wintrust/nf-wintrust-winverifytrust)
- [WINTRUST_CATALOG_INFO](https://learn.microsoft.com/en-us/windows/win32/api/wintrust/ns-wintrust-wintrust_catalog_info)
- [CryptCATAdminCalcHashFromFileHandle2](https://learn.microsoft.com/en-us/windows/win32/api/mscat/nf-mscat-cryptcatadmincalchashfromfilehandle2)
- [SetupDiRegisterDeviceInfo](https://learn.microsoft.com/en-us/windows/win32/api/setupapi/nf-setupapi-setupdiregisterdeviceinfo)
- [UpdateDriverForPlugAndPlayDevicesW](https://learn.microsoft.com/en-us/windows/win32/api/newdev/nf-newdev-updatedriverforplugandplaydevicesw)
