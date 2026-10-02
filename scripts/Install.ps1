param(
    [string]$InstallRoot = (Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Veylo\App'),
    [switch]$NoShortcut,
    [switch]$Uninstall
)
$ErrorActionPreference = 'Stop'
$package = Split-Path -Parent $PSScriptRoot
$manifest = Get-Content -LiteralPath (Join-Path $package 'package.json') -Raw | ConvertFrom-Json
if ($manifest.Product -ne 'Veylo' -or $manifest.Version -notmatch '^\d+\.\d+\.\d+([.-][A-Za-z0-9]+)*$') { throw 'Invalid Veylo package manifest.' }
$installBase = [IO.Path]::GetFullPath($InstallRoot).TrimEnd('\')
$target = [IO.Path]::GetFullPath((Join-Path $installBase $manifest.Version))
if (-not $target.StartsWith($installBase + '\', [StringComparison]::OrdinalIgnoreCase)) { throw 'Install path escaped the selected root.' }
$existingAncestor = $installBase
while (-not (Test-Path -LiteralPath $existingAncestor)) { $existingAncestor = Split-Path -Parent $existingAncestor }
if ($existingAncestor) {
    $ancestor = Get-Item -LiteralPath $existingAncestor
    while ($null -ne $ancestor) {
        if ($ancestor.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Installation through junctions or symbolic links is not supported.' }
        $ancestor = $ancestor.Parent
    }
}
$marker = Join-Path $target '.veylo-install'
$shortcutPath = Join-Path ([Environment]::GetFolderPath('Programs')) 'Veylo.lnk'
if ($Uninstall) {
    if (@(Get-Process -Name Veylo.App -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq (Join-Path $target 'Veylo.App.exe') }).Count) { throw 'Close this version of Veylo before uninstalling.' }
    if (-not (Test-Path -LiteralPath $marker) -or (Get-Content -LiteralPath $marker -Raw).Trim() -ne $manifest.Version) { throw 'Refusing to remove a folder without this version ownership marker.' }
    if ((Get-Item -LiteralPath $target).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Refusing to remove a linked installation.' }
    if (@(Get-ChildItem -LiteralPath $target -Recurse -Force | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint }).Count) { throw 'Refusing to remove an installation containing links.' }
    if (-not $NoShortcut -and (Test-Path -LiteralPath $shortcutPath)) {
        $shortcut = (New-Object -ComObject WScript.Shell).CreateShortcut($shortcutPath)
        if ($shortcut.TargetPath -eq (Join-Path $target 'Veylo.App.exe')) { Remove-Item -LiteralPath $shortcutPath }
    }
    Remove-Item -LiteralPath $target -Recurse -Force
    Write-Output "Removed Veylo $($manifest.Version). Preferences and virtual-camera registration were retained."
    return
}
if (-not [Environment]::Is64BitOperatingSystem) { throw 'Veylo requires Windows x64.' }
foreach ($entry in $manifest.Files) {
    $file = [IO.Path]::GetFullPath((Join-Path $package $entry.Path))
    if (-not $file.StartsWith($package + '\', [StringComparison]::OrdinalIgnoreCase)) { throw 'Package file path escaped its root.' }
    if ((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne $entry.Sha256) { throw "Package integrity check failed: $($entry.Path)" }
}
if (Test-Path -LiteralPath $target) { throw "Version already installed at $target. Launch it directly for rollback; close Veylo and uninstall this version before reinstalling it." }
[void](New-Item -ItemType Directory -Path $installBase -Force)
$staging = Join-Path $installBase ('.staging-' + [guid]::NewGuid().ToString('N'))
[void](New-Item -ItemType Directory -Path $staging)
foreach ($entry in $manifest.Files) {
    $destination = [IO.Path]::GetFullPath((Join-Path $staging $entry.Path))
    if (-not $destination.StartsWith($staging + '\', [StringComparison]::OrdinalIgnoreCase)) { throw 'Invalid destination.' }
    [void](New-Item -ItemType Directory -Path (Split-Path -Parent $destination) -Force)
    Copy-Item -LiteralPath (Join-Path $package $entry.Path) -Destination $destination
    if ((Get-FileHash -LiteralPath $destination -Algorithm SHA256).Hash -ne $entry.Sha256) { throw 'Installed copy failed integrity verification.' }
}
Copy-Item -LiteralPath (Join-Path $package 'package.json') -Destination $staging
$manifest.Version | Set-Content -LiteralPath (Join-Path $staging '.veylo-install') -Encoding ASCII
# Both resolved paths are immediate children of the verified installation root.
Move-Item -LiteralPath $staging -Destination $target
if (-not $NoShortcut) {
    $shortcut = (New-Object -ComObject WScript.Shell).CreateShortcut($shortcutPath)
    $shortcut.TargetPath = Join-Path $target 'Veylo.App.exe'
    $shortcut.WorkingDirectory = $target
    $shortcut.Save()
}
Write-Output "Installed Veylo $($manifest.Version): $target"
Write-Output 'Requires .NET 10 Desktop Runtime x64. Start Veylo from the Start menu or Veylo.App.exe.'
