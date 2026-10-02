param([switch]$Uninstall, [switch]$DownloadOnly)
$ErrorActionPreference = 'Stop'
if (![Environment]::Is64BitProcess) { throw 'Run this script in 64-bit PowerShell.' }
$root = Split-Path $PSScriptRoot -Parent
$cache = Join-Path $root '.local/obs'
$install = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Veylo/VirtualCamera'
$dll = Join-Path $install 'obs-virtualcam-module64.dll'
$id = '{A3FCE0F5-3493-419F-958A-ABA1250EC20B}'
$class = "Software\Classes\CLSID\$id"
$instance = "Software\Classes\CLSID\{860BB310-5D01-11D0-BD3B-00A0C911CE86}\Instance\$id"
$user = [Microsoft.Win32.Registry]::CurrentUser
if ($Uninstall) {
    $owned = $user.OpenSubKey($class)
    if (!$owned) { Write-Host 'No Veylo-managed camera registration to remove.'; exit 0 }
    try { $managed = $owned.GetValue('VeyloManagedPath') } finally { $owned.Dispose() }
    $server = $user.OpenSubKey("$class\InprocServer32")
    try { $registered = if ($server) { $server.GetValue('') } else { '' } } finally { if ($server) { $server.Dispose() } }
    if ($managed -ne $dll -or $registered -ne $dll) { throw 'Registration is not owned by this setup; refusing to remove it.' }
    $user.DeleteSubKeyTree($instance, $false)
    $user.DeleteSubKeyTree($class, $false)
    Write-Host 'Removed current-user camera registration. Retained DLL/license files so an already-open consumer can finish safely.'
    exit 0
}
New-Item -ItemType Directory -Force -Path $cache | Out-Null
$archive = Join-Path $cache 'obs.zip'
if (!(Test-Path -LiteralPath $archive)) {
    Invoke-WebRequest -UseBasicParsing -Uri 'https://github.com/obsproject/obs-studio/releases/download/32.2.2/OBS-Studio-32.2.2-Windows-x64.zip' -OutFile $archive
}
if ((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -ne '4d6e40e3ab155f56b30de517380566a206d74b63cdf5ad49aa596924768f97e1') {
    throw 'OBS archive hash mismatch. Remove .local/obs/obs.zip and retry.'
}
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [IO.Compression.ZipFile]::OpenRead($archive)
try {
    foreach ($pair in @(@('data/obs-plugins/win-dshow/obs-virtualcam-module64.dll','obs-virtualcam-module64.dll'), @('data/obs-studio/license/gplv2.txt','OBS.LICENSE.txt'))) {
        $entry = $zip.GetEntry($pair[0]); if (!$entry) { throw "Missing expected archive entry: $($pair[0])" }
        [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,(Join-Path $cache $pair[1]),$true)
    }
} finally { $zip.Dispose() }
$signature = Get-AuthenticodeSignature (Join-Path $cache 'obs-virtualcam-module64.dll')
if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch 'OBS Project') { throw 'Expected a valid OBS Project signature.' }
if ($DownloadOnly) { Write-Host "Verified OBS 32.2.2 component in $cache. No registration changed."; exit 0 }
$existing = [Microsoft.Win32.Registry]::ClassesRoot.OpenSubKey("CLSID\$id\InprocServer32")
try { $existingPath = if ($existing) { $existing.GetValue('') } else { '' } } finally { if ($existing) { $existing.Dispose() } }
if ($existingPath -and $existingPath -ne $dll) {
    if (!(Test-Path -LiteralPath $existingPath)) { throw "Existing OBS camera registration points to a missing file: $existingPath. Repair or uninstall that OBS installation first; this script will not replace it." }
    Write-Host "Using existing OBS camera registration: $existingPath. No registration changed."
    exit 0
}
New-Item -ItemType Directory -Force -Path $install | Out-Null
# Avoid replacing a DLL currently loaded by a consumer when it already has the correct content.
$source = Join-Path $cache 'obs-virtualcam-module64.dll'
if (!(Test-Path -LiteralPath $dll) -or (Get-FileHash -LiteralPath $dll).Hash -ne (Get-FileHash -LiteralPath $source).Hash) {
    Copy-Item -LiteralPath $source -Destination $dll
}
Copy-Item -LiteralPath (Join-Path $cache 'OBS.LICENSE.txt') -Destination (Join-Path $install 'OBS.LICENSE.txt') -Force
# Current-user COM registration and capture-device enumeration only; no system registration or driver changes.
$key = $user.CreateSubKey($class)
try { $key.SetValue('', 'Veylo Camera'); $key.SetValue('VeyloManagedPath', $dll) } finally { $key.Dispose() }
$key = $user.CreateSubKey("$class\InprocServer32")
try { $key.SetValue('', $dll); $key.SetValue('ThreadingModel', 'Both') } finally { $key.Dispose() }
$key = $user.CreateSubKey($instance)
try { $key.SetValue('CLSID', $id); $key.SetValue('FriendlyName', 'Veylo Camera') } finally { $key.Dispose() }
Write-Host 'Registered Veylo Camera for current-user 64-bit desktop consumers. Restart consumers to refresh camera lists.'
Write-Host 'To remove only this registration: powershell -File scripts/Setup-VirtualCamera.ps1 -Uninstall'
