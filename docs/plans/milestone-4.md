# Measure and accelerate inference and composition

This living ExecPlan follows `.agents/PLANS.MD`.

## Purpose / Big Picture


Milestone 4 should make live background removal faster on the available GPU while preserving working CPU choices, model quality, bounded queues and clean shutdown. The user authorized GPU optimization after the two-model CPU baseline. Success means measured improvement on identical model/input/output dimensions, actual evidence of GPU node execution, and documented remaining costs rather than assuming that enabling a provider is enough.

## Progress


- [x] (2026-09-30) Reviewed GPU skill, model ownership, baseline metrics and hardware: NVIDIA Quadro RTX 4000, driver 32.0.15.9671, Intel i3-10100F.
- [x] (2026-09-30) Added DirectML 1.24.4, explicit 1.15.4 redistributable packaging, Automatic/CPU choices, logged fallback and executed-node traces.
- [x] (2026-09-30) Benchmarked matching CPU/DirectML inputs; retained RVM states on GPU; improved composition with cached row interpolation and SIMD packing.
- [x] (2026-09-30) All 57 tests pass, plus 11 scalar-fallback pixel checks; actual CPU/GPU comparisons and live switching/restart/close passed.
- [x] (2026-09-30) Recorded benchmarks, limits, architecture and user instructions. Release build is clean; local publish includes the verified DirectML DLL.

## Context and Orientation


Core's FrameProcessingPipeline serializes processors on a worker and keeps only one waiting input/output. AI contains PP-HumanSeg (192x192 inference, full-resolution CPU blend) and RVM (512-pixel longest side, recurrent foreground/alpha outputs, CPU composition). The existing CPU package is Microsoft.ML.OnnxRuntime 1.30.0. App registers model processors in its picker and closes the worker before disposing sessions. The file diagnostic runs a public person fixture and reports 100 warmed-up 1080p frames. Existing 52 tests cover pixels, inference, recurrent resets and lifecycle.

CPU evidence: PP-HumanSeg roughly 37 ms/frame, with 25 ms composition; RVM roughly 188 ms/frame, with 142 ms inference and 41 ms composition. The available camera is Iriun on Windows 10; it is not evidence of physical-camera or Windows 11 acceptance.

## Decision Log


Decision (2026-09-30): investigate ONNX Runtime DirectML 1.24.4, the current published DirectML NuGet version, replacing the mutually exclusive CPU native package. The DirectML package includes CPU support; benchmark CPU again on that same runtime to avoid attributing version differences to GPU acceleration. DirectML requires sequential session execution and disabled memory patterns. It supports this Windows 10/DX12 machine without a separate CUDA installation. Current official docs note sustained engineering and newer WinML direction; retain a small provider boundary for future migration.

Decision (2026-09-30): first accelerate inference behind existing frame/model contracts. Keep CPU baseline choices and explicit diagnostics; use runtime profiling to count executed nodes by provider. Do not claim zero-copy or GPU-resident capture/preview while BGRA CPU buffers and WPF WriteableBitmap remain in use. GPU composition/interop will be evaluated against transfer/synchronization cost after measuring DirectML inference, rather than introduced speculatively.

Decision (2026-09-30): retain RVM recurrent outputs in DML memory using OrtIoBinding, while returning foreground/alpha to CPU. Rebind CPU source every frame and synchronize before span access. Actual allocation inspection confirmed Cpu, Cpu, DML, DML, DML, DML. Reset clears bindings before disposing outputs.

Decision (2026-09-30): optimize CPU composition with cached horizontal rows, Vector4 and SSE2 packing; retain a scalar fallback. This reduced RVM composition from about 41 ms historically to 7–8 ms. Defer a standalone GPU compositor: the current capture/WriteableBitmap contract would still require CPU round trips, and RVM inference remains the larger measured cost. No separate GPU transfer-cost benchmark or GPU compositor implementation is claimed.

## Surprises & Discoveries


The GPU is a Quadro RTX 4000, not an integrated adapter. WMI enumeration required sandbox escalation. The DirectML package release line is 1.24.4 while the previous CPU package is 1.30.0, so the native/managed packages must be changed together. No driver or system settings changes are needed.

The first DirectML session failed with 0x887A0004 because the transitive NuGet build assets did not copy DirectML.dll into consuming projects; Windows loaded its old system DLL. Explicit x64 content fixed this. Publish SHA-256 matched the packaged DLL. ProfileOutputPathPrefix must be assigned before EnableProfiling because enabling profiling captures the prefix immediately.

RVM ONNX reuses symbolic height/width names for differently sized source and state tensors, so blindly overriding those names for static specialization would be incorrect. Its measured trace includes 251 DML and nine CPU Slice/Concat events per inference. Full graph specialization remains future work.

Live RVM DirectML processing (about 31 ms) was faster than the unpaced static-image diagnostic (66.58 ms). Workload/session history and desktop GPU scheduling differ; the cause is not isolated. Both are reported, and neither is presented as end-to-end 30 FPS on a source delivering about 14 FPS.

