# Integrate pretrained person segmentation into the existing pipeline

This ExecPlan is maintained under `.agents/PLANS.MD` (the actual location of the plan instructions referenced by `AGENTS.MD`).

## Purpose / Big Picture


Select AI Background Removal while the camera runs to keep people visible and replace the background with a fixed dark neutral preview. The implementation must run an actual pretrained ONNX model on the existing worker, report inference and composition time, and preserve responsive capture controls. This is person segmentation, not fine hair matting. GPU optimization, configurable background effects and virtual-camera output remain later milestones.

## Progress


- [x] (2026-09-30) Inspected current contracts, lifecycle, architecture, roadmap and computer-vision/security skills. Baseline: all 30 tests pass.
- [x] (2026-09-30) Researched PP-HumanSeg tensor conventions, model provenance/license and ONNX Runtime fixed-buffer inference/cancellation APIs.
- [x] (2026-09-30) Acquired hash-verified model, pinned ONNX Runtime 1.30.0 and validated actual input/output metadata with real inference.
- [x] (2026-09-30) Implemented replaceable adapter, reusable tensors, RGB preprocessing, temporal mask refinement, CPU composition and worker activation resets.
- [x] (2026-09-30) Integrated live selection, load/stage diagnostics and stop-before-dispose ownership in WPF.
- [x] (2026-09-30) All 43 tests pass; actual person fixture inspected; live 1080p Iriun switching/restart/close passed twice. CPU stage timings recorded.
- [x] (2026-09-30) Updated README, architecture, roadmap, MODEL.md and PERFORMANCE.md; final Release build has zero warnings/errors, locked restore passes.

## Surprises & Discoveries


The existing worker owns one frame at a time and already supports interchangeable processors. Its contract needs a default reset hook because model/mask history must restart when selecting an effect or opening a new session. Capture and rendering need no redesign. The repository has no Git history, so no commits can be made to an existing branch.

## Decision Log


Decision: use OpenCV Zoo PP-HumanSeg FP32 ONNX, pinned repository revision `47534e27c9851bb1128ccc0102f1145e27f23f98`. Rationale: small established person-segmentation network, explicit Apache-2.0 license and documented RGB normalization. Input is float32 NCHW (batch, channels, height, width), 1×3×192×192, RGB normalized by `(byte/255 - 0.5)/0.5`. Output is two per-pixel classes, background then person; validate actual shape/probabilities. Date/author: 2026-09-30, Codex.

Decision: a dedicated AI project references Core and the pinned CPU ONNX Runtime package. The replaceable model adapter owns its session and reusable input/output buffers. Model assets are downloaded by a developer setup script, checked against the published LFS SHA-256 and size, and copied into build output. The application itself performs no network request. Date/author: 2026-09-30, Codex.

Decision: initialize lazily on the processing worker, reuse tensors, reset temporal history on activation/session/format change or a long frame gap, and cancel in-flight inference through RunOptions.Terminate. Rationale: initial native loading and inference must not freeze WPF; stop must join work before disposing sessions/pinned buffers. Date/author: 2026-09-30, Codex.

Decision: compose the refined person probability over a fixed RGB(32,32,32) background and preserve opaque BGRA output. Rationale: visibly prove removal using the existing renderer; transparency export, background selection and GPU composition are out of scope. Date/author: 2026-09-30, Codex.

## Outcomes & Retrospective


The working vertical slice is complete. Real PP-HumanSeg inference preserved the person in a public image fixture and removed the surrounding stadium/field. All 43 tests pass (38 Core/AI, 5 Windows). Live AI selection, return to Original, reselection, stop/restart and close passed on the available Iriun source. The initial static-image CPU diagnostic measured 37.00 ms/frame (27.03 headless FPS), 9.74 ms inference and 25.17 ms composition. Live AI ran at the source delivery rate of about 14 FPS. These results do not meet 1080p/30 and identify CPU composition as the Milestone 4 target. Physical-camera/Windows 11 and broad motion/hair quality checks remain unverified.

## Context and Orientation


`src/Veylo.Core/FrameProcessingPipeline.cs` owns a background worker and one-slot input/output buffers that replace stale frames. `IVideoProcessor.Process` borrows exclusive mutable packed BGRA bytes from `VideoFrame`. `CameraSession` serializes camera lifecycle and keeps processor selection atomic. `src/Veylo.App/MainViewModel.cs` currently exposes three static processors; `App.xaml.cs` composes dependencies and the window asynchronously closes the session before disposing services. Tests live in Core and Windows test projects. The available live source in prior runs was Iriun Webcam on Windows 10.

