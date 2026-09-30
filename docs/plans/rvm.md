# Add selectable RVM MobileNetV3 video matting

This living ExecPlan follows `.agents/PLANS.MD`.

## Purpose / Big Picture


The Processing picker will offer RVM MobileNetV3 alongside the existing PP-HumanSeg effect. RVM uses memory from previous frames and predicts foreground color plus continuous transparency, allowing softer boundaries. Existing capture, queues and WPF rendering remain intact. This adds a CPU baseline, not the GPU optimization milestone.

## Progress


- [x] (2026-09-30) Inspected current AI contracts and official RVM ONNX conventions; user authorized adding the model.
- [x] (2026-09-30) Pinned official v1.0.0 bytes/hash and GPL-3.0 license; setup verifies existing and downloaded files.
- [x] (2026-09-30) Implemented worker-owned recurrent adapter, continuous alpha/predicted-foreground composition and selectable RVM processor.
- [x] (2026-09-30) All 52 tests passed, including both actual models, recurrent reset after gaps/formats/cancellation and deterministic soft-alpha composition.
- [x] (2026-09-30) Inspected actual alpha/composite, measured static-image and live CPU paths, passed RVM/PP switching/restart/close, and updated model/performance/user documentation.

## Context and Orientation


`src/Veylo.Core/FrameProcessingPipeline.cs` serially invokes an IVideoProcessor on one worker, with capacity-one input and output buffers. It calls Reset before first activation and when selecting another processor. `src/Veylo.AI/BackgroundRemovalProcessor.cs` implements PP-HumanSeg-specific thresholding and temporal smoothing. Its mask-only model interface cannot represent predicted foreground RGB without extension. `App.xaml.cs` registers processors with dependency injection and stops the camera worker before disposing them. Existing AI diagnostics and UI smoke scripts are available.

## Decision Log


Decision (2026-09-30): add a separate RvmModel and RvmProcessor using the existing IVideoProcessor boundary; retain the PP-HumanSeg code and picker label. Rationale: RVM predicts RGB and alpha with recurrent state, so forcing it through segmentation smoothing would degrade matting. No speculative common model abstraction is needed.

Decision (2026-09-30): use official v1.0.0 FP32 ONNX with the existing CPU runtime and two intra-op threads. Bound input to a 512-pixel longest side, preserve aspect ratio, and use downsample_ratio=1. Rationale: establish a bounded CPU baseline; expose inference dimensions in diagnostics and document that full-resolution detail is not retained. Output preview stays at camera resolution by bilinear composition. Performance and quality must be measured rather than assumed.

Decision (2026-09-30): preserve four native recurrent outputs as the next frame's inputs; dispose the previous output collection only after the subsequent synchronous run completes. Native runtime allocations use its arena; managed input tensors are reused. Reset disposes retained outputs on activation, source dimensions change, backwards timestamps or gaps above 500 ms. Abort/error clears recurrence. Foreground and alpha are borrowed only until next prediction/reset/disposal.

## Surprises & Discoveries


Official release metadata reports 14,975,696 bytes but has no published SHA-256 digest. Pin the locally measured SHA-256 from the official HTTPS release and explicitly distinguish it from a publisher-signed digest. The repository license is GPL-3.0; retain it separately from the existing Apache-2.0 model license.

## Plan of Work


First add `scripts/Setup-RvmModel.ps1`, the pinned hash/size and copied model/license assets in Veylo.AI.csproj. Then implement RvmModel with RGB [0,1] preprocessing, validated named float tensors, reusable src/downsample/zero-state inputs and sequential recurrent outputs. RvmProcessor composes predicted foreground times continuous alpha over RGB32, without PP-HumanSeg smoothing or thresholding, and supplies stage diagnostics. Add it to App's singleton catalog; DI disposes the processor after session join.

Extend the explicit image diagnostic with an optional rvm argument and the live smoke script with -Rvm. Add real model tests for finite bounded output, deterministic first-frame reproduction after reset, format changes, cancellation/reuse, missing/corrupt assets, and composition preserving soft alpha/predicted foreground. Build and run before writing conclusions.

## Concrete Steps


From `D:\Side Projects\CodexTesting\Video_backgroundremover` run:

    powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Setup-RvmModel.ps1
    dotnet build Veylo.sln -c Release --no-restore
    dotnet test Veylo.sln -c Release --no-build --no-restore
    dotnet run --project tools/Veylo.AiDiagnostic -c Release --no-build -- .local/messi5.jpg .local/rvm-diagnostic rvm
    powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Smoke-Test.ps1 -Capture -Rvm -DurationSeconds 5 -ModeWidth 1920 -ModeHeight 1080

## Validation and Acceptance


The new picker item must produce actual person matting, switch back to existing processors without camera restarts, resume fresh state after restart and close cleanly. Existing tests remain green. Real model outputs must have matching alpha/RGB dimensions and probabilities in range. A public person fixture must preserve a meaningful foreground region; inspect mask/composite. Record actual CPU inference/composition times, drops and live rates, distinguishing source delivery from model throughput. Do not claim 30 FPS or hair-quality improvements without evidence.

## Idempotence and Recovery


Setup checks existing bytes and otherwise downloads to a unique temporary file, verifies before replacing, and removes only its own temporary file. Runtime verifies the same bytes before native parsing. Missing/bad model stops only the selected processing session with setup instructions; Original/PP-HumanSeg remain selectable. Do not dispose recurrent tensors or sessions until worker completion. No application network access or camera image persistence is added.

## Interfaces and Dependencies


Use existing Microsoft.ML.OnnxRuntime 1.30.0. RVM inputs are src (1x3xHxW RGB floats), r1i through r4i (initial zero 1x1x1x1 floats) and downsample_ratio (one float). Outputs are fgr (1x3xHxW), pha (1x1xHxW), r1o through r4o. RvmModel owns native resources and exposes borrowed foreground/alpha spans after Predict. RvmProcessor owns the model, implements reset/cancellation/diagnostics and performs CPU composition.

## Artifacts and Notes


Model provenance, constraints and commands belong in docs/MODEL.md. Local fixture outputs go under ignored .local/rvm-diagnostic. Stage timings and live results belong in docs/PERFORMANCE.md.

## Outcomes & Retrospective


The requested selectable model is working. RVM and PP-HumanSeg coexist without capture/render changes. All 52 tests pass. The person fixture produced 14.6% foreground coverage and retained the main person, with edge softness and small background remnants visible. CPU throughput measured 5.33 headless FPS at 1080p preview/512x288 inference, with 141.77 ms inference and 41.24 ms composition. Live RVM preview measured 4.48–5.16 FPS, with bounded stale-frame drops and roughly 255–262 ms callback-to-preview delay. Model switching, stop/restart and close passed with no logged errors. This is functional model integration, not achievement of 30 FPS; GPU inference and composition remain future work.

Revision note: initial plan records requested selectable recurrent matting and preserves the existing pipeline and model.

Revision note (2026-09-30): completed measured integration. Composition blends predicted foreground with continuous alpha before upsampling, which avoids transparent-color bleeding and is covered by a deterministic test. Actual CPU performance is below the live target and documented rather than hidden. No GPU changes were introduced.
