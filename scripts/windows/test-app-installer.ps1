#requires -Version 7.0
<#
Exercises the generated application installer only on a disposable Windows CI
runner. It never starts the audio application or installs a microphone driver.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$InstallerPath,
    [Parameter(Mandatory = $true)][string]$PayloadPath,
    [string]$ExpectedVersion
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if (-not $IsWindows -or $env:GITHUB_ACTIONS -ne 'true') {
    throw 'This destructive-fixture smoke test is restricted to disposable Windows GitHub Actions runners.'
}
if (-not [Environment]::Is64BitOperatingSystem) { throw 'An x64 Windows runner is required.' }
$InstallerPath = (Resolve-Path -LiteralPath $InstallerPath).Path
$PayloadPath = (Resolve-Path -LiteralPath $PayloadPath).Path.TrimEnd('\')
if ([string]::IsNullOrWhiteSpace($ExpectedVersion)) {
    [xml]$oasProject = Get-Content -LiteralPath (Join-Path $PSScriptRoot '../../windows/OscumaAudioShare.csproj') -Raw
    $ExpectedVersion = [string]$oasProject.Project.PropertyGroup.Version
}

$oasInstallKey = 'Software\OscumaAudioShare\Install'
$oasUninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\OscumaAudioShare'
$oasStartupKey = 'Software\Microsoft\Windows\CurrentVersion\Run'
$oasStartupValue = 'OscumaAudioShare'
$oasPrograms = [Environment]::GetFolderPath([Environment+SpecialFolder]::Programs)
$oasDesktop = [Environment]::GetFolderPath([Environment+SpecialFolder]::DesktopDirectory)
$oasLocalData = [Environment]::GetFolderPath([Environment+SpecialFolder]::LocalApplicationData)
$oasMenuFolder = Join-Path $oasPrograms 'OscumaAudio Share'
$oasMenuLink = Join-Path $oasMenuFolder 'OscumaAudio Share.lnk'
$oasDesktopLink = Join-Path $oasDesktop 'OscumaAudio Share.lnk'
$oasSettingsFolder = Join-Path $oasLocalData 'OscumaAudioShare'
$oasSettingsPath = Join-Path $oasSettingsFolder 'settings.json'

function Assert-Condition([bool]$Condition, [string]$Message) {
    if (-not $Condition) { throw $Message }
}
function Same-Path([string]$First, [string]$Second) {
    [string]::Equals([IO.Path]::GetFullPath($First).TrimEnd('\'),
        [IO.Path]::GetFullPath($Second).TrimEnd('\'), [StringComparison]::OrdinalIgnoreCase)
}
function Get-RegistryValues([Microsoft.Win32.RegistryHive]$Hive,
                            [Microsoft.Win32.RegistryView]$View, [string]$KeyPath) {
    $oasRegistry = [Microsoft.Win32.RegistryKey]::OpenBaseKey($Hive, $View)
    try {
        $oasKey = $oasRegistry.OpenSubKey($KeyPath)
        if ($null -eq $oasKey) { return $null }
        try {
            $oasValues = @{}
            foreach ($oasName in $oasKey.GetValueNames()) { $oasValues[$oasName] = $oasKey.GetValue($oasName) }
            return $oasValues
        }
        finally { $oasKey.Dispose() }
    }
    finally { $oasRegistry.Dispose() }
}
function Get-FileDigest([string]$Path) {
    (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash
}
function Get-StartupValue {
    $oasValues = Get-RegistryValues CurrentUser Registry64 $oasStartupKey
    if ($null -eq $oasValues -or -not $oasValues.ContainsKey($oasStartupValue)) { return $null }
    return [string]$oasValues[$oasStartupValue]
}
function Set-TestStartupValue([string]$Command) {
    $oasRegistry = [Microsoft.Win32.RegistryKey]::OpenBaseKey([Microsoft.Win32.RegistryHive]::CurrentUser, [Microsoft.Win32.RegistryView]::Registry64)
    try {
        $oasRun = $oasRegistry.CreateSubKey($oasStartupKey)
        try { $oasRun.SetValue($oasStartupValue, $Command, [Microsoft.Win32.RegistryValueKind]::String) }
        finally { $oasRun.Dispose() }
    }
    finally { $oasRegistry.Dispose() }
}
function Assert-AppNotRunning {
    Assert-Condition (@(Get-Process -Name 'OscumaAudioShare' -ErrorAction SilentlyContinue).Count -eq 0) `
        'Silent setup started the audio application.'
}
function Write-SetupFailureDiagnostics([string]$FilePath, [string]$Arguments) {
    Write-Host "Unexpected setup result: $FilePath $Arguments"
    $oasDiagnostic = Join-Path $oasProcessTemp 'OscumaAudioShare-Setup-error.log'
    if (Test-Path -LiteralPath $oasDiagnostic -PathType Leaf) {
        Write-Host 'NSIS diagnostic from this test fixture:'
        Get-Content -LiteralPath $oasDiagnostic -Encoding Unicode -Tail 12 | ForEach-Object { Write-Host $_ }
    }
    foreach ($oasDirectory in @($oasInstallDirectory, $oasForeignDirectory)) {
        Write-Host "Fixture directory: $oasDirectory; exists: $(Test-Path -LiteralPath $oasDirectory -PathType Container)"
        if (Test-Path -LiteralPath $oasDirectory -PathType Container) {
            $oasEntries = @(Get-ChildItem -LiteralPath $oasDirectory -Force)
            Write-Host "Root entries ($($oasEntries.Count)): $(($oasEntries | Select-Object -First 12 -ExpandProperty Name) -join ', ')"
            $oasMarker = Join-Path $oasDirectory '.oscumaaudio-install.ini'
            if (Test-Path -LiteralPath $oasMarker -PathType Leaf) {
                Write-Host 'Fixture installation marker:'
                Get-Content -LiteralPath $oasMarker | ForEach-Object { Write-Host $_ }
            }
        }
    }
}
function Invoke-SetupCommand([string]$FilePath, [string]$Arguments, [switch]$ExpectFailure) {
    $oasProcess = [Diagnostics.Process]::new()
    $oasProcess.StartInfo = [Diagnostics.ProcessStartInfo]::new()
    $oasProcess.StartInfo.FileName = $FilePath
    # NSIS /D= and _?= consume the unquoted final argument, including spaces.
    # The generated fixture path contains no quotes and is never passed to a shell.
    $oasProcess.StartInfo.Arguments = $Arguments
    $oasProcess.StartInfo.UseShellExecute = $false
    $oasProcess.StartInfo.CreateNoWindow = $true
    # Keep NSIS temporary files and diagnostic logs within the unique fixture.
    $oasProcess.StartInfo.Environment['TEMP'] = $oasProcessTemp
    $oasProcess.StartInfo.Environment['TMP'] = $oasProcessTemp
    try {
        if (-not $oasProcess.Start()) { throw 'The installer process did not start.' }
        if (-not $oasProcess.WaitForExit(180000)) {
            try { $oasProcess.Kill($true); $null = $oasProcess.WaitForExit(10000) } catch { }
            Write-SetupFailureDiagnostics $FilePath $Arguments
            throw 'The installer process exceeded its 180 second deadline.'
        }
        $oasExitCode = $oasProcess.ExitCode
        if (($ExpectFailure -and $oasExitCode -eq 0) -or (-not $ExpectFailure -and $oasExitCode -ne 0)) {
            Write-SetupFailureDiagnostics $FilePath $Arguments
        }
        if ($ExpectFailure) {
            Assert-Condition ($oasExitCode -ne 0) 'An unsafe installation/uninstallation unexpectedly succeeded.'
        }
        else { Assert-Condition ($oasExitCode -eq 0) "Installer process failed with exit code $oasExitCode." }
    }
    finally { $oasProcess.Dispose() }
    Assert-AppNotRunning
}
function Assert-Shortcut([string]$Path, [string]$Application, [string]$Directory) {
    Assert-Condition (Test-Path -LiteralPath $Path -PathType Leaf) "Missing shortcut: $Path"
    $oasShell = New-Object -ComObject WScript.Shell
    try {
        $oasLink = $oasShell.CreateShortcut($Path)
        try {
            Assert-Condition (Same-Path $oasLink.TargetPath $Application) 'Shortcut points to the wrong executable.'
            Assert-Condition (Same-Path $oasLink.WorkingDirectory $Directory) 'Shortcut uses the wrong working directory.'
            Assert-Condition ([string]::IsNullOrEmpty($oasLink.Arguments)) 'Shortcut unexpectedly passes application arguments.'
        }
        finally { $null = [Runtime.InteropServices.Marshal]::FinalReleaseComObject($oasLink) }
    }
    finally { $null = [Runtime.InteropServices.Marshal]::FinalReleaseComObject($oasShell) }
}
function Remove-OwnedShortcut([string]$Path, [string]$Application) {
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { return }
    $oasShell = New-Object -ComObject WScript.Shell
    try {
        $oasLink = $oasShell.CreateShortcut($Path)
        try { $oasOwned = Same-Path $oasLink.TargetPath $Application }
        finally { $null = [Runtime.InteropServices.Marshal]::FinalReleaseComObject($oasLink) }
    }
    finally { $null = [Runtime.InteropServices.Marshal]::FinalReleaseComObject($oasShell) }
    if ($oasOwned) { Remove-Item -LiteralPath $Path }
}
function Remove-TestJunction([string]$Path) {
    if (-not [IO.Directory]::Exists($Path)) { return }
    $oasAttributes = [IO.File]::GetAttributes($Path)
    if (($oasAttributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
        # Directory.Delete without recursion removes the junction, never its target.
        [IO.Directory]::Delete($Path)
    }
}

# This test uses the product's real per-user registration and shortcuts. Never
# replace a pre-existing installation or shortcut on a reused runner.
foreach ($oasKeyPath in @($oasInstallKey, $oasUninstallKey)) {
    foreach ($oasView in @([Microsoft.Win32.RegistryView]::Registry32, [Microsoft.Win32.RegistryView]::Registry64)) {
        Assert-Condition ($null -eq (Get-RegistryValues CurrentUser $oasView $oasKeyPath)) 'A pre-existing application registration blocks the test.'
    }
}
foreach ($oasView in @([Microsoft.Win32.RegistryView]::Registry32, [Microsoft.Win32.RegistryView]::Registry64)) {
    Assert-Condition ($null -eq (Get-RegistryValues LocalMachine $oasView $oasUninstallKey)) 'A pre-existing machine installation blocks the test.'
}
foreach ($oasExisting in @($oasMenuFolder, $oasDesktopLink)) {
    Assert-Condition (-not (Test-Path -LiteralPath $oasExisting)) 'A pre-existing application shortcut blocks the test.'
}
Assert-AppNotRunning
Assert-Condition ($null -eq (Get-StartupValue)) 'A pre-existing application startup entry blocks the test.'

$oasFixtureId = [Guid]::NewGuid().ToString('N')
$oasTestRoot = Join-Path ([IO.Path]::GetTempPath()) "Oscuma installer test $oasFixtureId"
$oasProcessTemp = Join-Path $oasTestRoot 'installer temporary files'
$oasInstallDirectory = Join-Path (Join-Path $oasTestRoot 'installation with spaces') 'OscumaAudioShare'
$oasForeignDirectory = Join-Path (Join-Path $oasTestRoot 'foreign directory') 'OscumaAudioShare'
$oasOutsideDirectory = Join-Path $oasTestRoot 'outside junction target'
$oasSavedDocs = Join-Path $oasTestRoot 'saved installed docs'
$oasInstalledDocs = Join-Path $oasInstallDirectory 'docs'
$oasApplication = Join-Path $oasInstallDirectory 'OscumaAudioShare.exe'
$oasUninstaller = Join-Path $oasInstallDirectory 'Uninstall.exe'
$oasUninstallerCopy = Join-Path $oasTestRoot 'uninstall test copy.exe'
$oasOwnedStartupCommand = '"' + $oasApplication + '"'
$oasForeignStartupCommand = '"' + (Join-Path $oasTestRoot 'another copy\OscumaAudioShare.exe') + '"'
$oasExtraRoot = Join-Path $oasInstallDirectory "user-file-$oasFixtureId.txt"
$oasExtraNested = Join-Path $oasInstalledDocs "user-file-$oasFixtureId.txt"
$oasSettingsExisted = Test-Path -LiteralPath $oasSettingsPath -PathType Leaf
$oasSettingsFolderExisted = Test-Path -LiteralPath $oasSettingsFolder -PathType Container
$oasSettingsBytes = $null
$oasSettingsWriteTime = $null
if ($oasSettingsExisted) {
    $oasSettingsBytes = [IO.File]::ReadAllBytes($oasSettingsPath)
    $oasSettingsWriteTime = [IO.File]::GetLastWriteTimeUtc($oasSettingsPath)
}
$oasPayloadHashes = [Collections.Generic.Dictionary[string,string]]::new([StringComparer]::OrdinalIgnoreCase)
foreach ($oasFile in Get-ChildItem -LiteralPath $PayloadPath -Recurse -File -Force) {
    $oasRelative = [IO.Path]::GetRelativePath($PayloadPath, $oasFile.FullName)
    $oasPayloadHashes.Add($oasRelative, (Get-FileDigest $oasFile.FullName))
}
Assert-Condition ($oasPayloadHashes.Count -gt 10 -and $oasPayloadHashes.ContainsKey('OscumaAudioShare.exe')) 'The test payload is incomplete.'

function Assert-Payload {
    foreach ($oasPair in $oasPayloadHashes.GetEnumerator()) {
        $oasTarget = Join-Path $oasInstallDirectory $oasPair.Key
        Assert-Condition (Test-Path -LiteralPath $oasTarget -PathType Leaf) "Missing installed file: $($oasPair.Key)"
        Assert-Condition ((Get-FileDigest $oasTarget) -eq $oasPair.Value) "Installed file differs from payload: $($oasPair.Key)"
    }
}
function Assert-InstalledState {
    Assert-Payload
    Assert-Condition (Test-Path -LiteralPath $oasUninstaller -PathType Leaf) 'The uninstaller was not written.'
    Assert-Condition (Test-Path -LiteralPath (Join-Path $oasInstallDirectory '.oscumaaudio-install.ini') -PathType Leaf) 'The installation marker is absent.'
    $oasInstallValues = Get-RegistryValues CurrentUser Registry64 $oasInstallKey
    $oasUninstallValues = Get-RegistryValues CurrentUser Registry64 $oasUninstallKey
    Assert-Condition ($null -ne $oasInstallValues -and $null -ne $oasUninstallValues) 'Missing per-user installation registration.'
    Assert-Condition (Same-Path ([string]$oasInstallValues.InstallLocation) $oasInstallDirectory) 'InstallLocation does not match the explicit /D target.'
    Assert-Condition (Same-Path ([string]$oasUninstallValues.InstallLocation) $oasInstallDirectory) 'Uninstall registration has the wrong location.'
    Assert-Condition ($oasUninstallValues.DisplayVersion -eq $ExpectedVersion) 'Uninstall registration has the wrong version.'
    Assert-Condition ($oasUninstallValues.UninstallString -eq ('"' + $oasUninstaller + '"')) 'UninstallString is not the quoted installed uninstaller.'
    foreach ($oasView in @([Microsoft.Win32.RegistryView]::Registry32, [Microsoft.Win32.RegistryView]::Registry64)) {
        Assert-Condition ($null -eq (Get-RegistryValues LocalMachine $oasView $oasUninstallKey)) 'Per-user setup unexpectedly registered a machine installation.'
    }
    Assert-Shortcut $oasMenuLink $oasApplication $oasInstallDirectory
    Assert-Shortcut $oasDesktopLink $oasApplication $oasInstallDirectory
    Assert-Condition ((Get-FileDigest $oasSettingsPath) -eq $oasExpectedSettingsHash) 'Installation modified the application preferences.'
}

try {
    $null = New-Item -ItemType Directory -Path $oasTestRoot
    $null = New-Item -ItemType Directory -Path $oasProcessTemp
    if (-not $oasSettingsExisted) {
        $null = New-Item -ItemType Directory -Path $oasSettingsFolder -Force
        [IO.File]::WriteAllText($oasSettingsPath, '{"SchemaVersion":1,"Port":53187,"DesktopPercent":37,"InstallerTest":"' + $oasFixtureId + '"}')
    }
    $oasExpectedSettingsHash = Get-FileDigest $oasSettingsPath

    Invoke-SetupCommand $InstallerPath ('/S /D=' + $oasInstallDirectory)
    Assert-InstalledState
    Assert-Condition ($null -eq (Get-StartupValue)) 'Fresh installation opted into Windows startup without permission.'
    Write-Host 'PASS fresh per-user setup, exact payload hashes, HKCU64, shortcuts and no application launch'

    [IO.File]::WriteAllText($oasExtraRoot, 'Keep the user file in the installation root.')
    [IO.File]::WriteAllText($oasExtraNested, 'Keep the user file in an installed subdirectory.')
    $oasRootHash = Get-FileDigest $oasExtraRoot
    $oasNestedHash = Get-FileDigest $oasExtraNested
    Invoke-SetupCommand $InstallerPath ('/S /D=' + $oasInstallDirectory)
    Assert-InstalledState
    Assert-Condition ((Get-FileDigest $oasExtraRoot) -eq $oasRootHash -and (Get-FileDigest $oasExtraNested) -eq $oasNestedHash) 'Reinstallation modified user files.'
    Write-Host 'PASS reinstallation preserves preferences and additional files'

    # Mark the first root payload file so a partial overwrite cannot hide behind
    # identical source hashes before setup eventually reaches the locked EXE.
    [string[]]$oasRootPayloadFiles = @($oasPayloadHashes.Keys | Where-Object { -not $_.Contains('\') -and -not $_.Contains('/') })
    [Array]::Sort($oasRootPayloadFiles, [StringComparer]::Ordinal)
    $oasGuardRelative = @($oasRootPayloadFiles | Where-Object { $_ -ne 'OscumaAudioShare.exe' })[0]
    $oasGuardFile = Join-Path $oasInstallDirectory $oasGuardRelative
    [IO.File]::WriteAllText($oasGuardFile, 'Preserve this temporary preflight sentinel before reporting the locked EXE.')
    $oasGuardHash = Get-FileDigest $oasGuardFile
    $oasLock = $null
    try {
        $oasLock = [IO.File]::Open($oasApplication, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::None)
        Invoke-SetupCommand $InstallerPath ('/S /D=' + $oasInstallDirectory) -ExpectFailure
        Assert-Condition ((Get-FileDigest $oasGuardFile) -eq $oasGuardHash) 'Setup overwrote a file before rejecting the locked application.'
    }
    finally {
        if ($null -ne $oasLock) { $oasLock.Dispose() }
        Copy-Item -LiteralPath (Join-Path $PayloadPath $oasGuardRelative) -Destination $oasGuardFile -Force
    }
    Assert-InstalledState
    Write-Host 'PASS a locked application aborts before replacing installed files'

    $null = New-Item -ItemType Directory -Path $oasForeignDirectory -Force
    $oasForeignFile = Join-Path $oasForeignDirectory 'unrelated.txt'
    [IO.File]::WriteAllText($oasForeignFile, 'Do not adopt this existing directory.')
    $oasForeignHash = Get-FileDigest $oasForeignFile
    Invoke-SetupCommand $InstallerPath ('/S /D=' + $oasForeignDirectory) -ExpectFailure
    Assert-Condition ((Get-FileDigest $oasForeignFile) -eq $oasForeignHash) 'Setup changed an unrelated directory.'
    Assert-Condition (@(Get-ChildItem -LiteralPath $oasForeignDirectory -Force).Count -eq 1) 'Setup wrote into an unrelated directory.'
    Assert-InstalledState
    Write-Host 'PASS a nonempty unowned directory is rejected without changing its contents'

    # The external sentinel deliberately has the name of an owned payload file.
    # A broad delete or a traversal through the junction would remove it.
    $null = New-Item -ItemType Directory -Path $oasOutsideDirectory
    $oasOutsideFile = Join-Path $oasOutsideDirectory 'architecture.md'
    [IO.File]::WriteAllText($oasOutsideFile, 'Outside the installation: preserve this file.')
    $oasOutsideHash = Get-FileDigest $oasOutsideFile
    Move-Item -LiteralPath $oasInstalledDocs -Destination $oasSavedDocs
    $null = New-Item -ItemType Junction -Path $oasInstalledDocs -Target $oasOutsideDirectory
    Copy-Item -LiteralPath $oasUninstaller -Destination $oasUninstallerCopy
    try {
        Invoke-SetupCommand $InstallerPath ('/S /D=' + $oasInstallDirectory) -ExpectFailure
        Invoke-SetupCommand $oasUninstallerCopy ('/S _?=' + $oasInstallDirectory) -ExpectFailure
        Assert-Condition ((Get-FileDigest $oasOutsideFile) -eq $oasOutsideHash) 'An installer followed a junction and modified an outside file.'
        Assert-Condition (@(Get-ChildItem -LiteralPath $oasOutsideDirectory -Force).Count -eq 1) 'An installer wrote through a junction.'
    }
    finally {
        Remove-TestJunction $oasInstalledDocs
        Move-Item -LiteralPath $oasSavedDocs -Destination $oasInstalledDocs
    }
    Assert-InstalledState
    Write-Host 'PASS install and uninstall reject a payload-directory junction before mutating files'

    # _?= disables the self-copy/relaunch behavior, so the waited process is the
    # actual uninstaller. It must be the final, unquoted NSIS argument.
    Set-TestStartupValue $oasOwnedStartupCommand
    Copy-Item -LiteralPath $oasUninstaller -Destination $oasUninstallerCopy -Force
    Invoke-SetupCommand $oasUninstallerCopy ('/S _?=' + $oasInstallDirectory)
    Assert-Condition ($null -eq (Get-StartupValue)) 'Uninstall retained the exact startup command owned by this installation.'
    foreach ($oasPair in $oasPayloadHashes.GetEnumerator()) {
        Assert-Condition (-not (Test-Path -LiteralPath (Join-Path $oasInstallDirectory $oasPair.Key))) "Uninstall left an owned payload file: $($oasPair.Key)"
    }
    foreach ($oasOwnFile in @($oasUninstaller, (Join-Path $oasInstallDirectory '.oscumaaudio-install.ini'), $oasMenuLink, $oasDesktopLink)) {
        Assert-Condition (-not (Test-Path -LiteralPath $oasOwnFile)) "Uninstall left an owned file: $oasOwnFile"
    }
    foreach ($oasKeyPath in @($oasInstallKey, $oasUninstallKey)) {
        Assert-Condition ($null -eq (Get-RegistryValues CurrentUser Registry64 $oasKeyPath)) 'Uninstall left the application registration.'
    }
    Assert-Condition ((Get-FileDigest $oasExtraRoot) -eq $oasRootHash -and (Get-FileDigest $oasExtraNested) -eq $oasNestedHash) 'Uninstall deleted or modified additional files.'
    Assert-Condition ((Get-FileDigest $oasSettingsPath) -eq $oasExpectedSettingsHash) 'Uninstall deleted or modified preferences.'
    Assert-Condition ((Get-FileDigest $oasOutsideFile) -eq $oasOutsideHash) 'Uninstall reached files outside the installation.'
    Write-Host 'PASS uninstall removes only packaged files, registration and shortcuts; user files and preferences survive'

    # A different copy can own the product's startup value. Installing and
    # uninstalling this fixture must leave that foreign command byte-for-byte.
    $oasInstallDirectory = Join-Path (Join-Path $oasTestRoot 'startup preservation') 'OscumaAudioShare'
    $oasApplication = Join-Path $oasInstallDirectory 'OscumaAudioShare.exe'
    $oasUninstaller = Join-Path $oasInstallDirectory 'Uninstall.exe'
    $oasInstalledDocs = Join-Path $oasInstallDirectory 'docs'
    Set-TestStartupValue $oasForeignStartupCommand
    Invoke-SetupCommand $InstallerPath ('/S /D=' + $oasInstallDirectory)
    Assert-Condition ((Get-StartupValue) -ceq $oasForeignStartupCommand) 'Install overwrote another copy''s startup command.'
    Copy-Item -LiteralPath $oasUninstaller -Destination $oasUninstallerCopy -Force
    Invoke-SetupCommand $oasUninstallerCopy ('/S _?=' + $oasInstallDirectory)
    Assert-Condition ((Get-StartupValue) -ceq $oasForeignStartupCommand) 'Uninstall removed another copy''s startup command.'
    Write-Host 'PASS startup remains opt-in; uninstall removes its exact command and preserves another copy'
}
finally {
    # Remove only this test's fixture and registrations that still identify it.
    # A failed assertion must never turn cleanup into a wildcard product removal.
    Remove-TestJunction $oasInstalledDocs
    foreach ($oasProcess in @(Get-Process -Name 'OscumaAudioShare' -ErrorAction SilentlyContinue)) {
        try { if (Same-Path $oasProcess.Path $oasApplication) { $oasProcess.Kill(); $null = $oasProcess.WaitForExit(10000) } } catch { }
    }
    foreach ($oasKeyPath in @($oasInstallKey, $oasUninstallKey)) {
        $oasValues = Get-RegistryValues CurrentUser Registry64 $oasKeyPath
        if ($null -ne $oasValues -and $oasValues.ContainsKey('InstallLocation') -and (Same-Path ([string]$oasValues.InstallLocation) $oasInstallDirectory)) {
            $oasRegistry = [Microsoft.Win32.RegistryKey]::OpenBaseKey([Microsoft.Win32.RegistryHive]::CurrentUser, [Microsoft.Win32.RegistryView]::Registry64)
            try { $oasRegistry.DeleteSubKeyTree($oasKeyPath, $false) } finally { $oasRegistry.Dispose() }
        }
    }
    $oasCurrentStartup = Get-StartupValue
    if ($oasCurrentStartup -ceq $oasOwnedStartupCommand -or $oasCurrentStartup -ceq $oasForeignStartupCommand) {
        $oasRegistry = [Microsoft.Win32.RegistryKey]::OpenBaseKey([Microsoft.Win32.RegistryHive]::CurrentUser, [Microsoft.Win32.RegistryView]::Registry64)
        try {
            $oasRun = $oasRegistry.OpenSubKey($oasStartupKey, $true)
            if ($null -ne $oasRun) {
                try { $oasRun.DeleteValue($oasStartupValue, $false) } finally { $oasRun.Dispose() }
            }
        }
        finally { $oasRegistry.Dispose() }
    }
    Remove-OwnedShortcut $oasMenuLink $oasApplication
    Remove-OwnedShortcut $oasDesktopLink $oasApplication
    if ((Test-Path -LiteralPath $oasMenuFolder -PathType Container) -and @(Get-ChildItem -LiteralPath $oasMenuFolder -Force).Count -eq 0) {
        [IO.Directory]::Delete($oasMenuFolder)
    }
    if ($oasSettingsExisted) {
        $null = New-Item -ItemType Directory -Path $oasSettingsFolder -Force
        [IO.File]::WriteAllBytes($oasSettingsPath, $oasSettingsBytes)
        [IO.File]::SetLastWriteTimeUtc($oasSettingsPath, $oasSettingsWriteTime)
    }
    else {
        if (Test-Path -LiteralPath $oasSettingsPath -PathType Leaf) { Remove-Item -LiteralPath $oasSettingsPath }
        if (-not $oasSettingsFolderExisted -and (Test-Path -LiteralPath $oasSettingsFolder -PathType Container) -and @(Get-ChildItem -LiteralPath $oasSettingsFolder -Force).Count -eq 0) {
            [IO.Directory]::Delete($oasSettingsFolder)
        }
    }
    if (Test-Path -LiteralPath $oasTestRoot -PathType Container) { Remove-Item -LiteralPath $oasTestRoot -Recurse -Force }
}
