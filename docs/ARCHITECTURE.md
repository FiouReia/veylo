# Architecture — Milestones 0 through 6

## Scope and repository baseline

Milestone 1 established camera capture and live preview. Milestone 2 inserted bounded processing. Milestones 3–5 added selectable AI models, DirectML and configurable backgrounds. Milestone 6 adds an independent OBS-compatible virtual-camera sink. Native Windows 11 media-source integration, recording and production hardening remain future work.

## Components and dependency direction

- `Veylo.Core`: platform-independent camera/processor contracts, pooled packed BGRA frames, capacity-one handoffs, a processing worker, metrics and session orchestration. No WPF or Windows API references.
- `Veylo.Platform.Windows`: Windows MediaCapture adapter, native format discovery/selection, frame acquisition and conversion; depends on Core.
- `Veylo.AI`: replaceable model adapter, verified PP-HumanSeg ONNX loading, reusable tensors, mask smoothing and CPU composition. Depends on Core and ONNX Runtime.
- `Veylo.App`: WPF views, MVVM commands, reusable WriteableBitmap presentation, dependency-injection composition root and structured JSON logging. Depends on Core, AI and the Windows adapter.
- `Veylo.Tests`: deterministic ownership, overload and lifecycle tests. Hardware checks are separately documented.
- `Veylo.WindowsTests`: real Windows bitmap conversion, WPF rendering, and presentation-state tests without a camera.
- `tools/Veylo.Benchmarks`: a synthetic 1080p/30 source and headless consumer exercising the same Core pipeline. No camera or WPF rendering is simulated as hardware evidence.

`tools/Veylo.AiDiagnostic` validates a supplied person image and measures the full AI processor without camera or WPF presentation. Platform code can be replaced without changing the application session contract.

## Data flow and ownership

```mermaid
flowchart TD
    Camera[Camera / Windows frame reader] --> Capture[Capture callback: copy to pooled BGRA]
    Capture --> Input[Latest captured frame: capacity 1]
    Input --> Worker[Single background processing worker]
    Selection[Processor selection] -. snapshot at frame boundary .-> Worker
    Worker --> Output[Latest processed frame: capacity 1]
    Worker --> Copy[Copy to virtual output: capacity 1]
    Copy --> Sink[Independent output worker: BGRA to NV12]
    Sink --> Map[OBS shared memory: three protocol slots]
    Map --> Consumer[Registered OBS Virtual Camera / external consumer]
    Output --> Renderer[Existing WPF renderer]
    Renderer --> Preview[Live preview]
```

Native callbacks and conversion remain unchanged. Capture transfers an owned `VideoFrame` to `FrameProcessingPipeline.Publish`; its input uses the existing `LatestFrameBuffer`. Each frame owns a rented byte array, bounded by dimensions and accessed only up to `Length`. The worker takes exclusive ownership, lends it to the selected processor, and transfers it to the output buffer after successful processing. The renderer takes and disposes the output after the existing bitmap copy. Both buffers permanently close per session, rejecting and disposing late publications. The renderer reuses its bitmap until dimensions change.

Both queues use newest-frame-wins replacement. A slow processor retains at most one waiting input; a slow renderer retains at most one waiting output. A replaced frame is returned to the pool once. At most four managed frames can be owned across the two slots, current processing and current rendering, plus short-lived producer/copy/replacement resources. Pool-retained arrays and native driver buffering are separate from that bound. No per-frame task or dispatcher operation is created by the processing stage.

One long-running task owns processing for each capture session. It sleeps on an `AutoResetEvent`, a signal that combines repeated notifications instead of queuing work items. Processor code executes outside the publication/lifecycle lock. The worker uses one processor snapshot for the entire frame; UI changes take effect on a subsequent dequeued frame, including while capture is running. An already processed/in-flight frame may still display once after a selection change. The original processors are stateless and transform the same array; horizontal flip swaps whole pixels and grayscale preserves alpha. AI retains reusable buffers and temporal history.

Session operations remain serialized by `CameraSession`. Start failure rolls back capture and the worker. Stop closes both buffers, cancels the worker and wakes it if idle, then stops the source off the dispatcher. It always joins processing, including when native stop fails. Signal/cancellation resources are disposed only after worker completion. Late callbacks synchronize with shutdown and cannot touch a disposed signal. Frame disposal in a `finally` block covers cancellation and processor exceptions. Shutdown continues to cancel pending startup and await release asynchronously. Camera/mode changes retain stop/select/start behavior; processor changes require no camera restart.

A processor exception becomes `VideoProcessingException`. The engine closes the failed session, logs it and exposes the error to the UI. The partially transformed frame is never published. The user can choose Original and restart without rebuilding the capture subsystem. Processors must honor cancellation; forcibly terminating arbitrary uncooperative processor code is not supported.

MediaCapture initialization is invoked asynchronously on the application's STA dispatcher, as required by the API for permission handling. This is an API control-plane exception, not frame processing on the UI thread. Native frame acquisition/conversion runs on frame-reader callback threads. UI rendering pulls at display cadence; it never queues a dispatcher operation for every capture event.

