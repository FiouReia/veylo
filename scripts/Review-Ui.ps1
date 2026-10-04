param([string]$ExecutablePath = 'src/Veylo.App/bin/Debug/net10.0-windows10.0.19041.0/Veylo.App.exe')
$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type -AssemblyName System.Drawing
Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @"
using System;
using System.Drawing;
using System.Runtime.InteropServices;
public static class VeyloWindowImage {
 [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr window, IntPtr dc, uint flags);
 [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out Rect rect);
 [StructLayout(LayoutKind.Sequential)] struct Rect { public int Left, Top, Right, Bottom; }
 public static void Save(IntPtr window, string path) {
  Rect r; GetWindowRect(window, out r);
  using(var bitmap = new Bitmap(r.Right-r.Left, r.Bottom-r.Top)) {
   using(var graphics = Graphics.FromImage(bitmap)) { var dc=graphics.GetHdc(); try { if(!PrintWindow(window,dc,2)) throw new Exception("PrintWindow failed"); } finally { graphics.ReleaseHdc(dc); } }
   bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png);
  }
 }
}
"@
$root=Split-Path -Parent $PSScriptRoot
$artifacts=Join-Path $root '.local/ui-review'
[void](New-Item -ItemType Directory -Path $artifacts -Force)
$profile=Join-Path $root ('.local/ui-review-profile-'+[guid]::NewGuid().ToString('N'))
$previous=$env:VEYLO_DATA_DIRECTORY
$env:VEYLO_DATA_DIRECTORY=$profile
try { $process=Start-Process -FilePath ([IO.Path]::GetFullPath($ExecutablePath)) -WindowStyle Hidden -PassThru }
finally { $env:VEYLO_DATA_DIRECTORY=$previous }
$main=$null
function Windows {
 $condition=New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty,$process.Id)
 return [System.Windows.Automation.AutomationElement]::RootElement.FindAll([System.Windows.Automation.TreeScope]::Descendants,$condition)
}
function Find($parent,[string]$name,[System.Windows.Automation.ControlType]$type) {
 $a=New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty,$name)
 $b=New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty,$type)
 $condition=New-Object System.Windows.Automation.AndCondition($a,$b)
 return $parent.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$condition)
}
function Select-Choice($combo,[string]$value) {
 $expand=$combo.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
 $expand.Expand()
 try { $item=Find $combo $value ([System.Windows.Automation.ControlType]::ListItem); if(-not $item){throw "Missing choice $value"}; $item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select() }
 finally { $expand.Collapse() }
 Start-Sleep -Milliseconds 300
}
try {
 $deadline=[DateTime]::UtcNow.AddSeconds(25)
 do { $main=Windows | Where-Object { $_.Current.Name -like 'Veylo*Live Camera' } | Select-Object -First 1; if($main){break}; if($process.HasExited){throw 'App exited'}; Start-Sleep -Milliseconds 100 } while([DateTime]::UtcNow -lt $deadline)
 if(-not $main){throw 'Main window unavailable'}
 Start-Sleep -Seconds 2
 foreach($theme in @('Light','Dark','System')) {
  (Find $main 'Settings' ([System.Windows.Automation.ControlType]::Button)).GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
  Start-Sleep -Milliseconds 300
  $settings=Windows | Where-Object {$_.Current.Name -eq 'Veylo Settings'} | Select-Object -First 1
  if(-not $settings){throw 'Settings unavailable'}
  Select-Choice (Find $settings 'Theme' ([System.Windows.Automation.ControlType]::ComboBox)) $theme
  [VeyloWindowImage]::Save([IntPtr]$settings.Current.NativeWindowHandle,(Join-Path $artifacts "$theme-settings.png"))
  $scrollCondition=New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::IsScrollPatternAvailableProperty,$true)
  $scroller=$settings.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$scrollCondition)
  if($scroller) {
   $scroll=$scroller.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern)
   $scroll.SetScrollPercent(-1,100)
   Start-Sleep -Milliseconds 200
   [VeyloWindowImage]::Save([IntPtr]$settings.Current.NativeWindowHandle,(Join-Path $artifacts "$theme-advanced.png"))
  }
  $settings.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close()
  Start-Sleep -Milliseconds 250
  [VeyloWindowImage]::Save([IntPtr]$main.Current.NativeWindowHandle,(Join-Path $artifacts "$theme-main.png"))
  $transform=$main.GetCurrentPattern([System.Windows.Automation.TransformPattern]::Pattern)
  $transform.Resize(740,620)
  Start-Sleep -Milliseconds 250
  foreach($name in @('Start Camera','Stop / Cancel','Start virtual camera','Stop virtual camera','Settings','Take photo','Record','Recent photo')) {
   $button=Find $main $name ([System.Windows.Automation.ControlType]::Button)
   if(-not $button -or $button.Current.IsOffscreen){throw "Action unreachable at minimum size: $name"}
  }
  [VeyloWindowImage]::Save([IntPtr]$main.Current.NativeWindowHandle,(Join-Path $artifacts "$theme-small.png"))
  $transform.Resize(1080,820)
 }
 $windowPattern=$main.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern)
 $windowPattern.SetWindowVisualState([System.Windows.Automation.WindowVisualState]::Maximized)
 Start-Sleep -Milliseconds 250
 [VeyloWindowImage]::Save([IntPtr]$main.Current.NativeWindowHandle,(Join-Path $artifacts 'maximized.png'))
 $windowPattern.SetWindowVisualState([System.Windows.Automation.WindowVisualState]::Normal)
 foreach($effect in @('Blur','Color','Image','Video','None','Original')) {
  Select-Choice (Find $main 'Background' ([System.Windows.Automation.ControlType]::ComboBox)) $effect
  $expected=switch($effect){'Blur'{'Blur strength'} 'Color'{'Background color'} 'Image'{'Choose image'} 'Video'{'Choose video'} default{''}}
  foreach($pair in @(@('Blur strength',[System.Windows.Automation.ControlType]::Slider),@('Background color',[System.Windows.Automation.ControlType]::Edit),@('Choose image',[System.Windows.Automation.ControlType]::Button),@('Choose video',[System.Windows.Automation.ControlType]::Button))) {
   $control=Find $main $pair[0] $pair[1]
   $visible=$control -and -not $control.Current.IsOffscreen
   if($visible -ne ($pair[0] -eq $expected)){throw "Wrong contextual visibility for $effect / $($pair[0])"}
  }
 }
 $main.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close()
 if(-not $process.WaitForExit(15000) -or $process.ExitCode -ne 0){throw 'Clean close failed'}
 $saved=Get-Content -LiteralPath (Join-Path $profile 'settings.json') -Raw | ConvertFrom-Json
 if($saved.Theme -ne 0){throw 'System theme not persisted'}
 [ordered]@{ Themes=@('Light','Dark','System'); MinimumSize='740x620'; ContextualEffects=$true; ThemeSaved=$true; CleanExit=$true; Screenshots=$artifacts; Profile=$profile } | ConvertTo-Json | Tee-Object -FilePath (Join-Path $artifacts 'result.json')
}
finally { if(-not $process.HasExited){ if($main){$main.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close()}; if(-not $process.WaitForExit(5000)){Stop-Process -Id $process.Id -Force} }; $process.Dispose() }
