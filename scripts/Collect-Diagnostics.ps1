param(
    [string]$DataDirectory = (Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Veylo'),
    [string]$OutputDirectory = (Join-Path ([Environment]::GetFolderPath('Desktop')) 'Veylo-Diagnostics')
)
$ErrorActionPreference = 'Stop'
$bundle = Join-Path ([IO.Path]::GetFullPath($OutputDirectory)) ('veylo-' + [guid]::NewGuid().ToString('N'))
[void](New-Item -ItemType Directory -Path $bundle -Force)
$logs = Join-Path $DataDirectory 'Logs'
if (Test-Path -LiteralPath $logs) {
    Get-ChildItem -LiteralPath $logs -Filter 'veylo-*.jsonl' -File | Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 3 | ForEach-Object {
        if ($_.Length -le 11MB) { Copy-Item -LiteralPath $_.FullName -Destination $bundle }
    }
}
[ordered]@{ CollectedUtc = [DateTime]::UtcNow.ToString('o'); OS = [Environment]::OSVersion.VersionString;
    Is64BitOS = [Environment]::Is64BitOperatingSystem; LogicalProcessors = [Environment]::ProcessorCount } |
    ConvertTo-Json | Set-Content -LiteralPath (Join-Path $bundle 'environment.json') -Encoding UTF8
$zip = $bundle + '.zip'
Compress-Archive -Path (Join-Path $bundle '*') -DestinationPath $zip
Write-Output "Diagnostics: $zip"
Write-Output 'Review before sharing: logs can contain local file paths and exception details. No settings, video frames or media files are included. Nothing is uploaded.'
