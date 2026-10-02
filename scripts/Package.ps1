param([ValidatePattern('^\d+\.\d+\.\d+([.-][A-Za-z0-9]+)*$')][string]$Version = '0.7.0')
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$output = Join-Path $root '.local\packages'
[void](New-Item -ItemType Directory -Path $output -Force)
$stage = Join-Path $output ("Veylo-$Version-" + [guid]::NewGuid().ToString('N'))
[void](New-Item -ItemType Directory -Path $stage)
& dotnet publish (Join-Path $root 'src\Veylo.App\Veylo.App.csproj') -c Release --no-restore --self-contained false -p:Version=$Version -o $stage
if ($LASTEXITCODE -ne 0) { throw 'Publish failed; package was not created.' }
Copy-Item -LiteralPath (Join-Path $root 'docs') -Destination $stage -Recurse
Copy-Item -LiteralPath (Join-Path $root 'README.md') -Destination $stage
$scripts = Join-Path $stage 'scripts'
[void](New-Item -ItemType Directory -Path $scripts)
foreach ($name in @('Install.ps1', 'Collect-Diagnostics.ps1', 'Setup-VirtualCamera.ps1')) {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $name) -Destination $scripts
}
foreach ($required in @('Veylo.App.exe', 'DirectML.dll', 'Models\PPHumanSeg.LICENSE.txt', 'Models\RVM.LICENSE.txt')) {
    if (-not (Test-Path -LiteralPath (Join-Path $stage $required))) { throw "Package missing $required" }
}
$files = @(Get-ChildItem -LiteralPath $stage -Recurse -File | ForEach-Object {
    [ordered]@{ Path = $_.FullName.Substring($stage.Length + 1); Sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash }
})
[ordered]@{ Product = 'Veylo'; Version = $Version; Architecture = 'x64'; Runtime = '.NET 10 Desktop Runtime x64'; Files = $files } |
    ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $stage 'package.json') -Encoding UTF8
$zip = Join-Path $output "Veylo-$Version-win-x64.zip"
if (Test-Path -LiteralPath $zip) { throw "Package already exists: $zip. Choose a new version or archive the existing package." }
Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $zip -CompressionLevel Optimal
(Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash | Set-Content -LiteralPath ($zip + '.sha256') -Encoding ASCII
Write-Output "Package: $zip"
Write-Output "Staging: $stage"
Write-Output 'Framework-dependent: install .NET 10 Desktop Runtime x64. Optional models and FFmpeg are included only if set up before publishing.'
