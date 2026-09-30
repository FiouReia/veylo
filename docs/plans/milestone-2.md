# Add a bounded background video-processing stage

This ExecPlan is a living document maintained under `.agents/PLANS.MD`. `AGENTS.MD` refers to `.agent/PLANS.md`; the actual repository file is `.agents/PLANS.MD` and supplies the plan format.

## Purpose / Big Picture


Users will be able to change a live camera preview between Original, Horizontal Flip and Grayscale without restarting capture. A separate worker will transform frames, keeping the WPF user-interface thread responsive. The display will report capture, processing and preview rates, processing time, latency, drops and bounded queue depth. No AI, recording or virtual-camera output is included.

## Progress


- [x] (2026-09-30) Read the task, local instructions, architecture, roadmap, relevant skills and capture/preview/session code.
- [x] (2026-09-30) Baseline Release build/tests: 13 Core plus 3 Windows tests pass.
- [x] (2026-09-30) Existing camera smoke test passed discovery, frames, stop/restart and clean close with Iriun Webcam.
- [x] (2026-09-30) Implemented processor contract, three effects, worker and timestamps while preserving capture, frame buffer and renderer implementations.
- [x] (2026-09-30) Integrated session lifecycle, live selection and metrics; 25 Core and 5 Windows tests pass.
- [x] (2026-09-30) Synthetic 1080p/30 diagnostics sustain approximately 30 FPS for all effects; overload test drops stale frames with both queues bounded.
- [x] (2026-09-30) Actual 1080p Iriun capture switches all effects live at approximately 21.5 FPS, with explicit stop/restart, fresh frames and clean shutdown.
- [x] (2026-09-30) Updated architecture, roadmap, README and detailed performance evidence.
- [x] (2026-09-30) Final locked restore succeeds; complete Release build reports zero warnings/errors; all 30 tests pass (25 Core, 5 Windows). Test-owned app/benchmark processes exited.

## Surprises & Discoveries


The repository is not a Git working tree, so there is no safe existing history in which to make the frequent commits suggested by the plan guidance. Work will remain as reviewable source files; no repository is initialized automatically. The previous milestone documented about 21 FPS from Iriun Webcam on Windows 10. The user has now explicitly accepted Milestone 1 and authorized Milestone 2; earlier roadmap gating does not override that authorization. New tests must still distinguish real hardware from software/synthetic sources.

The original session test assumed capture published to preview synchronously. Its first run failed at that assertion after introducing the worker; it now waits for processed output while preserving disposal/restart assertions. All 30 tests now pass.

Initial allocation totals were much larger than the tiny frame wrapper: roughly 14–28 KiB amortized per frame. Measuring the producer separately identified occasional approximately 8 MiB buffer-pool growth after warmup; processor-call allocations were zero. Grayscale's final baseline had no such growth and approximately 74 process-wide allocated bytes per frame. Avoid equating pooled buffers with zero allocation.

## Decision Log


Decision: retain `WindowsCameraSource`, `VideoFrame`, `LatestFrameBuffer`, `PreviewRenderer` and camera enumeration/format negotiation. Add only the processing worker and integration required by the task. Rationale: these existing components have tested ownership/lifecycle behavior. Date/author: 2026-09-30, Codex.

Decision: use two capacity-one buffers, meaning each retains at most one waiting frame, with one exclusively owned frame being processed and at most one held by the renderer. Replacing a waiting frame disposes its pooled bytes. Rationale: both a slow processor and a slow renderer must discard stale work rather than accumulate latency. Date/author: 2026-09-30, Codex.

Decision: one long-running processing task per camera session, sleeping on an auto-reset signal when idle. The signal coalesces repeated notifications and never stores a queue of per-frame tasks. Processors operate synchronously on the worker with a cancellation token and borrowed exclusive access to the frame. Rationale: current CPU effects and future synchronous inference fit this model without work on the capture callback or UI thread. Date/author: 2026-09-30, Codex.

Decision: processor failures stop the current session with a visible error; a fresh session can restart using any selected processor. Rationale: avoid presenting a partially modified frame or silently returning unprocessed imagery. Camera enumeration and the capture adapter remain reusable. Date/author: 2026-09-30, Codex.