## Processor contract and future outputs

RVM MobileNetV3 is a second selectable `IVideoProcessor`, registered alongside PP-HumanSeg. `RvmModel` owns its ONNX session, RGB input and four recurrent states. `RvmProcessor` owns the model and a `MattingCompositor`, which preserves continuous alpha and uses predicted foreground RGB. This separate processor deliberately avoids the mask-only segmentation adapter and its thresholding. State advances only on the single processing worker; retained native outputs live until the next run completes, then are released. Reset/format changes/frame discontinuities clear recurrent outputs. The bounded capture handoff continues dropping stale frames when CPU inference cannot keep up; no unbounded history or UI inference is introduced. See MODEL.md for the 512-pixel CPU input limit and licensing.

`IVideoProcessor.Process(VideoFrame, CancellationToken)` borrows exclusive mutable BGRA bytes for the duration of one call. It must not retain or dispose the frame. The worker calls the default `Reset()` hook on first activation and when it observes a different selected processor. Stateless processors need no changes. The AI processor initializes lazily on this worker, resizes to RGB tensors, runs synchronous CPU inference, refines the mask and composites into the same frame. Its history also resets on resolution changes or callback gaps above 500 ms.

`IBackgroundRemovalModel` lives in AI and separates model-specific dimensions, initialization, prediction, reset and disposal from the processor. Verified bytes are passed directly to ONNX Runtime after SHA-256/size validation. Session metadata must match the pinned tensor contract. Input/output tensors and mask arrays are reused. Per-frame cancellation registration terminates native inference through RunOptions; native session construction observes cancellation before/after its call. The app owns the processor through DI, which owns the model. Shutdown explicitly stops/joins CameraSession before DI disposes model resources. See [model contract and provenance](MODEL.md).

The output buffer has no WPF dependency. Milestone 6's `VideoOutput` makes a separate owned copy before the processing worker transfers the original to preview. `IVideoSink.Write` borrows that copy on an independent worker; it cannot retain/dispose it. Output holds at most one waiting frame and one in-flight frame, plus a transient publisher copy, in addition to the existing preview/capture bound. Consumer slowness never blocks the processing worker beyond the fixed frame copy. Replaced/failed/cancelled output frames are counted separately.

`ObsVirtualCameraSink` resides in the Windows adapter. It owns reusable NV12 storage and an exclusively created named memory mapping. It uses the official OBS user-mode DirectShow component, registered for current-user x64 desktop consumers by a reversible setup script. The output worker owns construction, conversion, publication and disposal; it calls no WPF APIs. Output errors are stored and surfaced separately from capture failures. CameraSession stops and joins output on capture stop/failure; closing the app repeats cleanup safely. Output defaults off and needs an explicit UI start after capture restart. See [virtual-camera contracts, registration, provenance and compatibility](VIRTUAL-CAMERA.md).

## Technology and dependencies

Milestone 4 uses `InferenceSettings` to select CPU, DirectML or automatic initialization fallback. The app's normal AI processors use Automatic; separate CPU processors allow explicit comparison and recovery. Each processor owns its session, and previously initialized sessions remain loaded for fast switching. Actual provider selection appears in stage diagnostics; fallback exceptions are logged. Native execution failure stops the session without abandoning frame ownership, and explicit CPU restart remains available.

ONNX Runtime DirectML 1.24.4 replaces the CPU-only package and includes CPU execution. DirectML 1.15.4 is explicitly included as output/publish content, avoiding accidental loading of an older OS DLL. DirectML sessions disable memory patterns and parallel execution. RVM owns an OrtIoBinding: CPU source is rebound per frame, foreground/alpha are bound to CPU and four recurrent outputs remain on the GPU. Synchronization completes before CPU span access; bindings and retained outputs are cleared on reset and disposed before the session after worker join. Optional diagnostic profiling proves node placement; production does not enable traces.

RVM composition now caches two horizontally interpolated rows, then vertically blends Vector4 colors and packs pixels using SSE2 with a scalar fallback. PP-HumanSeg also uses SIMD blending/packing. Both preserve opaque BGRA output and the existing renderer. Capture, RGB preprocessing, composition and WriteableBitmap upload are still CPU paths; there is no Direct3D shared-texture or zero-copy claim. See [GPU ownership, evidence and remaining interop work](GPU.md).

Use .NET 10, C#, x64, WPF, Microsoft.Extensions.DependencyInjection and Microsoft.Extensions.Logging abstractions. Windows SDK projections come from the Windows target framework. Tests use xUnit and Microsoft.NET.Test.Sdk. Exact versions live in project files and restore lock files.

Windows 11 is the product target. A Windows 10 build 19041 API floor permits development validation on the available machine; this does not establish Windows 11 acceptance. See ADR-001 for the capture decision.

## Measurement

