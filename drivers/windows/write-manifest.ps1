[CmdletBinding()]
param([Parameter(Mandatory = $true)][string]$PackageDirectory)
$ErrorActionPreference = 'Stop'
$oasDriverPackage = (Resolve-Path -LiteralPath $PackageDirectory).Path
$oasDriverHashes = [ordered]@{}
foreach ($oasDriverFile in @('OscumaAudioMicrophone.inf', 'OscumaAudioMicrophone.sys', 'OscumaAudioMicrophone.cat')) {
    $oasDriverFilePath = Join-Path $oasDriverPackage $oasDriverFile
    if (-not (Test-Path -LiteralPath $oasDriverFilePath -PathType Leaf)) { throw "Missing driver file: $oasDriverFile" }
    $oasDriverHashes[$oasDriverFile] = (Get-FileHash -LiteralPath $oasDriverFilePath -Algorithm SHA256).Hash.ToLowerInvariant()
}
[ordered]@{
    schemaVersion = 1
    hardwareId = 'ROOT\OSCUMAAUDIO_MICROPHONE'
    files = $oasDriverHashes
} | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $oasDriverPackage 'manifest.json') -Encoding utf8
Write-Host 'Wrote package consistency hashes. This manifest does not sign or authorize the driver.'