Decision: report headless synthetic measurements separately from native-source WPF measurements and add producer/processor allocation counters only to the diagnostic wrapper. Rationale: the available software source delivers about 21.5 FPS, whereas the worker sustains synthetic 1080p/30; combining them would hide the input-rate limit or mislabel headless throughput as rendering. Date/author: 2026-09-30, Codex.

## Outcomes & Retrospective


The working result is Original/Horizontal Flip/Grayscale through a dedicated worker, with separate capacity-one input/output slots, cooperative stop, clear processor failure recovery and live metrics. Capture adapter, original pooled buffer implementation and renderer were preserved. Tests validate pixel correctness, bounded ownership and live selection off the dispatcher. Synthetic processing sustained approximately 30 FPS at 1080p; real Iriun/WPF delivery remained approximately 21.5 FPS. Artificially slow processing replaced 140–173 stale inputs per ten-second window without an expanding queue. Full results, scope and remaining physical-camera/Windows 11 gaps are in `docs/PERFORMANCE.md`. No Milestone 3 work was performed.

Created `src/Veylo.Core/IVideoProcessor.cs`, `VideoProcessors.cs`, `FrameProcessingPipeline.cs`, two Core test files, the benchmark project/program/lock file, this plan and `docs/PERFORMANCE.md`. Modified Core session/timestamps, WPF view model/XAML, existing session/Windows tests, smoke script, solution and documentation. No production package dependencies were added.

## Context and Orientation


The solution is `Veylo.sln`. `src/Veylo.Core/CameraSession.cs` serializes device operations through a semaphore and currently publishes frames straight into `LatestFrameBuffer`. A `VideoFrame` owns a rented packed BGRA byte array; BGRA stores blue, green, red and alpha for each pixel. The renderer takes ownership, copies to a reused WPF bitmap and returns the rented array on disposal. `src/Veylo.Platform.Windows/WindowsCameraSource.cs` is the real native adapter and needs no redesign. `src/Veylo.App/MainViewModel.cs` runs commands and samples metrics once per second. `tests/Veylo.Tests` covers deterministic engine behavior; `tests/Veylo.WindowsTests` covers Windows bitmaps and WPF. `scripts/Smoke-Test.ps1` launches the actual app and drives it with Windows UI Automation.

## Plan of Work


First add `IVideoProcessor`, three stateless CPU effects and `FrameProcessingPipeline` in Core. A processor borrows one frame during `Process(frame, token)` and must not retain or dispose it. The worker owns that frame until it transfers it to its output buffer. Select the processor once at each frame boundary. Preserve the capture-arrival timestamp; add processing start/end timestamps for timing. The pipeline owns its worker, cancellation source and signal, and joins the worker before disposing synchronization resources. Late capture callbacks must safely dispose frames without touching a disposed signal. Failure and cancellation dispose the current frame and both pending buffers.

Then make CameraSession own a pipeline instead of a raw preview buffer, preserving its `Frames` property as the pipeline output so the renderer does not change. Add processor selection and aggregated metrics to the session. Extend the view model and XAML with an always-available-during-capture effect picker and processing diagnostics. Camera changes retain the existing stop/select/start flow; effects do not restart capture.

Add deterministic tests with a deliberately blocked processor to prove newest-frame delivery, bounded retained resources, processor changes at frame boundaries, cancellation and failure/restart. Add known-pixel tests for odd/even row widths, alpha preservation and grayscale. Adapt the existing session test that assumed synchronous publication, without weakening the ownership assertions.

Add a console diagnostic under `tools/Veylo.Benchmarks` using synthetic 1920x1080 frames at a requested 30 FPS. It exercises the real Core pipeline and reports a headless sink rate, explicitly not WPF rendering. Measure allocations after warmup. Extend the actual WPF smoke test to select available 1080p modes, change effects and record processing diagnostics. Use those separate measurements to distinguish source delivery limits from processing capacity.

## Concrete Steps


Run commands from `D:\Side Projects\CodexTesting\Video_backgroundremover`:

    dotnet test Veylo.sln -c Release --no-restore
    powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Smoke-Test.ps1 -Capture -DurationSeconds 3

