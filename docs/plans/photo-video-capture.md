# Processed photos and video recording

This living ExecPlan follows `.agents/PLANS.MD`.

## Purpose / Big Picture

Take full-resolution photos and record the existing processed video without another camera or inference pipeline. None now means transparent foreground; Original remains an explicit option. PNG preserves alpha, while standard silent MP4, preview and virtual output use the same dark fallback. Recording must finalize on Stop, camera change/failure and application close.

## Progress

- [x] (2026-10-04) Inspect frame ownership, AI masks, composition, preview, virtual output, FFmpeg and UI; explain design before coding. Create missing repository application-architect skill.
- [x] Phase 1: canonical latest-frame provider and pooled PNG capture.
- [x] Phase 2: continuous-alpha output from both models and explicit opaque-consumer fallback.
- [x] Phase 3: compact capture toolbar, feedback, recent photo access and shortcuts (Recent photo opens the saved file; no gallery).
- [x] Phase 4: bounded FFmpeg recording worker with monotonic timing and safe finalization.
- [x] Phase 5: capture folders, frame rate and quality preferences.
- [x] Phase 6: ownership, transparency, recording/lifecycle tests, live regression, soak and documentation.

## Surprises & Discoveries

At inspection, BGRA buffers contained only opaque composed output. PP-HumanSeg already retains a refined continuous mask; RVM retains foreground RGB and alpha, resizing premultiplied colors before composition. Transparency must be preserved at this stage, not reconstructed from the preview. No audio pipeline exists. The pinned FFmpeg executable reports libx264 support; its supported H.264 pixel formats do not include alpha.

## Decision Log

On 2026-10-04 choose straight BGRA plus an explicit HasAlpha flag as the canonical frame contract. Default opaque frames continue to ignore source alpha. None becomes BackgroundKind.Transparent (append enum value to preserve stored values), enabling AI; Original explicitly retains raw-scene access. Photos use the latest completed canonical frame, never the WPF bitmap. Preview uses BGRA alpha over #202020; other opaque consumers flatten their owned data to the same color.

On 2026-10-04 choose an independent bounded recording consumer attached to a processed-frame hub. The hub owns one latest snapshot; the recorder owns one queued frame and one current frame. All copies use the existing pool. Encoder work and disk writes run off the UI/processing threads. Use existing FFmpeg, raw BGRA stdin, H.264/yuv420p MP4, ultrafast preset, bounded stderr and pipe/finalization timeouts. Constant-rate output duplicates latest frames according to monotonic elapsed time; excessive encoder delay fails explicitly rather than silently creating time-compressed video. Final files are published only after successful finalization; failed partial files remain identifiable.

## Outcomes & Retrospective

Implemented one canonical processed-frame hub, full-resolution alpha-aware PNG capture, bounded silent MP4 recording, toolbar/shortcuts/recent-photo access, and saved capture preferences. Release build and automated/live checks pass. Audio, alpha-capable video and multi-hour stability are not presumed supported.

## Context and Orientation

`src/Veylo.Core/VideoFrame.cs` owns pooled packed BGRA memory. `FrameProcessingPipeline.cs` processes a frame once, copies it to VideoOutput and transfers it to preview. `CameraSession.cs` serializes startup, cleanup and failures. `BackgroundRemovalProcessor.cs` and `MattingCompositor.cs` currently flatten masks; `RvmProcessor.cs` supplies RVM tensors. `PreviewRenderer.cs` currently ignores alpha. `Nv12Converter.cs` supplies opaque virtual output. `VideoBackgroundDecoder.cs` already demonstrates bounded FFmpeg subprocess lifetime. `MainViewModel.cs`, `MainWindow.xaml`, `SettingsWindow.xaml`, `UserSettings.cs` and `App.xaml.cs` provide UI, settings and service lifetime.

## Plan of Work

Phase 1 adds ProcessedFrameHub in Core, wired after successful composition and before ownership transfer. It exposes an owned snapshot and a bounded consumer attachment. PhotoCaptureService in App encodes native-size PNG from snapshots on a worker using WPF imaging, with collision-resistant filenames and serialized capture. Phase 2 appends Transparent background, preserves model alpha, adapts preview and virtual output, and changes the UI mapping so None cannot silently select raw Original.

