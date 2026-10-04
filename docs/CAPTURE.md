# Photo capture and recording

Veylo now branches its single processed-frame pipeline into preview, virtual camera, PNG photo capture and silent MP4 recording. No second camera or inference session is created. Captures never read pixels from a UI control.

## Using capture

Start the camera and wait for a processed frame. The preview toolbar offers a camera icon (Take photo, Ctrl+Shift+P), Record/Stop recording (Ctrl+R), elapsed HH:MM:SS and Recent photo. Recent photo opens the last successfully saved image in its associated Windows application. Save feedback expires after twelve seconds.

Settings → Photo and recording contains photo/video folders, 15/30/60 FPS and high-quality recording. Settings apply to the next recording; changing them does not change an active file. Defaults are Windows Pictures/Veylo and Videos/Veylo, resolved with Environment.GetFolderPath, including redirected known folders. Folders are created on first save. Timestamp-plus-GUID filenames and exclusive creation prevent accidental replacement of existing media.

| Background | PNG | MP4 / virtual output |
| --- | --- | --- |
| None | Foreground with continuous alpha | Foreground over #202020 |
| Blur, Color, Image, Video | Fully composed processed frame | Fully composed processed frames |
| Original | Original scene, opaque | Original scene, opaque |

None now means background removal. Select Original to keep the camera scene. PNG uses the full processed camera resolution, regardless of preview/window size. PP-HumanSeg supplies its refined probability mask. RVM resizes premultiplied foreground and alpha, then converts to straight BGRA, preserving soft edges without transparent-color fringes. The preview uses the same #202020 backing as opaque outputs.

## Architecture and ownership

CameraSession begins and ends ProcessedFrameHub with the camera session. FrameProcessingPipeline publishes only successfully processed frames before transferring preview ownership. The hub retains one pooled copy. Snapshot returns a separately owned pooled frame; PNG encoding runs on a worker and releases it after saving. Concurrent photo requests are bounded to one active save.

VideoRecordingService attaches a consumer holding one queued frame and one current frame. Publication copies into the existing ArrayPool and replaces stale queued frames. Encoding and disk I/O run on an independent worker; they never run in the capture callback, inference worker or UI thread. Recording failures do not stop preview or virtual output. Diagnostics report written, dropped, repeated and queued frames.

The worker schedules constant-rate output using Stopwatch time, repeating the latest processed frame when camera delivery is slower than recording FPS. It stops with an error if encoding falls more than two seconds behind, rather than silently shortening the timeline. The FFmpeg pipe has a five-second write timeout and finalization has a fifteen-second timeout.

IRecordingEncoder separates codec/container work from the frame consumer, allowing future alpha-video or audio integration. The implementation uses the already packaged FFmpeg/libx264 dependency: raw BGRA stdin, ultrafast preset, CRF 18 (high) or 23 (normal), yuv420p, MP4 faststart. See the official [raw-video input documentation](https://ffmpeg.org/ffmpeg-formats.html#rawvideo) and [libx264 encoder documentation](https://ffmpeg.org/ffmpeg-codecs.html#libx264_002c-libx264rgb). Existing bundled FFmpeg license/provenance still applies.

Stop recording, camera stop, camera change, disconnect/processor failure and normal application close finish the recording. Camera restart does not resume recording. Finalization closes stdin, waits for encoder success and then renames the exclusively reserved .partial.mp4. Failed partial files remain identifiable for diagnosis; existing files are never overwritten. Photo saves already in progress are awaited during normal close.

## Files

New Core file: ProcessedFrameHub.cs.
New App files: PhotoCaptureService.cs (also CapturePaths), VideoRecordingService.cs, FfmpegRecordingEncoder.cs (also IRecordingEncoder), CaptureControls.cs.
New checks: tests/Veylo.WindowsTests/CaptureTests.cs and scripts/Review-Capture.ps1.

Modified Core: VideoFrame, FrameProcessingPipeline, CameraSession, VideoOutput, BackgroundState.
Modified AI: BackgroundRemovalProcessor, MattingCompositor, RvmProcessor, BackgroundRenderer.
Modified presentation/platform: PreviewRenderer, Nv12Converter, ThemeService, BackgroundOptions, MainWindow, MainViewModel, SettingsWindow, UserSettings, App DI registration.
Existing model, session and UI tests are extended for the new alpha/selection/lifecycle contracts.

## Limits and next step

Recordings are silent: there is no existing audio pipeline. H.264 MP4 has no alpha support here. Odd dimensions are padded by one pixel to satisfy yuv420p; PNG dimensions are unchanged. Recording FPS cannot manufacture new camera frames. CPU encoding and pooled full-frame copies add bandwidth/CPU cost; lower the recording FPS or camera resolution on constrained machines.

Normal shutdown finalizes MP4; a process kill, power failure, full disk or driver hang cannot guarantee recovery. A bounded live soak is not evidence of multi-hour stability. Physical-camera unplug and Windows 11 acceptance still require target hardware.

A useful next feature is optional microphone capture with explicit device selection and timestamp-based audio/video synchronization behind the encoder boundary.

## Verification on 2026-10-04

Release build passed with zero warnings/errors. Automated tests cover ownership, smooth alpha for both models, PNG decoding, burst rejection/unique filenames, source disconnect cleanup, bounded recording, encoder failure, real MP4 decoding and opaque virtual-output equivalence.

Live Windows 10/Iriun checks saved ten native 1280x720 PNGs across both models and all backgrounds. A 94.90-second MP4 run with virtual output and concurrent photo capture held private memory between 630.6 and 642.1 MiB, ending at 632.0 MiB. Preview remained approximately 21 FPS, matching the delivered source rate. Camera stop and application close finalized decodable silent videos. Light/Dark/System and 740x620/minimum/maximized UI checks passed. See the execution plan for local artifact paths and measurement limits.