After implementing the Core/GUI changes, build and test the whole solution. Add the benchmark project with `dotnet sln Veylo.sln add tools/Veylo.Benchmarks/Veylo.Benchmarks.csproj`, restore required project assets, and run its documented command. Keep package versions unchanged unless compilation requires a justified change. An interactive desktop and camera access are required only for actual app smoke runs. Sandbox network or GUI access failures require the corresponding escalation, not a workaround.

Implemented diagnostic and acceptance commands:

    dotnet restore Veylo.sln --locked-mode
    dotnet build Veylo.sln -c Release --no-restore
    dotnet test Veylo.sln -c Release --no-build --no-restore --logger trx
    dotnet run --project tools/Veylo.Benchmarks -c Release --no-build -- --seconds 20
    dotnet run --project tools/Veylo.Benchmarks -c Release --no-build -- --seconds 10 --delay-ms 60
    powershell -NoProfile -File scripts/Smoke-Test.ps1 -Capture -Effects -DurationSeconds 10 -ModeWidth 1920 -ModeHeight 1080

## Validation and Acceptance


Run the complete solution build and test suite with warnings as errors. Known-pixel tests must prove transformations; a blocking processor test must show only the newest waiting frame proceeds after release and all superseded arrays are returned once. Cancellation must unblock the worker and release buffers. Throwing processors must surface errors and permit camera restart. The GUI must switch effects while live, show a nonzero processing rate and time, and still stop/restart/close cleanly.

Expected final automated results are 25 Core tests and five Windows tests passed. `SlowProcessorKeepsOnlyNewestWaitingFrameAndRunsOffPublisherThread` demonstrates bounded stale-frame replacement, while `ViewModelChangesProcessorWhileRunningWithoutRestartingSource` and `BackgroundProcessedPixelsReachReusedWpfRenderer` exercise the new integration. The UI smoke records exactly two capture starts, proving selection did not introduce extra device restarts.

Run the synthetic benchmark at 1920x1080 and requested 30 FPS for each effect after warmup. Record actual produced/processed/sink rates, queue depth, drops, processing time, arrival-to-sink latency and allocation scope. Report real WPF rendering and source identity separately; never label synthetic or software-camera delivery as physical webcam validation. Write concrete results and bottlenecks to `docs/PERFORMANCE.md`.

## Idempotence and Recovery


Builds, tests and diagnostics may be repeated. Keep reports under ignored `.local` or test result folders and summarize them in documentation. Do not delete user files or change camera drivers/settings. On a processor error, stop and dispose the failed pipeline, select Original and restart. On smoke-test failure, close the test-owned app before rebuilding; do not kill unrelated processes.

## Artifacts and Notes


Baseline test evidence:

    Core: Passed 13, Failed 0, Skipped 0.
    Windows: Passed 3, Failed 0, Skipped 0.

## Interfaces and Dependencies


In `src/Veylo.Core/IVideoProcessor.cs`, introduce `string Name { get; }` and `void Process(VideoFrame frame, CancellationToken cancellationToken)`. Implement Original, Horizontal Flip and Grayscale in Core without new packages. `FrameProcessingPipeline` exposes owning `Publish(VideoFrame)`, output `LatestFrameBuffer`, metrics sampling and asynchronous stop/disposal. `CameraSession` keeps `IVideoSource` unchanged and exposes processor selection independently of the UI. Additional outputs are possible by adding a delivery stage after processing with an explicit copy/lease ownership policy; do not concurrently give multiple consumers the same mutable pooled frame in this milestone.

Revision note: initial plan records the narrow insertion into working Milestone 1 code, baseline tests, and the distinction between synthetic capacity and hardware acceptance.

Revision note (2026-09-30): processing and lifecycle tests are passing. The prior synchronous-preview assertion was updated to await processed output. Added headless diagnostics without changing the camera adapter or adding runtime packages; live WPF effect verification and measurements remain next.

Revision note (2026-09-30): live and synthetic/overload runs completed, allocation scope clarified, documentation updated and remaining environment gaps recorded. Final solution verification remains before handoff.

Revision note (2026-09-30): final restore, full solution build and all 30 tests passed. Milestone 2 is complete within the documented local validation scope; no further implementation milestone was started.
