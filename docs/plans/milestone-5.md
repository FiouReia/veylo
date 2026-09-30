# Milestone 5: selectable backgrounds

This living plan follows `.agents/PLANS.MD`.

## Purpose / Big Picture

Veylo will replace the fixed dark AI background with solid color, camera blur, a local image, or a looping silent local video. Both PP-HumanSeg and RVM retain their temporal state while effects change. Camera frames remain local and unsaved.

## Progress

- [x] (2026-09-30) Inspect composition, worker ownership, UI lifecycle and media options.
- [x] (2026-09-30) Implement background state, bounded media source and worker rendering.
- [x] (2026-09-30) Connect both AI processors and add desktop controls and media lifecycle.
- [x] (2026-09-30) Validate 69 tests, clean Release build, all eight live model/effect combinations and stop/restart/close.
- [x] (2026-09-30) Record final performance and decoder-cleanup check after AI deselection/reselection with Video retained. No Veylo/FFmpeg processes remained.

## Context and Orientation

`src/Veylo.Core` owns pooled BGRA frames (four bytes per pixel) and a single processing worker with capacity-one input/output buffers. `src/Veylo.AI/BackgroundRemovalProcessor.cs` blends camera color using PP-HumanSeg probability; `RvmProcessor.cs` and `MattingCompositor.cs` blend predicted foreground and continuous alpha (foreground opacity). `src/Veylo.App/MainViewModel.cs` controls WPF capture lifecycle. Model sessions must not reload when only a background changes.

## Decision Log

Use a shared atomic immutable selection and a locked capacity-one media frame source. Render backgrounds on the existing processing worker. RVM resizes premultiplied foreground and alpha before blending with the full-resolution background, preventing colored transparent edges. Use an external pinned FFmpeg executable for local looping video because the existing native camera adapter does not expose GPU surfaces suitable for MediaPlayer frame-server mode. Bound decoded video to 640x360 at 15 FPS and mute audio. No new NuGet dependency is required.

## Surprises & Discoveries

FFmpeg was not initially installed. Gyan's pinned 9.0.2 essentials archive is 114768076 bytes with SHA256 60f467265b1e312373dbcd92200c2618a74850f98d3d078e94296bb3fa2047ba. Existing tests number 57. This machine runs Windows 10 with an Iriun software camera; Windows 11 and physical-camera quality remain separate acceptance work.

Initial direct bilinear resizing cost approximately 50 ms for a 1080p blur backdrop. Caching horizontal coordinate weights and two interpolated rows reduced PP blur total processing from 75.69 to 31.68 ms and RVM from 94.26 to 45.89 ms in short live samples. Scalar-reference tests cover aspect ratios and dimension changes. The native file dialog's filename Edit control was absent from its UI Automation descendants on this host; the smoke test addresses the test-owned native control by its verified ID 1148. A build attempted during a running smoke test encountered DLL locks; rebuilding after clean app exit succeeded with zero warnings/errors.

## Plan of Work

First add Core background selection and frame storage, then AI background rendering with reusable arrays and row cancellation. Keep existing constructor defaults for diagnostics/tests. Next implement App image loading and a cancellable FFmpeg decoder with drained error output, bounded frames and process cleanup. Expose mode, color, blur strength and file selection in WPF. Stop decoding when capture stops or video is deselected; join decoding during close. Reject invalid media without stopping camera capture. Finally extend tests and run actual decoding and UI checks.

## Concrete Steps

Run from the repository root: `dotnet build Veylo.sln -c Release --no-restore`, then `dotnet test Veylo.sln -c Release --no-build --no-restore`. Install the optional pinned decoder with `powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Setup-FFmpeg.ps1` and rebuild. Launch the Release app and select an AI processor, start capture, and switch all four backgrounds. Record results below.

## Validation and Acceptance

Tests must demonstrate opaque foreground preservation, transparent background replacement, soft alpha blending, image cropping, blur invariance on uniform input, and safe replacement/disposal of media frames. Decode a generated video with spaces in its path, verify frames advance and loop, then cancel and verify process termination. Exercise live switching, stop/restart and close. Report processing measurements without claiming a camera FPS unsupported by the source.

## Idempotence and Recovery

Setup verifies a pinned archive hash and installs only expected files into ignored local assets. Missing decoder affects video selection only. Cancelling a file dialog leaves selection intact. Media errors show actionable status; solid color is a fallback. Build and tests may be rerun without deleting assets. Never delete user media.

## Interfaces and Dependencies

Core exposes `BackgroundState`, `BackgroundSelection`, `BackgroundKind` and a bounded `BackgroundFrames` source. AI owns a per-processor `BackgroundRenderer`; App owns decoder and file loading. Frame publication transfers ownership; composition copies a consistent frame under a short lock. FFmpeg uses argument lists without a shell, only local file/pipe protocols, no audio and cancellable reads.

## Artifacts and Notes

Final Release build: zero warnings/errors. Tests: 61 Core/AI and 8 Windows, 69 passed, none skipped. Live smoke PID 8104 selected all four backgrounds with both automatic AI models at 1920x1080, switched to Original and back with Video retained, stopped/restarted and closed cleanly. Exactly two capture starts were logged and no errors. No Veylo/FFmpeg processes remained afterward. Raw local output: `.local/milestone-5-smoke.json`; durable measurements: `docs/PERFORMANCE.md`.

## Outcomes & Retrospective

All four backgrounds are implemented with both models, a pinned decoder, bounded frame ownership and session cleanup. Release build and 69 tests pass. Full model/effect live switching, AI deselection/reselection with Video retained, stop/restart and close passed. Final AI preview samples were 13.9–14.6 FPS on the approximately 14 FPS Iriun source. PP processing ranged 24.15–31.84 ms; RVM ranged 37.76–45.97 ms. This is not proof of 30 FPS delivery or physical-camera/Windows 11 quality. Virtual-camera output remains Milestone 6.

Initial plan records the chosen implementation and acceptance before source edits.

2026-09-30 update: implementation and automated/live evidence added; separable resize caching replaces the initial per-pixel four-sample implementation because measured CPU overhead was material.

2026-09-30 final update: completed final lifecycle run, process cleanup check and test suite; recorded the available environment's acceptance and remaining hardware limits.
