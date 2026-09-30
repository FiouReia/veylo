$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$directory = Join-Path $root 'models'
New-Item -ItemType Directory -Path $directory -Force | Out-Null
$destination = Join-Path $directory 'human_segmentation_pphumanseg_2023mar.onnx'
$hash = '552d8a984054e59b5d773d24b9b12022b22046ceb2bbc4c9aaeaceb36a9ddf24'
$size = 6163938
if ((Test-Path -LiteralPath $destination) -and (Get-Item -LiteralPath $destination).Length -eq $size -and (Get-FileHash -LiteralPath $destination -Algorithm SHA256).Hash -eq $hash) {
    Write-Output 'PP-HumanSeg is already present and verified.'
    exit 0
}
$revision = '47534e27c9851bb1128ccc0102f1145e27f23f98'
$uri = "https://media.githubusercontent.com/media/opencv/opencv_zoo/$revision/models/human_segmentation_pphumanseg/human_segmentation_pphumanseg_2023mar.onnx"
$temporary = Join-Path $directory ('model-' + [Guid]::NewGuid().ToString('N') + '.download')
try {
    Invoke-WebRequest -UseBasicParsing -Uri $uri -OutFile $temporary -TimeoutSec 120
    if ((Get-Item -LiteralPath $temporary).Length -ne $size -or (Get-FileHash -LiteralPath $temporary -Algorithm SHA256).Hash -ne $hash) {
        throw 'Model length or SHA-256 mismatch. The downloaded artifact will not be used.'
    }
    Move-Item -LiteralPath $temporary -Destination $destination -Force
    Write-Output 'Downloaded and verified PP-HumanSeg (6,163,938 bytes). Rebuild the application to copy the model to its output.'
}
finally {
    if (Test-Path -LiteralPath $temporary) { Remove-Item -LiteralPath $temporary }
}
