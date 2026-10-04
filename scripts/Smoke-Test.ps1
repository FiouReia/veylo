param(
    [switch]$Capture,
    [switch]$Photos,
    [string]$ExecutablePath = '',
    [switch]$Effects,
    [switch]$Ai,
    [switch]$Rvm,
    [switch]$Acceleration,
    [switch]$Backgrounds,
    [switch]$VirtualCamera,
    [string]$ImageBackground = '',
    [string]$VideoBackground = '',
    [ValidateRange(1, 300)][int]$DurationSeconds = 30,
    [ValidateRange(0, 8192)][int]$ModeWidth = 0,
    [ValidateRange(0, 8192)][int]$ModeHeight = 0
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type @'
using System;
using System.Text;
using System.Runtime.InteropServices;
public static class VeyloFileDialog {
    public delegate bool Callback(IntPtr handle, IntPtr state);
    [DllImport("user32.dll")] public static extern bool EnumChildWindows(IntPtr parent, Callback callback, IntPtr state);
    [DllImport("user32.dll")] public static extern int GetDlgCtrlID(IntPtr handle);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetClassName(IntPtr handle, StringBuilder text, int length);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern IntPtr SendMessage(IntPtr handle, uint message, IntPtr wparam, string text);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr handle, uint message, IntPtr wparam, IntPtr lparam);
    public static IntPtr FileNameEdit(IntPtr dialog) {
        IntPtr result = IntPtr.Zero;
        EnumChildWindows(dialog, (h, s) => {
            var name = new StringBuilder(64); GetClassName(h, name, 64);
            if (GetDlgCtrlID(h) == 1148 && name.ToString() == "Edit") result = h;
            return true;
        }, IntPtr.Zero);
        return result;
    }
}
'@
$projectRoot = Split-Path -Parent $PSScriptRoot
$executable = Join-Path $projectRoot 'src\Veylo.App\bin\Release\net10.0-windows10.0.19041.0\Veylo.App.exe'
if ($ExecutablePath) { $executable = [IO.Path]::GetFullPath($ExecutablePath) }
if (-not (Test-Path -LiteralPath $executable)) { throw 'Build Release first: dotnet build Veylo.sln -c Release' }
$previousDataDirectory = $env:VEYLO_DATA_DIRECTORY
$testDataDirectory = Join-Path $projectRoot ('.local\smoke-profile-' + [guid]::NewGuid().ToString('N'))
if ($Photos) {
    [void](New-Item -ItemType Directory -Path $testDataDirectory -Force)
    @{Version=1;PhotoDirectory=$testDataDirectory;VideoDirectory=$testDataDirectory} | ConvertTo-Json | Set-Content (Join-Path $testDataDirectory 'settings.json')
}
$env:VEYLO_DATA_DIRECTORY = $testDataDirectory
try { $process = Start-Process -FilePath $executable -WorkingDirectory $projectRoot -WindowStyle Hidden -PassThru }
finally { $env:VEYLO_DATA_DIRECTORY = $previousDataDirectory }
$result = [ordered]@{ ProcessId = $process.Id; Camera = ''; Mode = ''; DiscoveryStatus = ''; RefreshResponsive = $false; CaptureChecked = $false; EffectSamples = @(); CaptureStarts = 0; CleanExit = $false }
$window = $null