## Plan of Work


Add a small execution-settings/session factory in Veylo.AI and use it from both model adapters. Support explicit CPU, DirectML and automatic initialization fallback with visible reason. Enable profiling only for diagnostic runs; production must not write frame contents or per-frame traces. Update picker registration to provide accelerated and CPU choices. Extend the image diagnostic to select provider, save profile summaries and record matching input/output measurements. Test CPU/DirectML output tolerances with the actual graphs. Review stage measurements and implement the smallest coherent composition improvement preserving pixels; document why GPU texture interop is selected or deferred based on data.

## Concrete Steps


Work from `D:\Side Projects\CodexTesting\Video_backgroundremover`. Restore the changed runtime package, build Release, then run all existing tests. Run the file diagnostic with the same `.local/messi5.jpg`, 1080p output and model input dimensions on CPU and DirectML in separate runs. Keep raw results/profiles in `.local`. Run the interactive smoke test to switch accelerated/CPU processors and stop/restart/close while processing. Commands and exact outcomes will be recorded as the diagnostic options are finalized.

    dotnet restore Veylo.sln --locked-mode
    dotnet build Veylo.sln -c Release --no-restore
    dotnet test Veylo.sln -c Release --no-build --no-restore --logger trx
    dotnet run --project tools/Veylo.AiDiagnostic -c Release --no-build -- .local/messi5.jpg .local/m4-rvm-cpu rvm cpu
    dotnet run --project tools/Veylo.AiDiagnostic -c Release --no-build -- .local/messi5.jpg .local/m4-rvm-dml rvm directml
    dotnet run --project tools/Veylo.AiDiagnostic -c Release --no-build -- .local/messi5.jpg .local/m4-rvm-final-profile rvm directml profile
    powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Smoke-Test.ps1 -Capture -Acceleration -DurationSeconds 5 -ModeWidth 1920 -ModeHeight 1080

Repeat the diagnostic with pphumanseg instead of rvm for the second model. Profiling uses five measured frames; normal runs use 100 after five warmups. Throughput comparisons must use unprofiled sequential runs.

## Validation and Acceptance


The actual profile must show DmlExecutionProvider execution, with any CPU nodes counted and reported. Inference timing must represent synchronous completed output availability, including transfers, not asynchronous submission only. CPU and GPU outputs must match within documented floating-point tolerances on known inputs, including recurrent frames. Existing tests stay green. Missing GPU/initialization failures have a working visible CPU fallback; device loss stops the session and allows explicit CPU restart. Queues remain bounded. Compare load/warmup/frame times, stage means, allocation scope, live FPS/drops/latency and hardware identity. Record unavailable GPU utilization/timestamp metrics as unavailable.

## Idempotence and Recovery


Keep existing verified model assets and licenses. Package restore/build can be repeated; update lock files. No driver installation, registry modification or system graphics configuration is authorized or necessary. Keep tests/diagnostics separate from user camera frames. Stop/join before disposing native sessions. Explicit CPU choices must remain usable when GPU initialization or execution fails.

## Interfaces and Dependencies


Use Microsoft.ML.OnnxRuntime.DirectML 1.24.4 with its matching managed package. Configure AppendExecutionProvider_DML(adapter 0), EnableMemoryPattern=false and ORT_SEQUENTIAL. Model/session ownership remains worker-confined. Optional profiling uses ONNX Runtime's session profiling API and writes only timing/operator metadata. App chooses provider settings at model construction; diagnostics can force CPU or DirectML for comparable runs.

## Artifacts and Notes


Record the final evidence in docs/PERFORMANCE.md, provider behavior in docs/MODEL.md and architecture changes in docs/ARCHITECTURE.md. Preserve the previous milestone measurements as historical baselines, clearly separated from the new runtime comparison.

## Outcomes & Retrospective


Milestone 4 is complete as a measured acceleration slice. The same-runtime static comparison improved PP-HumanSeg from 26.89 to 18.73 ms and RVM from 159.52 to 66.58 ms. Profiles proved GPU execution: PP-HumanSeg 12 DML events; RVM 4,518 DML and 162 CPU events in the final validation trace. Maximum observed CPU/GPU output difference was about .0000153. All 57 tests passed and the selected 11 pixel checks passed with hardware intrinsics disabled. Live RVM improved from 5.9 CPU preview FPS to 14.42 GPU preview FPS at the available source's rate; switching, restart and close passed without logged errors. The 30-FPS delivery goal, full GPU texture path, physical-camera/Windows 11 and forced device-loss validation remain unproven. Details and raw artifact locations are in docs/GPU.md and docs/PERFORMANCE.md.

Revision note: initial plan targets measured inference/composition costs, actual GPU execution evidence, CPU recovery and bounded ownership.

Revision note (2026-09-30): completed runtime integration, redistributable repair, GPU state binding, SIMD composition, equivalent-output/provider validation and live measurements; documented remaining CPU transfers and the static/live timing discrepancy.