Phase 3 adds CaptureControls with asynchronous commands and compact preview-overlay controls. Ctrl+Shift+P takes a photo, Ctrl+R toggles recording; neither replaces existing shortcuts. Feedback expires; recent-photo access opens a saved file only on user command. Phase 4 introduces VideoRecordingService with independent encoder lifetime; CameraSession ends the hub's consumer even without UI participation. Phase 5 extends settings with Pictures/Veylo and Videos/Veylo known-folder defaults, folder selection, 15/30/60 FPS and Standard/High quality. Phase 6 adds deterministic ownership/model-alpha tests, PNG decode checks and real FFmpeg output inspection, then exercises UI and sustained capture with artifacts under .local.

## Concrete Steps

From repository root:

    dotnet build Veylo.sln -c Release --no-restore
    dotnet test Veylo.sln -c Release --no-build --no-restore

Use isolated VEYLO_DATA_DIRECTORY and workspace photo/video folders in integration tests. Verify PNG dimensions, color and 0/intermediate/255 alpha; decode recorded frames with FFmpeg and inspect duration. Run existing model/background/output smoke plus capture-specific stop/change/close/failure cases. Record actual counts and artifacts below.

## Validation and Acceptance

Photo bytes must reflect processed pixels at native resolution, with real smooth alpha under None. Snapshot ownership must survive source disposal and reject stale stopped sessions. Encoding failures must not stop live preview. Recording must contain changing processed content, preserve elapsed duration, bound queued frames and finalize playable output on normal lifecycle transitions. Test malformed paths/missing FFmpeg/encoder exit. Measure frame rates and memory during a sustained run and report its duration without claiming unlimited stability. Theme/resize capture actions remain usable.

## Idempotence and Recovery

Output names include a timestamp and GUID, with exclusive file creation. Never overwrite user media. Partial recordings are clearly named and not reported as saved; graceful finalization renames to .mp4. Tests create only owned temporary/workspace media. Cancellation and close join owned work before resource disposal. No publishing, installer changes or new audio permissions.

## Artifacts and Notes

Validation pending. Preserve test evidence in .local and summarize in docs/CAPTURE.md.

## Interfaces and Dependencies

Core owns IProcessedFrameConsumer, ProcessedFrameHub and alpha/copy helpers. App owns PhotoCaptureService, VideoRecordingService and CaptureControls. Consumers borrow frames only during Publish and own any retained copies. CompleteAsync must be idempotent and join encoding. Reuse WPF imaging for PNG and the existing optional FFmpeg build for video; no new NuGet dependencies.

Revision: initial design and acceptance plan recorded on 2026-10-04.

## Verification results (2026-10-04)

Release build: zero warnings/errors; 111 automated tests passed (75 Core/AI, 36 Windows). Automated suites cover PNG pixels/opaque camera alpha, both model matte paths, rapid-photo bounding, hub ownership, disconnect cleanup without UI, bounded recording, encoder failure, a real decoded silent MP4 (including odd-dimension padding), and virtual-output alpha fallback.

Live Iriun/Windows 10 checks saved ten 1280x720 PNGs (both models × Color/Blur/Image/Video/None). None decoded as Bgra32; composed backgrounds decoded as opaque Bgr24. Live None photo had 921,533 fully transparent and 67 soft-alpha pixels. The source scene was mostly background; synthetic tests separately validate foreground color and intermediate alpha.

The sustained Release run recorded 94.90 seconds (90-second sampling plus UI operations), with virtual output active and a second photo taken during recording. Private bytes ranged 630.6–642.1 MiB, ending at 632.0 MiB without an upward trend. Preview remained approximately source-limited 21 FPS with RVM processing around 27–28 ms in logged samples. Camera stop finalized the first video; application close finalized a second 3.23-second video. FFmpeg decoded both at 1280x720/30 FPS without audio or errors. This does not establish multi-hour stability or physical-camera unplug acceptance.

Light, Dark and System UI reviews passed with the toolbar accessible at 740x620, normal and maximized layout, settings persistence and clean close. Screenshots inspected at .local/ui-review. Capture artifacts: .local/capture-review-1dfed004e43444adb3737a085f492dc3. Background photo inventory: .local/capture-background-photos.json; complete effect metrics: .local/smoke-result.json.

Implementation deviation: recent-photo access uses a compact text button instead of allocating/displaying another bitmap thumbnail. The new camera and record actions sit in a compact preview overlay, keeping the preview dominant. Abrupt process termination leaves a clearly named partial file; normal close is verified.