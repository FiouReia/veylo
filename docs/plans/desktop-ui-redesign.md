# Redesign Veylo's desktop interface

This living ExecPlan follows `.agents/PLANS.MD`.

## Purpose / Big Picture

Make the preview dominant and frequent controls easy to find. Move infrequent configuration and technical diagnostics to a gear-accessible Settings window. Preserve live camera/mode changes, all processors, backgrounds, output controls and recovery. Provide persistent System, Light and Dark themes without changing video processing.

## Progress

- [x] (2026-10-03) Read user request, desktop UX skill, views, view model, background controls, persistence, lifecycle and existing automation tests; present the audit and proposed layout before editing.
- [x] (2026-10-03) Implement semantic resources and persistent System/Light/Dark selection; contrast and restoration tests passed.
- [x] (2026-10-03) Implement main layout, contextual backgrounds and owned Settings using existing commands.
- [x] (2026-10-03) Release build passed, 98 tests passed, rendered themes/minimum/maximized/Advanced views inspected; live model/output controls and persistence smoke passed.
- [x] (2026-10-03) Color/Blur/Image/Video passed with both models, including file dialogs, video loop, Original switch, restart and clean close. Final diff has no whitespace errors.

## Surprises & Discoveries

The WPF app currently has no central styles. Camera/mode changes already use a serialized stop/restart operation; these must remain available while live. Background selection is separate from processor selection, so users can currently select effects that do nothing under Original. The redesign needs an explicit presentation-level None choice and must enable an AI processor when a background effect is explicitly selected.

## Decision Log

On 2026-10-03 choose a separate owned, modeless Settings window sharing MainViewModel. The preview and Stop remain reachable while configuring the app. Keep existing Start/Stop commands and automation names; restyle and group instead of deleting actions. Keep native window chrome for reliable resize, movement and system controls. Use WPF resources and no third-party UI library.

On 2026-10-03 retain hex color entry with its Apply action rather than adding a new picker dependency. Label it clearly. None selects Original; explicitly selecting an effect restores an available AI processor. Flip and Grayscale remain available under AI Processing alongside all existing processors. Theme selection is a backward-compatible property in settings schema 1.

## Outcomes & Retrospective

The redesigned app preserves existing commands and pipeline behavior. Release builds without warnings/errors; 98 tests pass. Real settings/crash tests, theme screenshots, context visibility checks and live virtual-output smoke passed. Full details and the control inventory are in docs/UI-REDESIGN.md. Physical-camera, mixed-DPI and screen-reader acceptance remain unverified.

## Context and Orientation

`src/Veylo.App/MainWindow.xaml` contains all current controls. Its code-behind initializes MainViewModel and awaits shutdown. `MainViewModel.cs` owns commands, sampled diagnostics, preference saving and serialized camera changes. `BackgroundControls.cs` owns media loading and background state. `App.xaml.cs` constructs services; `UserSettings.cs` stores preferences. Existing tests use stable automation names and Windows STA threads (threads capable of hosting WPF controls).

The control audit maps preview to PreviewRenderer/Preview, camera to SelectedCamera/CanChangeCapture, mode to SelectedMode/CanChangeCapture, refresh to RefreshCommand/CanSelect, reload to ReloadModesCommand/CanSelect, processor to SelectedProcessor/CanSelectProcessor, background to Backgrounds.Kind, color to ColorText/ColorCommand, blur to BlurRadius, files to ImageCommand/VideoCommand, virtual output to StartVirtualCommand/StopVirtualCommand and VirtualStatus, capture to StartCommand/StopCommand, reconnect to AutoReconnect, diagnostics to Metrics, and messages to Status/StartupNotice. None of these capabilities is removed. Camera and background stay prominent; mode/model/reconnect/refresh/reload move to Settings, metrics to Advanced, and background options become conditional. Error messages remain readable on the main screen.

## Plan of Work

First create `Themes/Controls.xaml` and `ThemeService.cs`. Semantic brushes and reusable control styles must cover text, surfaces, buttons, inputs, combo popups and focus states. The service applies Light/Dark, follows the OS preference in System, and detaches system event handlers on disposal. Persist the selection using UserSettings and MainViewModel.

Next restructure MainWindow into header, flexible preview, compact controls and footer. Extract contextual background controls into a UserControl. Add SettingsWindow sharing the existing view model with General, Appearance, Camera, AI Processing, Virtual Camera and Advanced sections. Keep actionable status text available while using compact operational summaries. Add presentation properties; keep Core, AI and native capture code unchanged.

Finally verify build and regression tests, add theme/presentation tests, adapt smoke scripts to find controls in Settings, and inspect screenshots or rendered windows for both palettes and minimum dimensions. Update README with navigation changes and record remaining limitations.

## Concrete Steps

From the repository root:

    dotnet build Veylo.sln -c Debug --no-restore
    dotnet test Veylo.sln -c Debug --no-build --no-restore

Use Debug or isolated output if a user-owned Release app locks its binaries. Launch a test-owned process with VEYLO_DATA_DIRECTORY pointing under `.local`, open Settings, select each theme, resize, exercise commands and close cleanly. Do not stop the user's existing instance just to test the redesign.

## Validation and Acceptance

Every original control must retain an accessible equivalent. Camera and mode can still change while live; transition guards and cancellation remain. Background selection exposes only relevant options. Theme changes affect both windows and dropdowns and persist across launches. No camera/output starts on launch. Preview aspect ratio remains preserved; controls remain reachable at minimum size. Run existing lifecycle tests and new UI tests, report actual results, and distinguish synthetic/rendered checks from real hardware checks.

## Idempotence and Recovery

All edits remain local and reversible. No new packages or runtime migration. Old settings default to System. Test profiles and screenshots belong in `.local` and must not overwrite personal settings. Owned Settings closes with the main window and holds no capture resources.

## Artifacts and Notes

Record test counts, screenshots and any limitations here as work proceeds.

## Interfaces and Dependencies

Use existing WPF, Microsoft.Win32 system preferences, Microsoft.Extensions.DependencyInjection and the current commands. ThemeService owns semantic resource updates; MainViewModel exposes SelectedTheme and compact status properties. Background options bind to existing BackgroundControls, with only a presentation adapter for None/Color labels. No AI/capture/output protocol changes are necessary.

Revision: initial audit and execution plan recorded before implementation on 2026-10-03.

Revision (2026-10-03): implementation and validation recorded. Visual inspection exposed a WPF base Window style not applying to derived windows; explicit style assignment fixed dark surfaces and inherited text colors. UI automation now matches control type as well as name across owned windows. No processing pipeline changes were necessary.

Revision (2026-10-03): final contextual-media verification passed. Artifacts: .local/ui-background-smoke.json, .local/ui-live-smoke.json, .local/ui-review/result.json and .local/hardening-result.json. Final screenshots verify dark surfaces, themed scrollbars and readable text; long main-window notices scroll to preserve preview space. The existing 0.7.0 package was not regenerated because this task requested source UI implementation and validation.
