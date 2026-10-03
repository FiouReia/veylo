param([string]$ExecutablePath = '')
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
$root = Split-Path -Parent $PSScriptRoot
if (-not $ExecutablePath) { $ExecutablePath = Join-Path $root 'src\Veylo.App\bin\Release\net10.0-windows10.0.19041.0\Veylo.App.exe' }
$profile = Join-Path $root ('.local\hardening-profile-' + [guid]::NewGuid().ToString('N'))
[void](New-Item -ItemType Directory -Path $profile -Force)
$settings = @{ Version = 1; Processor = 'Grayscale'; Background = 1; Blur = 12; Color = 4280295456; AutoReconnect = $false }
$settings | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $profile 'settings.json') -Encoding UTF8
$script:process = $null
$script:window = $null
function Find-Element([string]$Value, [switch]$Id) {
    $property = [System.Windows.Automation.AutomationElement]::NameProperty
    if ($Id) { $property = [System.Windows.Automation.AutomationElement]::AutomationIdProperty }
    $condition = New-Object System.Windows.Automation.PropertyCondition($property, $Value)
    if (-not $Id) {
        $type = if ($Value -eq 'Processing') { [System.Windows.Automation.ControlType]::ComboBox } else { [System.Windows.Automation.ControlType]::Button }
        $typeCondition = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, $type)
        $condition = New-Object System.Windows.Automation.AndCondition($condition, $typeCondition)
    }
    $found = $script:window.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
    if ($found) { return $found }
    $owned = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty, $script:process.Id)
    foreach ($appWindow in [System.Windows.Automation.AutomationElement]::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children, $owned)) {
        $found = $appWindow.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
        if ($found) { return $found }
    }
    return $null
}
function Launch {
    $previous = $env:VEYLO_DATA_DIRECTORY
    $env:VEYLO_DATA_DIRECTORY = $profile
    try { $script:process = Start-Process -FilePath $ExecutablePath -WindowStyle Hidden -PassThru }
    finally { $env:VEYLO_DATA_DIRECTORY = $previous }
    $deadline = [DateTime]::UtcNow.AddSeconds(30)
    $openedSettings = $false
    do {
        if ($script:process.HasExited) { throw 'App exited before readiness.' }
        $condition = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty, $script:process.Id)
        $script:window = [System.Windows.Automation.AutomationElement]::RootElement.FindFirst([System.Windows.Automation.TreeScope]::Children, $condition)
        if ($script:window) {
            if (-not $openedSettings) {
                $settingsButton = Find-Element 'Settings'
                if ($settingsButton) { $settingsButton.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); $openedSettings = $true }
            }
            $refresh = Find-Element 'Refresh'
            if ($refresh -and $refresh.Current.IsEnabled) { return }
        }
        Start-Sleep -Milliseconds 100
    } while ([DateTime]::UtcNow -lt $deadline)
    throw 'App did not become ready.'
}
function Selected-Processor {
    $selection = (Find-Element 'Processing').GetCurrentPattern([System.Windows.Automation.SelectionPattern]::Pattern)
    return $selection.Current.GetSelection()[0].Current.Name
}
function Close-Clean {
    $script:window.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close()
    if (-not $script:process.WaitForExit(15000) -or $script:process.ExitCode -ne 0) { throw 'Clean close failed.' }
    $script:process.Dispose(); $script:process = $null
    if ((Get-Item -LiteralPath (Join-Path $profile 'session.lock')).Length -ne 0) { throw 'Clean exit marker was not cleared.' }
}
try {
    Launch
    if ((Selected-Processor) -ne 'Grayscale') { throw 'Saved processor was not restored.' }
    if ((Find-Element 'Stop / Cancel').Current.IsEnabled) { throw 'Capture started without user action.' }
    Close-Clean
    $saved = Get-Content -LiteralPath (Join-Path $profile 'settings.json') -Raw | ConvertFrom-Json
    if ($saved.Processor -ne 'Grayscale' -or $saved.Blur -ne 12 -or $saved.AutoReconnect) { throw 'Preferences were not retained.' }
    Launch
    if ((Selected-Processor) -ne 'Grayscale') { throw 'Preferences failed second launch.' }
    # Terminate only the process created by this test, leaving its marker to simulate a crash.
    Stop-Process -Id $script:process.Id -Force
    [void]$script:process.WaitForExit(5000)
    $script:process.Dispose(); $script:process = $null
    Launch
    if ((Selected-Processor) -ne 'Original') { throw 'Crash recovery did not select Original.' }
    if ((Find-Element 'StartupNotice' -Id).Current.Name -notlike '*ended unexpectedly*') { throw 'Crash notice missing.' }
    if ((Find-Element 'Stop / Cancel').Current.IsEnabled -or (Find-Element 'Stop virtual camera').Current.IsEnabled) { throw 'Crash recovery activated capture or output.' }
    Close-Clean
    '{broken' | Set-Content -LiteralPath (Join-Path $profile 'settings.json') -Encoding UTF8
    Launch
    if ((Find-Element 'StartupNotice' -Id).Current.Name -notlike '*defaults are in use*') { throw 'Invalid-settings notice missing.' }
    Close-Clean
    [ordered]@{ SettingsRestored = $true; CrashSafeStartup = $true; CorruptSettingsFallback = $true; CleanShutdown = $true; Profile = $profile } |
        ConvertTo-Json | Tee-Object -FilePath (Join-Path $root '.local\hardening-result.json')
}
finally {
    if ($script:process) {
        if (-not $script:process.HasExited) { Stop-Process -Id $script:process.Id -Force }
        $script:process.Dispose()
    }
}
