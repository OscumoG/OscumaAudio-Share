[CmdletBinding()]
param([ValidateSet('Release', 'Debug')][string]$Configuration = 'Release', [switch]$SkipPrepare)
$ErrorActionPreference = 'Stop'
$oasDriverRoot = $PSScriptRoot
if ($env:OS -ne 'Windows_NT') { throw 'Native driver compilation requires Windows, Visual C++ and MSBuild.' }
foreach ($oasRequiredTool in @('nuget', 'msbuild', 'python')) {
    if (-not (Get-Command $oasRequiredTool -ErrorAction SilentlyContinue)) { throw "$oasRequiredTool is required on PATH." }
}
if (-not $SkipPrepare) {
    & python (Join-Path $oasDriverRoot 'prepare.py')
    if ($LASTEXITCODE -ne 0) { throw 'Pinned SysVAD preparation failed.' }
}
& nuget restore (Join-Path $oasDriverRoot 'packages.config') -PackagesDirectory (Join-Path $oasDriverRoot 'packages') -NonInteractive -Source 'https://api.nuget.org/v3/index.json' -Verbosity quiet
if ($LASTEXITCODE -ne 0) { throw 'WDK NuGet restore failed.' }
$oasLog = Join-Path $oasDriverRoot 'artifacts/build.binlog'
New-Item -ItemType Directory -Force (Split-Path $oasLog) | Out-Null
& msbuild (Join-Path $oasDriverRoot 'OscumaAudioMicrophone.vcxproj') /m /t:Build "/p:Configuration=$Configuration" /p:Platform=x64 /p:SignMode=Off "/bl:$oasLog" /v:minimal
if ($LASTEXITCODE -ne 0) { throw 'Native WDK build failed; see artifacts/build.binlog.' }

$oasBinary = Join-Path $oasDriverRoot "artifacts/bin/x64/$Configuration/OscumaAudioMicrophone.sys"
if (-not (Test-Path -LiteralPath $oasBinary -PathType Leaf)) { throw "Driver binary not produced: $oasBinary" }
$oasDriverPackage = Join-Path $oasDriverRoot 'artifacts/package'
New-Item -ItemType Directory -Force $oasDriverPackage | Out-Null
Copy-Item -LiteralPath $oasBinary -Destination $oasDriverPackage -Force
# This .inx deliberately contains no architecture/KMDF placeholders. Preserve
# the reviewed release date/version, independent of StampInf's build timestamp.
Copy-Item -LiteralPath (Join-Path $oasDriverRoot 'OscumaAudioMicrophone.inx') -Destination (Join-Path $oasDriverPackage 'OscumaAudioMicrophone.inf') -Force
Copy-Item -LiteralPath (Join-Path $oasDriverRoot 'LICENSE-MS-PL.txt') -Destination $oasDriverPackage -Force
Copy-Item -LiteralPath (Join-Path $oasDriverRoot 'README.md') -Destination (Join-Path $oasDriverPackage 'DRIVER-README.md') -Force

function Find-OasWdkTool([string]$ToolName) {
    $oasCandidates = @(Get-ChildItem -LiteralPath (Join-Path $oasDriverRoot 'packages') -Filter $ToolName -Recurse -File |
        Sort-Object @{ Expression = { if ($_.FullName -match '\\x64\\') { 0 } else { 1 } } }, FullName)
    if ($oasCandidates.Count -eq 0) { throw "The pinned WDK package does not contain $ToolName." }
    return $oasCandidates[0].FullName
}
$oasInfVerif = Find-OasWdkTool 'InfVerif.exe'
& $oasInfVerif /w (Join-Path $oasDriverPackage 'OscumaAudioMicrophone.inf')
if ($LASTEXITCODE -ne 0) { throw 'InfVerif rejected the driver INF.' }
$oasInf2Cat = Find-OasWdkTool 'Inf2Cat.exe'
& $oasInf2Cat "/driver:$oasDriverPackage" /os:10_VB_X64,10_CO_X64,10_NI_X64,10_GE_X64 /uselocaltime
if ($LASTEXITCODE -ne 0) { throw 'Inf2Cat rejected the driver package.' }
& (Join-Path $oasDriverRoot 'write-manifest.ps1') -PackageDirectory $oasDriverPackage
@'
UNSIGNED DEVELOPMENT BUILD. Not a production-installable driver.
This output has not passed real-device audio validation, HLK or Microsoft signing.
The production installer intentionally rejects its unsigned catalog.
Use the documented Microsoft driver submission/signing process, then regenerate
manifest.json with write-manifest.ps1. Do not disable Windows security protections.
'@ | Set-Content -LiteralPath (Join-Path $oasDriverPackage 'UNSIGNED-DEVELOPMENT.txt') -Encoding utf8
Write-Host "Unsigned development driver package: $oasDriverPackage"
