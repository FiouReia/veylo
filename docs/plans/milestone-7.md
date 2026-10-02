# Milestone 7: recover camera sessions and deliver an installable application

This living ExecPlan follows `.agents/PLANS.MD`.

## Purpose / Big Picture

Veylo should remember choices, recover from a lost camera without selecting another device, and be installable without the source tree. On a new launch it must never start capture or virtual output automatically. Users should be able to collect local diagnostic logs and revert an application update.

## Progress

- [x] (2026-10-02) Inspect existing capture, background, output, logging, tests and packaging boundaries.
- [x] (2026-10-02) Implement versioned settings and crash detection with safe startup; real UI restart/crash/corrupt-settings test passed.
- [x] (2026-10-02) Implement bounded reconnect attempts and stalled-capture detection; deterministic retry, exact-mode, exhaustion, cancellation and startup cleanup tests passed.
- [x] (2026-10-02) Add diagnostic collection, portable packaging, per-user installer and rollback instructions; package creation, workspace installation and diagnostic ZIP succeeded.
- [x] (2026-10-02) Installed capture/model switching/restart/close, altered-package rejection, diagnostics and uninstall passed; compatibility and performance recorded.
- [x] (2026-10-02) Final 0.7.0 ZIP checksum and extracted manifest verified; final installer installed and removed a workspace-local version successfully. Release build: zero warnings/errors.

## Surprises & Discoveries

The existing source already reports device errors and CameraSession serializes cleanup. Recovery can build on that mechanism. The current host is Windows 10 with an Iriun software camera; physical unplug and Windows 11 evidence cannot be inferred from automated source tests.

InvalidDataException is not caught by the IOException filter used initially in settings loading. Four malformed-value tests exposed this and the filter now explicitly includes it. The UI test also required SelectionPattern.Current.GetSelection rather than a nonexistent GetCurrentSelection call. Both corrections passed subsequent runs.

## Decision Log

On 2026-10-02, choose per-user versioned folder installation and explicit manual updates rather than an unattended network updater. Retain old versions for rollback. Ship a framework-dependent package using the existing restored dependencies and document the .NET 10 Desktop Runtime prerequisite. Self-contained distribution and signing are later release work.

On 2026-10-02, reconnect only a previously started device with its exact mode, bounded to five attempts. Never restart virtual output after recovery. Processing failures require user intervention. Persist camera identity, mode, processor and background choices; corrupt settings fall back without breaking launch. No new dependencies are needed.

## Outcomes & Retrospective

Settings, recovery, safe startup, bounded logs and delivery scripts are implemented. All 92 tests pass (70 Core/AI and 22 Windows). Source live 1080p capture and installed real-app settings/crash smoke passed. Installed 720p capture switched both models, restarted and exited cleanly. Altering README in the package caused integrity verification to reject installation; restoring the original file allowed clean uninstall of the test version. Diagnostic collection produced a ZIP containing only bounded logs and environment details. Native driver hangs, physical unplug, fresh-machine runtime installation, Windows 11 and conferencing-app compatibility remain explicitly unverified.

## Context and Orientation

`src/Veylo.Core/CameraSession.cs` owns serialized capture and the single-frame processing queues. `src/Veylo.Platform.Windows/WindowsCameraSource.cs` adapts Windows MediaCapture. `src/Veylo.App/MainViewModel.cs` drives UI commands and a one-second metrics timer. `BackgroundControls.cs` owns media selection and decoder lifetime. `App.xaml.cs` constructs services; `JsonLogProvider.cs` writes bounded per-run JSON logs. Tests live in `tests/Veylo.Tests` and `tests/Veylo.WindowsTests`. The current virtual camera is an optional current-user OBS-compatible provider installed by `scripts/Setup-VirtualCamera.ps1`.

## Plan of Work

First add a validated JSON settings store and a process-held session marker in the App project. Load preferences before discovery and save changes without per-frame work. Preserve media paths locally, gracefully handle missing files, and use Original processing after an unclean exit. Add fatal exception logging without pretending the process can safely continue.

Next add a reusable reconnect controller in Core. It will retain device and mode only for an explicitly started session, retry using cancellation and bounded delay, and never switch to another camera. Integrate it with the UI's existing serialized operations and Stop/Close cancellation. Detect a source that produces no frames for ten seconds and stop it before recovery. Test disappearance, return, unavailable mode, cancellation and attempt exhaustion with synthetic sources.

Finally add scripts to publish an isolated package, install into a versioned user folder with a shortcut, collect bounded diagnostics, and remove only owned installation files. Include licenses, setup scripts and documentation in the package. Document explicit updates and rollback, and a compatibility matrix separating tested and untested environments.

## Concrete Steps

Run from the repository root in PowerShell:

    dotnet build Veylo.sln -c Release
    dotnet test Veylo.sln -c Release --no-build
    powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Smoke-Test.ps1 -Capture -DurationSeconds 5
    powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Package.ps1 -Version 0.7.0

Use an isolated data directory for automated app tests so existing preferences are preserved. Package installation tests must use a workspace-local destination and suppress user shortcuts.

## Validation and Acceptance

Saved selections must survive restart, invalid settings must not prevent startup, and an unclean session must show a recovery notice with capture off. Synthetic recovery must wait for the same device and mode and cease on Stop, cancellation or its attempt limit. Existing ownership and pipeline tests must remain passing. Run a live camera smoke test and launch the packaged executable. A package must include executable, native AI dependencies, model licenses, documentation and installer scripts; absent optional models or FFmpeg must be explicit. Physical unplug, Windows 11 and conferencing applications remain manual compatibility checks unless actually exercised.

## Idempotence and Recovery

Settings use temporary-file replacement and retain defaults on invalid input. Installation never overwrites a running version; each version has its own directory. Failed staging leaves the prior version usable. Rollback means launching the previous version or repointing the shortcut. Do not erase user settings on uninstall. No automatic publishing or Git changes are authorized by this plan.

## Artifacts and Notes

Generated packages and test profiles belong under ignored `.local`. Source live regression: `.local/milestone-7-smoke.json`, Iriun 1920x1080 / advertised 29.97, RVM 21.48 preview FPS and 37.87 ms processor-call time. Settings/crash artifact: `.local/hardening-result.json`. Local preview rate reflects changed source delivery, not an optimization claim. Initial framework-dependent ZIP was 87,243,040 bytes and included both ONNX models, DirectML, FFmpeg and licenses.

## Interfaces and Dependencies

Use System.Text.Json and filesystem APIs already available in .NET, existing Microsoft.Extensions.Logging, WPF and PowerShell. Add settings storage in App and a `CameraReconnect` controller in Core using `CameraSession` and `CancellationToken`. No changes to frame ownership or virtual-camera shared-memory protocol are necessary.

Revision: initial plan created before implementation on 2026-10-02.

Revision: implementation and initial validation recorded on 2026-10-02; framework-dependent delivery selected to avoid an untested runtime deployment mode.

Revision: final artifact verified on 2026-10-02. `.local/packages/Veylo-0.7.0-win-x64.zip` is 87,244,885 bytes, SHA-256 `3842CA4731456EB53DD710D5F7F43A4C8BFF2B27A9E5226AF9A681C34D21BD17`. Evidence: `.local/milestone-7-package.json`. This final verification record is maintained in the source plan after packaging, so the packaged plan contains the preceding progress snapshot. No test-owned Veylo processes remain. All locally executable acceptance checks passed; hardware and external compatibility limits remain documented in HARDENING.md.