Milestone 5 introduces a shared immutable `BackgroundSelection`, read once per processed frame. Each AI processor owns reusable `BackgroundRenderer` storage. Solid backgrounds require no full-frame fill; media backgrounds are resized and cached by source version and output size. Blur downsamples the original camera image before composition. RVM resizes premultiplied foreground and alpha before blending with full-resolution background pixels; PP-HumanSeg keeps its temporal mask smoothing.

The WPF `BackgroundControls` service loads images off-thread and serializes decoder replacement. `VideoBackgroundDecoder` owns a cancellable FFmpeg process, drains bounded diagnostics, and publishes BGRA into `BackgroundFrames`, a capacity-one slot. Publication transfers ownership; composition copies under a lock, so it never retains a pooled decoder frame. Switching backgrounds does not replace the processor or reset inference state. Video is stopped and joined when capture stops, an AI processor is deselected, or the app closes. See [background contracts and dependency provenance](BACKGROUNDS.md).

Capture FPS counts frames delivered into the pipeline. Processing FPS counts successfully processed frames; preview FPS counts copies to WPF, not monitor scanout. A frame carries monotonic arrival, processing-start and processing-end timestamps. Processing time measures just the selected processor call; callback-to-preview latency includes native copy, input waiting, processing, output waiting and WPF copy, excluding exposure and display scanout.

`PipelineMetrics` combines cumulative input/output drops and failed/cancelled in-flight frames. Driver/Windows acquisition drops are not observable through this counter. Each queue depth is separately zero or one. Sampling has one diagnostics consumer and reports interval rates/means; stage snapshots are not a single atomic hardware trace, so a boundary may differ by one in-flight frame. UI updates remain once per second and structured aggregate logs every five samples. The optional IProcessorDiagnostics interface supplies interval preprocessing, inference, mask-refinement and composition means, plus one-time model-load timing. GPU metrics remain unavailable. See [PERFORMANCE.md](PERFORMANCE.md) for measured rates, allocation scope and the headless-versus-WPF distinction.

## Risks and limits

Milestone 7 adds `CameraReconnect` above the existing serialized session: capture failures are distinguished from processing failures, and the UI retries only the explicitly started device/mode with five cancellable backoff attempts. A one-second metrics observation detects ten seconds with no delivered frames. It releases the pipeline before recovery and never re-enables virtual output. Native driver hangs remain cooperative-cancellation limits.

`SettingsStore` uses versioned JSON and flushed temporary-file replacement. UI preferences are sampled once per second and on close; no persistence occurs on frame workers. `RunState` holds an exclusive profile lock with an unclean-exit marker. Startup never begins capture; an unclean marker also selects Original. Fatal exceptions are logged without suppressing process termination. Logs retain ten prior runs plus the current bounded file. Packaging installs versioned folders and activates a completed install with a Start menu shortcut; no updater service is introduced. See [hardening and compatibility](HARDENING.md).

- Drivers vary in advertised color stream modes and BGRA conversion support; enumerate actual rational FPS and subtype combinations and surface negotiation errors.
- Exclusive camera control enables format selection but can conflict with other camera applications. Windows privacy settings can deny access.
- Native calls depend on driver cooperation; cancellation cannot guarantee interruption of a hung driver. Do not abandon an in-flight initialization and dispose underneath it.
- CPU copies and WPF upload are deliberate initial technical debt. Benchmark before adding Direct3D interop.
- The shared byte-array pool can grow transiently when previously unseen concurrent demand occurs. A stable managed ownership bound is not a promise of constant process memory or zero allocation.
- Camera unplug/start-stop races require hardware validation in addition to deterministic tests. No automatic reconnect in Milestone 1.
- Bound dimensions and frame byte calculations. No unsafe native pointer code, network transmission, or microphone capture is needed. Media persistence is explicit through photo and recording commands.

## Sources

- [Windows frame-reader documentation](https://learn.microsoft.com/en-us/windows/apps/develop/camera/process-media-frames-with-mediaframereader): native frame formats, CPU frame delivery, reader lifecycle.
- [MediaCapture initialization](https://learn.microsoft.com/en-us/uwp/api/windows.media.capture.mediacapture.initializeasync): STA initialization and permission handling.
- [WinRT APIs from desktop applications](https://learn.microsoft.com/en-us/windows/apps/desktop/modernize/winrt-apis-desktop-apps): Windows target framework integration.
- [.NET support policy](https://dotnet.microsoft.com/en-us/platform/support/policy): .NET 10 LTS selection.

## Processed media capture

ProcessedFrameHub receives completed composition before preview ownership transfer, retains one pooled latest frame and fans out to a bounded recording consumer. PhotoCaptureService encodes owned snapshots; VideoRecordingService independently feeds FFmpeg with constant-rate BGRA. VideoFrame.HasAlpha defines straight alpha for transparent foreground. Opaque preview/virtual/MP4 paths use #202020 backing. See [capture ownership, encoding and lifecycle](CAPTURE.md).
