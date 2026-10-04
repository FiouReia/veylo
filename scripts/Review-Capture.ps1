param([int]$DurationSeconds=90)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type -AssemblyName PresentationCore
$root=Split-Path -Parent $PSScriptRoot
$artifacts=Join-Path $root ('.local/capture-review-'+[guid]::NewGuid().ToString('N'))
[void](New-Item -ItemType Directory -Path $artifacts)
$profile=Join-Path $artifacts 'profile'
[void](New-Item -ItemType Directory -Path $profile)
@{Version=1;PhotoDirectory=$artifacts;VideoDirectory=$artifacts;RecordingFps=30;RecordingHighQuality=$true} | ConvertTo-Json | Set-Content (Join-Path $profile 'settings.json')
$previous=$env:VEYLO_DATA_DIRECTORY
$env:VEYLO_DATA_DIRECTORY=$profile
try {$process=Start-Process (Join-Path $root 'src/Veylo.App/bin/Release/net10.0-windows10.0.19041.0/Veylo.App.exe') -WindowStyle Hidden -PassThru}
finally {$env:VEYLO_DATA_DIRECTORY=$previous}
function Find([string]$name,[System.Windows.Automation.ControlType]$type=[System.Windows.Automation.ControlType]::Button) {
 $a=New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty,$process.Id)
 $b=New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty,$name)
 $c=New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty,$type)
 $condition=New-Object System.Windows.Automation.AndCondition($a,$b,$c)
 [System.Windows.Automation.AutomationElement]::RootElement.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$condition)
}
function Wait-For([scriptblock]$condition,[string]$label) {
 $deadline=[DateTime]::UtcNow.AddSeconds(40)
 do {if(&$condition){return}; if($process.HasExited){throw "App exited: $label"};Start-Sleep -Milliseconds 200} while([DateTime]::UtcNow -lt $deadline)
 throw "Timed out: $label"
}
function Invoke([string]$name) {Write-Host $name; Wait-For {(Find $name).Current.IsEnabled} $name; (Find $name).GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()}
function Select-Choice([string]$name,[string]$value) {
 $combo=Find $name ([System.Windows.Automation.ControlType]::ComboBox)
 $expand=$combo.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
 $expand.Expand()
 try {
  $condition=New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty,[System.Windows.Automation.ControlType]::ListItem)
  $items=$combo.FindAll([System.Windows.Automation.TreeScope]::Descendants,$condition)
  $item=$items | Where-Object {$_.Current.Name -eq $value} | Select-Object -First 1
  if(-not $item){throw "Missing choice $value"}
  $item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
 }
 finally {$expand.Collapse()}
}
try {
 Wait-For {Find 'Start Camera'} 'main window'
 Wait-For {(Find 'Start Camera').Current.IsEnabled} 'camera discovery'
 if((Find 'Take photo').Current.IsEnabled){throw 'Photo enabled before camera start'}
 Invoke 'Start Camera'
 Wait-For {(Find 'Take photo').Current.IsEnabled} 'processed frames'
 Invoke 'Settings'
 Select-Choice 'Processing' 'RVM MobileNetV3'
 Select-Choice 'Background' 'None'
 Wait-For {(Find 'Take photo').Current.IsEnabled} 'transparent processed frame'
 Invoke 'Take photo'
 Wait-For {@(Get-ChildItem $artifacts -Filter *.png).Count -eq 1} 'transparent photo'
 $photo=(Get-ChildItem $artifacts -Filter *.png)[0].FullName
 $stream=[IO.File]::OpenRead($photo)
 try {
  $decoder=New-Object System.Windows.Media.Imaging.PngBitmapDecoder($stream,[System.Windows.Media.Imaging.BitmapCreateOptions]::PreservePixelFormat,[System.Windows.Media.Imaging.BitmapCacheOption]::OnLoad)
  $bitmap=New-Object System.Windows.Media.Imaging.FormatConvertedBitmap($decoder.Frames[0],[System.Windows.Media.PixelFormats]::Bgra32,$null,0)
  $pixels=New-Object byte[] ($bitmap.PixelWidth*$bitmap.PixelHeight*4)
  $bitmap.CopyPixels($pixels,$bitmap.PixelWidth*4,0)
  $transparent=0;$smooth=0
  for($i=3;$i -lt $pixels.Length;$i+=4){if($pixels[$i] -eq 0){$transparent++};if($pixels[$i] -gt 0 -and $pixels[$i] -lt 255){$smooth++}}
  if($transparent -eq 0 -or $smooth -eq 0){throw 'PNG does not contain transparent and smooth alpha pixels'}
 } finally {$stream.Dispose()}
 Invoke 'Record'
 Wait-For {Find 'Stop recording'} 'recording started'
 Invoke 'Start virtual camera'
 $memory=@()
 for($elapsed=0;$elapsed -lt $DurationSeconds;$elapsed+=5) {
  Start-Sleep -Seconds 5
  $process.Refresh();$memory+= [math]::Round($process.PrivateMemorySize64/1MB,1)
  if(-not (Find 'Stop recording')){throw 'Recording ended unexpectedly'}
  if($elapsed -eq 10){Invoke 'Take photo'}
 }
 $memory | ConvertTo-Json | Set-Content (Join-Path $artifacts 'memory.json')
 Invoke 'Stop / Cancel'
 Wait-For {@(Get-ChildItem $artifacts -Filter *.mp4).Count -eq 1 -and @(Get-ChildItem $artifacts -Filter *.partial.mp4).Count -eq 0} 'stop finalization'
 Invoke 'Start Camera'
 Wait-For {(Find 'Record').Current.IsEnabled} 'restart'
 Invoke 'Record'
 Wait-For {Find 'Stop recording'} 'second recording'
 Start-Sleep -Seconds 3
 $main=Find 'Veylo Live Camera' ([System.Windows.Automation.ControlType]::Window)
 $main.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close()
 if(-not $process.WaitForExit(25000) -or $process.ExitCode -ne 0){throw 'App failed clean close'}
 if(@(Get-ChildItem $artifacts -Filter *.mp4).Count -ne 2 -or @(Get-ChildItem $artifacts -Filter *.partial.mp4).Count){throw 'Close finalization failed'}
 [ordered]@{Artifacts=$artifacts;TransparentPixels=$transparent;SmoothAlphaPixels=$smooth;PrivateMemoryMB=$memory;Photos=@(Get-ChildItem $artifacts -Filter *.png).Count;Recordings=2;StopFinalized=$true;CloseFinalized=$true} | ConvertTo-Json | Tee-Object -FilePath (Join-Path $artifacts 'result.json')
} finally {if(-not $process.HasExited){Stop-Process -Id $process.Id -Force};$process.Dispose()}
