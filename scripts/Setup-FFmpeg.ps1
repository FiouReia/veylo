$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$destination = Join-Path $root '.local/ffmpeg'
New-Item -ItemType Directory -Force -Path $destination | Out-Null
$archive = Join-Path $destination 'ffmpeg.zip'
$url = 'https://github.com/GyanD/codexffmpeg/releases/download/9.0.2/ffmpeg-9.0.2-essentials_build.zip'
if (!(Test-Path -LiteralPath $archive)) { Invoke-WebRequest -Uri $url -OutFile $archive -UseBasicParsing }
if ((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -ne '60f467265b1e312373dbcd92200c2618a74850f98d3d078e94296bb3fa2047ba') {
    throw 'FFmpeg archive hash mismatch. Remove .local/ffmpeg/ffmpeg.zip and retry.'
}
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [IO.Compression.ZipFile]::OpenRead($archive)
try {
    foreach ($name in @('bin/ffmpeg.exe','LICENSE','README.txt')) {
        $entry = $zip.Entries | Where-Object { $_.FullName -eq "ffmpeg-9.0.2-essentials_build/$name" } | Select-Object -First 1
        if (!$entry) { throw "Missing expected archive entry: $name" }
        [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, (Join-Path $destination ([IO.Path]::GetFileName($name))), $true)
    }
} finally { $zip.Dispose() }
Write-Host "Verified FFmpeg 9.0.2 installed at $destination. Rebuild Veylo to copy the decoder and license."
