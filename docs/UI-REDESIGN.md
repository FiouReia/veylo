# Desktop UI redesign

Veylo now keeps the preview, input camera, background effect and capture/output actions on the main screen. The gear button opens an owned, modeless Settings window, so preview and Stop remain accessible while changing configuration. No capture, AI, composition or virtual-output implementation was changed.

## Audit and control mapping

The previous WPF screen gave configuration, primary actions and developer diagnostics similar visual weight. All background controls were visible at once, even under Original processing. There was no shared theme. The redesign preserves the existing commands and their busy/running guards.

| Existing control | Connection and availability | Treatment |
| --- | --- | --- |
| Preview | PreviewRenderer / Preview | Keep prominent; flexible space and preserved aspect ratio |
| Camera | SelectedCamera / CanChangeCapture | Main screen; retains live switching |
| Refresh | RefreshCommand / CanSelect | Settings, Camera; stopped only |
| Mode and pixel format | SelectedMode / CanChangeCapture | Settings, Camera; retains live changes |
| Reload modes | ReloadModesCommand / CanSelect | Settings, Camera; stopped only |
| Processor/model | SelectedProcessor / CanSelectProcessor | Settings, AI Processing; all Original/Flip/Grayscale/AI/CPU choices retained |
| Background mode | BackgroundEffect adapter / Backgrounds.Kind | Main screen; Original, None, Blur, Color, Image, Video |
| Color and Apply | ColorText / ColorCommand | Visible for Color; existing validated hex entry |
| Blur strength | BlurRadius | Visible for Blur |
| Choose image/video | ImageCommand / VideoCommand | Visible for the corresponding effect; original loading/error handling |
| Virtual start/stop | StartVirtualCommand / StopVirtualCommand | Main screen, grouped secondary actions; existing guards and failure isolation |
| Virtual status | VirtualState / VirtualStatus / OutputMessage | Concise main state, actionable errors on main, details in Settings |
| Start and Stop / Cancel | StartCommand / StopCommand | Main screen; Start emphasized, Stop remains reachable |
| Reconnect checkbox | AutoReconnect | Settings, Camera; same five-attempt behavior |
| Detailed statistics | Metrics | Settings, Advanced; preview FPS and callback-to-preview latency summarized in footer |
| Application status | Status / CameraState / ActionMessage | Main state/error summary; complete details in Advanced |
| Startup recovery notice | StartupNotice | Main screen; retained |

No functionality was removed. Separate virtual start/stop actions were retained because they already represent asynchronous availability and failure states accurately. They are visually secondary to capture.

Selecting a background effect while using a non-AI processor enables the last selected AI processor, or the first available AI processor. None now selects transparent AI foreground for PNG capture. Original explicitly preserves the camera scene; Flip and Grayscale also show Original because neither removes the background. Explicit model choices remain available. File/background messages stay available on the main screen while an AI processor is selected.

## Themes and layout

Settings → Appearance offers System, Light and Dark. Selection is persisted as a backward-compatible setting. System reads the Windows app appearance preference and listens for preference changes. High contrast uses system brushes. Window chrome and native file dialogs retain Windows-controlled appearance; custom title bars were deliberately avoided.

`ThemeService.cs` supplies semantic Background, Surface, SurfaceSecondary, Border, TextPrimary, TextSecondary, TextMuted, Accent, AccentHover, AccentText, Success, Warning and Error resources. Additional PreviewBackground/PreviewText resources keep the video area legible. `Themes/Controls.xaml` centralizes buttons, inputs, dropdowns, popups, scrollbars, focus and disabled states. Accent colors have dedicated resource roles; there is no accent picker yet.

`MainWindow.xaml` contains the header, preview, compact controls and footer. `BackgroundOptions.xaml` isolates contextual controls. `SettingsWindow.xaml` contains General, Appearance, Camera, AI Processing, Virtual Camera and Advanced sections. Both windows share MainViewModel and no secondary capture lifecycle. Settings closes with its owner and returning focus targets the Settings button.

The main window supports a 740×620 minimum, normal and maximized layouts. Contextual controls fit the compact two-column area. Long notices can scroll rather than displacing the entire preview. Settings scrolls independently and keeps Done visible.

## Verification

Release build: zero warnings/errors. All **98 tests passed**: 70 Core/AI and 28 Windows, including live input/mode switch behavior, cancellation/failure handling, background-to-processor mapping, saved theme restoration and palette text contrast.

`scripts/Review-Ui.ps1` exercises Light/Dark/System, checks all main actions at minimum size, scrolls Advanced, maximizes, checks contextual control visibility and clean exit. Test-window screenshots were visually reviewed at `.local/ui-review/`. `scripts/Smoke-Hardening.ps1` verifies preferences, simulated-crash startup and invalid-settings fallback through Settings; it passed.

Live Iriun 1280×720 capture, both AI models, busy-output failure/retry, real FFmpeg reception, output stop/restart, capture stop/restart and close passed. Exactly two capture starts; no error logs. RVM preview averaged 21.53 FPS with 30.11 ms processing and 43.23 ms callback-to-preview before output, comparable to the prior 720p local check. With output, RVM preview was 21.5 FPS and the final output sample was 21.9 new FPS, 16.33 ms/output, zero output drops. These short samples do not establish a speedup or long-soak result. Artifact: `.local/ui-live-smoke.json`.

A second live smoke passed Color, Blur, Image and Video with both AI models, including real file-dialog selection, video decoding, return to Original, capture restart and clean shutdown. Artifact: `.local/ui-background-smoke.json`.

Physical-camera/Windows 11 checks, multiple monitor DPI transitions, screen-reader use and manually changing the OS theme/high-contrast preference remain unverified. Keyboard focus styles and labels are implemented; full keyboard-only acceptance remains a manual check. The existing 0.7.0 ZIP predates this redesign; rebuild a new versioned package to distribute it.
