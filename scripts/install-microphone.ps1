#Requires -Version 5.1
#Requires -PSEdition Desktop
#Requires -RunAsAdministrator
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string] $PackageDirectory
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if (-not [Environment]::Is64BitProcess) { throw 'Ejecuta PowerShell de 64 bits.' }
$package = (Resolve-Path -LiteralPath $PackageDirectory).Path
$manifestPath = Join-Path $package 'manifest.json'
if (-not (Test-Path -LiteralPath $manifestPath -PathType Leaf)) {
    throw 'Falta manifest.json. Esta versión necesita un paquete completo y firmado del micrófono.'
}
$manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
if ($manifest.schemaVersion -ne 1 -or $manifest.hardwareId -cne 'ROOT\OSCUMAAUDIO_MICROPHONE') {
    throw 'El manifiesto no corresponde al micrófono OscumaAudio.'
}
$names = @('OscumaAudioMicrophone.inf', 'OscumaAudioMicrophone.sys', 'OscumaAudioMicrophone.cat')
$hashes = [System.Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
foreach ($property in $manifest.files.PSObject.Properties) { $hashes.Add($property.Name, [string]$property.Value) }
$helper = Join-Path $PSScriptRoot 'windows\MicrophoneDriverInstaller.cs'
Add-Type -Path $helper
[OscumaAudio.Setup.MicrophoneDriverInstaller]::ValidateHashManifest($hashes)

# Stage in an administrator/SYSTEM-only directory, so a normal process cannot replace
# validated package paths while SetupAPI copies them into the Driver Store.
$base = [Environment]::GetFolderPath([Environment+SpecialFolder]::CommonApplicationData)
$walk = Get-Item -LiteralPath $base
while ($null -ne $walk) {
    if (($walk.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw 'El directorio de instalación contiene un enlace no permitido.' }
    $walk = $walk.Parent
}
# Create the protected folder atomically under ProgramData, rather than trusting a
# product subdirectory that could have been created earlier by an unelevated process.
$stage = Join-Path $base ('OscumaAudio-DriverStaging-' + [Guid]::NewGuid().ToString('N'))
$security = [Security.AccessControl.DirectorySecurity]::new()
$security.SetAccessRuleProtection($true, $false)
foreach ($sidText in @('S-1-5-18', 'S-1-5-32-544')) {
    $sid = [Security.Principal.SecurityIdentifier]::new($sidText)
    $rule = [Security.AccessControl.FileSystemAccessRule]::new($sid, 'FullControl', 'ContainerInherit,ObjectInherit', 'None', 'Allow')
    $security.AddAccessRule($rule)
}
$null = [IO.Directory]::CreateDirectory($stage, $security)
try {
    foreach ($name in $names) {
        $source = Get-Item -LiteralPath (Join-Path $package $name)
        if ($source.PSIsContainer -or ($source.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw "Archivo de paquete inválido: $name" }
        Copy-Item -LiteralPath $source.FullName -Destination (Join-Path $stage $name)
    }
    Write-Host 'Verificando firma del catálogo, pertenencia de archivos e identidad del micrófono…'
    $result = [OscumaAudio.Setup.MicrophoneDriverInstaller]::Install($stage, $hashes)
    Write-Host ('Paquete instalado para: ' + $result.InstanceId)
    if ($result.RebootRequired) {
        Write-Host 'Windows solicita reiniciar para completar la instalación. El micrófono aún no se declara listo.'
    } elseif (-not $result.DeviceStarted) {
        Write-Warning ('Windows no confirma el inicio del dispositivo. Código de problema: ' + $result.DeviceProblem)
    } else {
        Write-Host 'Windows inició el dispositivo. Pulsa Volver a detectar en OscumaAudio Share y selecciona OscumaAudio Microphone en tu aplicación.'
    }
} finally {
    # Only the random staging directory created by this invocation is removed.
    if (Test-Path -LiteralPath $stage) { Remove-Item -LiteralPath $stage -Recurse -Force }
}