## Plan of Work


First add `scripts/Setup-Model.ps1`, the model license/provenance, and `Veylo.AI`. Pin the artifact hash `552d8a984054e59b5d773d24b9b12022b22046ceb2bbc4c9aaeaceb36a9ddf24` and 6,163,938-byte length; reject mismatches before native parsing. Read the verified bytes into the runtime so a file replacement after verification cannot substitute another graph.

Implement `IBackgroundRemovalModel` returning a normalized foreground mask into caller-owned memory and separate preprocessing/inference timings. `PpHumanSegModel` validates shape/type, bilinearly resizes BGRA to RGB NCHW, reuses OrtValue buffers and observes cancellation. `BackgroundRemovalProcessor` smooths and refines the low-resolution mask, bilinearly upsamples alpha and composites into the borrowed frame. Preserve all frame ownership rules. Keep existing Original/Flip/Grayscale behavior.

Add a default `Reset()` to the processor interface and invoke it on the worker before the first frame after processor selection. The AI processor resets mask history on dimensions/gaps as well. A diagnostics interface reports interval stage means without adding a per-frame diagnostic object. The view model takes an optional processor catalog so existing tests/construction still work; the app adds the AI processor through dependency injection. Dispose model resources only after session stop has joined inference.

Add deterministic resize/channel, mask range, alpha blending, smoothing/reset and failure tests plus actual ONNX inference with the verified artifact. Validate a public person image separately without redistributing it in source control. Extend diagnostics/smoke tooling to select AI and collect real stage times; distinguish a software camera or image fixture from physical/live human quality assessment.

## Concrete Steps


Work from `D:\Side Projects\CodexTesting\Video_backgroundremover`:

    powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Setup-Model.ps1
    dotnet sln Veylo.sln add src/Veylo.AI/Veylo.AI.csproj
    dotnet restore Veylo.sln
    dotnet build Veylo.sln -c Release --no-restore
    dotnet test Veylo.sln -c Release --no-build --no-restore --logger trx

Run the app and select AI Background Removal. Expect a loading status on first use, then people over dark background and visible CPU inference timing. Test stop/restart and changing back to Original. Network restore/download and interactive app execution require the appropriate sandbox permission; do not disable validation to bypass a failure.

## Validation and Acceptance


Existing tests stay green. Known-pixel tests prove RGB normalization and resizing, mask blending and reset semantics without relying on subjective model output. Actual inference must produce finite, bounded probabilities with correct dimensions. A person fixture should contain a meaningful foreground region and changed background pixels; inspect the resulting mask/composite visually. Record model load, preprocessing, inference, refinement, composition and end-to-end times, rates and drops without hiding slow CPU performance. Missing or corrupt assets must give an actionable error while ordinary camera preview stays usable.

## Idempotence and Recovery


Setup returns immediately for an already verified model; otherwise it downloads to a temporary file and replaces the destination only after verification. Do not delete user media. The model file is an ignored reproducible asset; its license/provenance are retained. A processor failure stops the current session; choose Original and restart. Stop/join processing before disposing pinned buffers/native sessions. No changes to device drivers, system camera settings or external services are needed.

## Artifacts and Notes


Record final measurements in `docs/PERFORMANCE.md` and model details in `docs/MODEL.md`. Keep image fixtures/results under ignored `.local` unless redistribution rights and a concrete test need justify committing them.

## Interfaces and Dependencies


`IBackgroundRemovalModel` belongs in the AI assembly, exposes mask dimensions, lazy initialization, `Predict(VideoFrame, Span<float>, CancellationToken)` returning preprocessing/inference timing, reset and disposal. `BackgroundRemovalProcessor` implements Core `IVideoProcessor` and optional diagnostics. Use Microsoft.ML.OnnxRuntime CPU 1.30.0, verified by restore and real inference, with two intra-op threads as a conservative baseline. No OpenCV/Python runtime, model training, GPU provider or additional video sink is needed.

Revision note: initial plan captures the incremental AI integration, pinned model contract, validation and scope boundaries.

Revision note (2026-09-30): completed implementation and validation. Added a small explicit-image diagnostic to inspect foreground masks and distinguish headless throughput from live WPF measurements. Preprocessing recomputes its small 192x192 coordinate map; full-resolution composition caches horizontal indices/weights. Optional Core diagnostics return an interval summary string rather than expanding PipelineMetrics. These keep the integration small without changing capture/render ownership.
