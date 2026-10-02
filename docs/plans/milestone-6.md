# Milestone 6: processed frames to a virtual camera

This living plan follows `.agents/PLANS.MD`.

## Purpose / Big Picture

Allow external webcam applications to receive Veylo's processed frames while local preview continues. Output must be explicitly enabled, independently bounded and fail without stopping camera capture. Milestone 7 packaging and general reconnect work are outside scope.

## Progress

- [x] (2026-09-30) Inspect current pipeline, requirements and Windows media guidance.
- [x] (2026-09-30) Verify Microsoft native virtual-camera API requires build 22000; local machine is Windows 10 build 19045.
- [x] (2026-09-30) Implement independent bounded sink and OBS-compatible Windows transport.
- [x] (2026-09-30) Add explicit UI output control, reversible current-user registration and lifecycle handling.
- [x] (2026-09-30) Locked restore, clean Release build and 80 tests pass. FFmpeg and Chrome receive both synthetic colors through the real camera.
- [x] (2026-09-30) Live busy-output failure/retry, both AI models, independent output stop/restart, capture restart and close pass.
- [x] (2026-09-30) Record final warmed live measurements and cleanup; documentation complete.

## Context and Orientation

`src/Veylo.Core/FrameProcessingPipeline.cs` owns one processing worker and an exclusive pooled BGRA frame. Its output currently transfers ownership to WPF through a capacity-one buffer. `CameraSession.cs` serializes capture start/stop. `src/Veylo.Platform.Windows` contains native integration; `src/Veylo.App` owns UI and DI. Existing processors and backgrounds must remain unchanged. Copy each processed frame to a separate bounded output worker before transferring the original to preview. A blocked consumer must not own or mutate preview's pooled buffer.

## Decision Log

2026-09-30: Investigate Media Foundation first as required. `MFCreateVirtualCamera` requires Windows 11 and a separately registered COM media source. Implement the smallest verifiable local vertical slice using the official OBS user-mode DirectShow camera component and its shared-memory protocol. Consumer name is honestly `OBS Virtual Camera`; do not claim a native branded Veylo device. Keep the sink independent so a future Windows 11 native implementation can replace the adapter. No kernel driver, OBS streaming, account login, or call transmission is needed.

Use official OBS 32.2.2 Windows x64 archive, SHA256 `4d6e40e3ab155f56b30de517380566a206d74b63cdf5ad49aa596924768f97e1`. Its queue has an 80-byte header rounded to 96 bytes, three NV12 frame slots with 32-byte frame headers, width/height at offsets 28/32, 100-nanosecond frame interval at 40, and ready state 2. Publish the read index only after copying a complete frame. Refuse to create a writer when the named map already exists; never overwrite OBS's active output. OBS consumer repeats the most recent frame at its negotiated cadence.

## Surprises & Discoveries

The working tree initially contains an unrelated untracked file named `exit`; preserve it. OBS is not installed in the standard Program Files location. The existing preview is Windows MediaCapture/WPF, so a virtual-output failure must not route to the capture failure callback.

The official DLL is signed by OBS Project and works with current-user x64 COM/capture-device registration; administrator or kernel-driver installation was unnecessary. Its formats are available after the producer has published, so the documented sequence starts output before opening a consumer. Setup uninstall/reinstall was verified and the component remains installed for the user.

Chrome creates `DevToolsActivePort` before its short exclusive write is complete; the test harness now retries that startup-file read. Final consumer verification received 91 DirectShow frames (46 red, 45 blue), and Chrome sampled 14 red/18 blue frames at negotiated 1280x720/30. No fake camera input was enabled. The first PP live sample included a 2.9-second cold model load despite a three-second fixed warmup; the smoke test now waits for model diagnostics before skipping three metric windows.

OBS's official security advisories page listed no published advisories on 2026-09-30. The pinned release notes were checked; only its signed camera component is installed, not its streaming/encoding application. This is dependency provenance review, not a complete security audit.