function Wait-Until([scriptblock]$Check, [string]$Description, [int]$Seconds = 20) {
    $deadline = [DateTime]::UtcNow.AddSeconds($Seconds)
    do {
        if (& $Check) { return }
        if ($process.HasExited) { throw "App exited during $Description (exit $($process.ExitCode))." }
        Start-Sleep -Milliseconds 100
    } while ([DateTime]::UtcNow -lt $deadline)
    throw "Timed out: $Description"
}
function Find-AppElement($condition) {
    $found = $window.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
    if ($found) { return $found }
    $owned = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty, $process.Id)
    foreach ($appWindow in [System.Windows.Automation.AutomationElement]::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children, $owned)) {
        $found = $appWindow.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
        if ($found) { return $found }
    }
    return $null
}
function Find-Name([string]$Name) {
    $nameCondition = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, $Name)
    $type = if ($Name -in @('Camera','Resolution and frame rate','Processing','Background','Theme')) { [System.Windows.Automation.ControlType]::ComboBox } else { [System.Windows.Automation.ControlType]::Button }
    $typeCondition = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, $type)
    $condition = New-Object System.Windows.Automation.AndCondition($nameCondition, $typeCondition)
    return Find-AppElement $condition
}
function Find-Id([string]$Id) {
    $condition = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty, $Id)
    return Find-AppElement $condition
}
function Invoke-Button([string]$Name) {
    $button = Find-Name $Name
    if (-not $button.Current.IsEnabled) { throw "Button disabled: $Name" }
    $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
}
function Selected-Name([string]$ComboName) {
    $items = (Find-Name $ComboName).GetCurrentPattern([System.Windows.Automation.SelectionPattern]::Pattern).Current.GetSelection()
    if ($items.Length -gt 0) { return $items[0].Current.Name }
    return ''
}
function Select-Item([string]$ComboName, [scriptblock]$MatchesItem) {
    $combo = Find-Name $ComboName
    if (-not $combo.Current.IsEnabled) { throw "Picker disabled: $ComboName" }
    $expansion = $combo.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
    $expansion.Expand()
    try {
        $condition = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)
        $items = $combo.FindAll([System.Windows.Automation.TreeScope]::Descendants, $condition)
        $selected = $null
        foreach ($item in $items) { if (& $MatchesItem $item.Current.Name) { $selected = $item; break } }
        if ($null -eq $selected) { throw "Requested item is unavailable in $ComboName." }
        $selected.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    }
    finally { $expansion.Collapse() }
}
function Read-Metrics {
    $text = (Find-Id 'CameraMetrics').Current.Name
    $pattern = '(?s)Capture: ([0-9.]+) FPS\s+Processing: ([0-9.]+) FPS\s+Preview: ([0-9.]+) FPS\s+Processing time: ([0-9.]+) ms\s+Callback.*?preview: ([0-9.]+) ms\s+Dropped: ([0-9]+)'
    if ($text -notmatch $pattern) { return $null }
    return [pscustomobject]@{ CaptureFps = [double]$Matches[1]; ProcessingFps = [double]$Matches[2]; PreviewFps = [double]$Matches[3]; ProcessingMs = [double]$Matches[4]; LatencyMs = [double]$Matches[5]; Dropped = [long]$Matches[6]; Text = $text }
}
function Choose-BackgroundFile([string]$Button, [string]$Path) {
    if (!(Test-Path -LiteralPath $Path)) { throw "Missing background fixture: $Path" }
    Invoke-Button $Button
    $script:fileDialog = $null
    Wait-Until {
        $condition = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ClassNameProperty, '#32770')
        $script:fileDialog = $window.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
        return $null -ne $script:fileDialog
    } 'file dialog'
    $script:fileNameHandle = [IntPtr]::Zero
    Wait-Until {
        $script:fileNameHandle = [VeyloFileDialog]::FileNameEdit([IntPtr]$fileDialog.Current.NativeWindowHandle)
        return $script:fileNameHandle -ne [IntPtr]::Zero
    } 'file name input'
    [void][VeyloFileDialog]::SendMessage($fileNameHandle, 12, [IntPtr]::Zero, [IO.Path]::GetFullPath($Path))
    [void][VeyloFileDialog]::PostMessage([IntPtr]$fileDialog.Current.NativeWindowHandle, 273, [IntPtr]1, [IntPtr]::Zero)
    Wait-Until { (Find-Id 'BackgroundStatus').Current.Name -like 'Selected *' -or (Find-Id 'BackgroundStatus').Current.Name -like 'Video looping*' } 'background loaded'
}
function Measure-Effect([string]$Name) {
    Select-Item 'Processing' { param($itemName) $itemName -eq $Name }
    Wait-Until { (Selected-Name 'Processing') -eq $Name } "select $Name"
    if ($Name -like 'AI background removal*' -or $Name -like 'RVM MobileNetV3*') {
        $modelLabel = if ($Name -like 'AI*') { 'PP-HumanSeg /' } else { 'RVM MobileNetV3 /' }
        Wait-Until {
            $m = Read-Metrics
            $null -ne $m -and $m.ProcessingFps -gt 0 -and $m.Text.Contains($modelLabel) -and $m.Text -notmatch 'waiting|Loading'
        } "first processed frame for $Name"
    }
    # Skip in-flight frames from the previous effect and three metric windows.
    Start-Sleep -Seconds 3
    $before = Read-Metrics
    $samples = @()
    $process.Refresh()
    $cpuStart = $process.TotalProcessorTime.TotalSeconds
    $measurement = [Diagnostics.Stopwatch]::StartNew()
    for ($index = 0; $index -lt $DurationSeconds; $index++) {
        Start-Sleep -Seconds 1
        $sample = Read-Metrics
        if ($null -eq $sample) { throw 'Preview metrics unavailable while capturing.' }
        $samples += $sample
    }
    $process.Refresh()
    $last = $samples[-1]
    return [pscustomobject]@{
        Processor = $Name
        SampleCount = $samples.Count
        AverageCaptureFps = [Math]::Round(($samples | Measure-Object CaptureFps -Average).Average, 2)
        AverageProcessingFps = [Math]::Round(($samples | Measure-Object ProcessingFps -Average).Average, 2)
        AveragePreviewFps = [Math]::Round(($samples | Measure-Object PreviewFps -Average).Average, 2)
        AverageProcessingMs = [Math]::Round(($samples | Measure-Object ProcessingMs -Average).Average, 3)
        AverageCallbackToPreviewMs = [Math]::Round(($samples | Measure-Object LatencyMs -Average).Average, 2)
        DroppedDuringMeasurement = $last.Dropped - $before.Dropped
        CpuPercent = [Math]::Round(100 * ($process.TotalProcessorTime.TotalSeconds - $cpuStart) / $measurement.Elapsed.TotalSeconds / [Environment]::ProcessorCount, 2)
        WorkingSetMiB = [Math]::Round($process.WorkingSet64 / 1MB, 1)
        LastMetrics = $last.Text
    }
}
try {
    Wait-Until {
        $process.Refresh()
        if ($process.MainWindowHandle -eq [IntPtr]::Zero) { return $false }
        $script:window = [System.Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
        return $null -ne $script:window
    } 'main window'
    Invoke-Button 'Settings'
    Wait-Until { (Find-Name 'Refresh').Current.IsEnabled } 'device discovery'
    $result.DiscoveryStatus = (Find-Id 'CameraStatus').Current.Name
    $result.Camera = Selected-Name 'Camera'
    Invoke-Button 'Refresh'
    Wait-Until { (Find-Name 'Refresh').Current.IsEnabled } 'refresh completion'
    $result.RefreshResponsive = $true
    if ($result.DiscoveryStatus -like 'No color camera*') {
        if ((Find-Name 'Start Camera').Current.IsEnabled) { throw 'Start must be disabled without a camera.' }
    }
    elseif ($Capture) {
        if ($ModeWidth -gt 0 -and $ModeHeight -gt 0) {
            Select-Item 'Resolution and frame rate' {
                param($name)
                $name -match "^$ModeWidth\D+$ModeHeight\D" -and $name -match '(29[.]97|30([.]0+)?) FPS'
            }
        }
        $result.Mode = Selected-Name 'Resolution and frame rate'
        Invoke-Button 'Start Camera'
        Wait-Until { (Find-Id 'CameraStatus').Current.Name -like 'Live *' } 'capture start'
        Wait-Until { $m = Read-Metrics; $null -ne $m -and $m.PreviewFps -gt 0 } 'presented frames'
        $names = @('Original')
        if ($Effects) { $names += @('Horizontal Flip', 'Grayscale') }
        if ($Ai) { $names += @('AI background removal', 'Original', 'AI background removal') }
        if ($Rvm) { $names += @('RVM MobileNetV3', 'AI background removal', 'RVM MobileNetV3') }
        if ($Acceleration) { $names += @('AI background removal (CPU)', 'AI background removal', 'RVM MobileNetV3 (CPU)', 'RVM MobileNetV3', 'Original', 'RVM MobileNetV3') }
        foreach ($name in $names) { $result.EffectSamples += Measure-Effect $name }
        if ($VirtualCamera) {
            $busyMap = [IO.MemoryMappedFiles.MemoryMappedFile]::CreateNew('OBSVirtualCamVideo', 4096)
            try {
                Invoke-Button 'Start virtual camera'
                Wait-Until { (Find-Id 'VirtualCameraStatus').Current.Name -like '*busy*' } 'busy output failure'
                if ((Find-Id 'CameraStatus').Current.Name -notlike 'Live *') { throw 'Virtual output failure stopped capture.' }
            } finally { $busyMap.Dispose() }
            Wait-Until { (Find-Name 'Start virtual camera').Current.IsEnabled } 'output retry available'
            Invoke-Button 'Start virtual camera'
            Wait-Until { (Find-Id 'VirtualCameraStatus').Current.Name -like 'Veylo Camera*new FPS*' } 'virtual output first frames'
            $result.EffectSamples += Measure-Effect 'AI background removal'
            $result.EffectSamples += Measure-Effect 'RVM MobileNetV3'
            $result['VirtualCameraMetrics'] = (Find-Id 'VirtualCameraStatus').Current.Name
            $ffmpeg = Join-Path $projectRoot '.local/ffmpeg/ffmpeg.exe'
            & $ffmpeg -hide_banner -loglevel error -rtbufsize 16M -f dshow -video_size 1280x720 -framerate 30 -i 'video=Veylo Camera' -t 2 -an -f null -
            if ($LASTEXITCODE -ne 0) { throw 'External DirectShow consumer failed during live capture.' }
            Invoke-Button 'Stop virtual camera'
            Wait-Until { (Find-Name 'Start virtual camera').Current.IsEnabled } 'virtual output stopped'
            Wait-Until { $m = Read-Metrics; $m.PreviewFps -gt 0 } 'preview continues after output stop'
            Invoke-Button 'Start virtual camera'
            Wait-Until { (Find-Id 'VirtualCameraStatus').Current.Name -like 'Veylo Camera*new FPS*' } 'virtual output restart'
        }
        if ($Backgrounds) {
            foreach ($model in @('AI background removal', 'RVM MobileNetV3')) {
                foreach ($background in @('Solid', 'Blur', 'Image', 'Video', 'None')) {
                    $choice = if ($background -eq 'Solid') { 'Color' } else { $background }
                    Select-Item 'Background' { param($itemName) $itemName -eq $choice }
                    if ($background -eq 'Image') { Choose-BackgroundFile 'Choose image' $ImageBackground }
                    if ($background -eq 'Video') { Choose-BackgroundFile 'Choose video' $VideoBackground }

                    $sample = Measure-Effect $model
                    if ($Photos) {
                        $beforePhotos=@(Get-ChildItem $testDataDirectory -Filter *.png).Count
                        Wait-Until {(Find-Name 'Take photo').Current.IsEnabled} 'photo available'
                        Invoke-Button 'Take photo'
                        Wait-Until {@(Get-ChildItem $testDataDirectory -Filter *.png).Count -gt $beforePhotos} 'processed photo saved'
                        $savedPhoto=(Get-ChildItem $testDataDirectory -Filter *.png | Sort-Object LastWriteTime -Descending | Select-Object -First 1).FullName
                        $sample | Add-Member -NotePropertyName Photo -NotePropertyValue $savedPhoto
                    }
                    $sample | Add-Member -NotePropertyName Background -NotePropertyValue $background
                    if ($sample.AveragePreviewFps -le 0) { throw 'Background effect stopped preview.' }
                    $result.EffectSamples += $sample
                }
            }
            # Leave Video selected while disabling/re-enabling AI processing.
            $result.EffectSamples += Measure-Effect 'Original'
            $result.EffectSamples += Measure-Effect 'RVM MobileNetV3'
        }
        Invoke-Button 'Stop / Cancel'
        Wait-Until { (Find-Id 'CameraStatus').Current.Name -like 'Stopped*' } 'capture stop'
        if ($VirtualCamera -and (Find-Name 'Stop virtual camera').Current.IsEnabled) { throw 'Virtual output must stop with capture.' }
        Invoke-Button 'Start Camera'
        Wait-Until { (Find-Id 'CameraStatus').Current.Name -like 'Live *' } 'capture restart'
        Wait-Until { $m = Read-Metrics; $null -ne $m -and $m.PreviewFps -gt 0 } 'fresh frames after restart'
        $result.CaptureChecked = $true
        if ($VirtualCamera) {
            Invoke-Button 'Start virtual camera'
            Wait-Until { (Find-Id 'VirtualCameraStatus').Current.Name -like 'Veylo Camera*new FPS*' } 'output after capture restart'
        }
    }
    $window.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close()
    $result.CleanExit = $process.WaitForExit(15000) -and $process.ExitCode -eq 0
    if (-not $result.CleanExit) { throw 'Application did not close cleanly within 15 seconds.' }
    $logDirectory = Join-Path $testDataDirectory 'Logs'
    $log = Get-ChildItem -LiteralPath $logDirectory -Filter "*-$($process.Id).jsonl" | Select-Object -First 1
    if ($null -ne $log) {
        $events = Get-Content -LiteralPath $log.FullName | ForEach-Object { $_ | ConvertFrom-Json }
        $result.CaptureStarts = @($events | Where-Object { $_.message -like 'Capture started:*' }).Count
        if ($result.CaptureChecked -and $result.CaptureStarts -ne 2) { throw 'Effect changes unexpectedly restarted capture.' }
        if (@($events | Where-Object { $_.level -eq 'Error' }).Count -gt 0) { throw 'Application logged errors during the smoke test.' }
    }
    $artifactDirectory = Join-Path $projectRoot '.local'
    New-Item -ItemType Directory -Path $artifactDirectory -Force | Out-Null
    $result | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $artifactDirectory 'smoke-result.json') -Encoding UTF8
    $result | ConvertTo-Json -Depth 5
}
finally {
    if (-not $process.HasExited -and $null -ne $window) {
        # A failed file-picker check must not leave a modal dialog blocking app shutdown.
        $dialogCondition = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ClassNameProperty, '#32770')
        $dialogs = $window.FindAll([System.Windows.Automation.TreeScope]::Descendants, $dialogCondition)
        foreach ($dialog in $dialogs) {
            try { $dialog.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close() } catch { }
        }
        $window.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close()
        if (-not $process.WaitForExit(5000)) { Write-Warning "Test app remains running (PID $($process.Id)); close its window after inspecting the error." }
    }
    $process.Dispose()
}
