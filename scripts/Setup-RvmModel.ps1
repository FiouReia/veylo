$ErrorActionPreference = 'Stop'
$directory = Join-Path (Split-Path -Parent $PSScriptRoot) 'models'
New-Item -ItemType Directory -Path $directory -Force | Out-Null
$destination = Join-Path $directory 'rvm_mobilenetv3_fp32.onnx'
$hash = '88d4531297118f595bf2fd60f6f566aec2e559393802d1f436c380f0cbbd2828'
$size = 14975696
if ((Test-Path -LiteralPath $destination) -and (Get-Item -LiteralPath $destination).Length -eq $size -and (Get-FileHash -LiteralPath $destination -Algorithm SHA256).Hash -eq $hash) {
    Write-Output 'RVM MobileNetV3 is already present and verified.'
    exit 0
}
$temporary = Join-Path $directory ('rvm-' + [Guid]::NewGuid().ToString('N') + '.download')
try {
    Invoke-WebRequest -UseBasicParsing -Uri 'https://github.com/PeterL1n/RobustVideoMatting/releases/download/v1.0.0/rvm_mobilenetv3_fp32.onnx' -OutFile $temporary -TimeoutSec 120
    if ((Get-Item -LiteralPath $temporary).Length -ne $size -or (Get-FileHash -LiteralPath $temporary -Algorithm SHA256).Hash -ne $hash) {
        throw 'RVM model length or SHA-256 mismatch. The downloaded artifact will not be used.'
    }
    Move-Item -LiteralPath $temporary -Destination $destination -Force
    Write-Output 'Downloaded and verified RVM MobileNetV3. Rebuild to copy the model into application output.'
}
finally { if (Test-Path -LiteralPath $temporary) { Remove-Item -LiteralPath $temporary } }