## Plan of Work

First add a Core output controller with a capacity-one copied-frame buffer, worker-owned sink start/write/disposal, separate diagnostics and captured failures. Connect it to the pipeline through an optional typed dependency so existing callers continue working. Add a Windows sink converting BGRA to bounded NV12 and writing OBS's named mapping. Use monotonic timestamps, explicit output enable/disable and stop output when capture ends. Add setup with pinned asset verification and reversible camera registration, preserving existing installations. Validate pixel conversion and protocol, slow/failing sink isolation, cancellation and restart. Finally open the registered camera with FFmpeg DirectShow and a browser/other installed consumer, then document actual evidence.

## Concrete Steps

From the repository root run `dotnet build Veylo.sln -c Release --no-restore` and `dotnet test Veylo.sln -c Release --no-build --no-restore`. Run the setup script once written, then start Veylo, capture, and explicitly start virtual output. In an external consumer choose `OBS Virtual Camera`; confirm processed effects appear. Stop output and verify local preview continues. Stop capture/close and confirm no writer remains.

## Validation and Acceptance

Require independent frame ownership, a capacity-one waiting sink frame, failure isolation, no silent overwrite of another publisher, BGRA→NV12 color correctness, consumer-visible advancing frames, start/stop/restart, and cleanup. Record which consumers actually pass; do not equate a shared-memory reader test with a real camera consumer. Windows 11 native API and unavailable conferencing applications remain explicitly unverified.

## Idempotence and Recovery

Downloads live under ignored `.local`. Setup verifies hashes and extracts only expected paths. Camera registration must have an explicit unregister operation and must not replace an existing registration pointing elsewhere. Output defaults off. On errors, dispose only output resources and preserve preview. Do not modify the unrelated `exit` file or Git history.

## Interfaces and Dependencies

Core will expose `IVideoSink` and `VideoOutput` with borrowed frame writes and copied publication. The Windows implementation will own a named memory mapping, NV12 storage and provider availability detection. UI owns output commands and diagnostics, while the processing worker only makes a bounded copy. No new NuGet package is planned. OBS is GPL-2.0-or-later; preserve its license and source provenance.

## Artifacts and Notes

Source research is in ignored `.local/obs-source`. Final synthetic consumer evidence is `.local/m6-consumer-verification.jsonl`: 374 published, 373 written during sampling, zero drops, 19.81 ms mean output work; the final in-flight frame is cancelled at stop. Documentation is in `docs/VIRTUAL-CAMERA.md`. Unit tests: 66 Core/AI and 14 Windows, all passed.

Final live smoke PID 7068: PP preview 14.16 FPS with 27.36 ms processor calls; RVM preview 14.22 FPS with 36.94 ms processor calls. Final virtual-output sample: 14.1 new FPS, 18.45 ms/output, zero output drops, queue 0/1. Capture started exactly twice; expected busy-output warning, no application errors, clean exit. Raw evidence: `.local/milestone-6-smoke.json`. A separate cleanup check found zero Veylo/diagnostic/FFmpeg processes, zero isolated diagnostic Chrome processes and no remaining `OBSVirtualCamVideo` mapping. Final full Release build passed with zero warnings/errors; whitespace checks passed.

## Outcomes & Retrospective

The OBS-compatible vertical slice is implemented and verified with two real external consumers. Current-user setup, uninstall and reinstall work. The native Windows 11 API is unavailable on this test host; compatibility output is a deliberate, documented choice. Native branded camera registration, Windows 11 and conferencing-app acceptance remain future validation/implementation work, not claims of this milestone.

2026-09-30 update: recorded implementation, signed component installation, passing tests/consumers and actual failure discoveries. Final live measurements are being collected after correcting the warmup window.

2026-09-30 completion: recorded warmed live measurements, verified all test resources released, and updated README, architecture, roadmap and performance documentation. The compatibility milestone is complete within the explicitly documented consumer/platform limits. No Milestone 7 features or unrelated file changes were made.
