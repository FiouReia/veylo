# Milestone 4: measured acceleration

The usual **AI background removal** and **RVM MobileNetV3** selections now try DirectML on DXGI adapter 0. The Processing picker also offers **AI background removal (CPU)** and **RVM MobileNetV3 (CPU)**. Diagnostics show the selected provider and a visible CPU fallback if DirectML initialization is unavailable; the full failure is logged. A native inference/device failure stops the session. Select a CPU entry and restart capture; relaunch the application before retrying GPU processing. Native GPU loss has not been physically fault-injected.

## Runtime and deployment

Use Microsoft.ML.OnnxRuntime.DirectML **1.24.4**, its matching managed runtime, and Microsoft.AI.DirectML **1.15.4**. The DirectML package includes CPU execution, so the separate 1.30.0 CPU native package was removed. All comparisons below use the same new runtime. The x64 DirectML redistributable is explicitly copied through project references and publish output. An initial probe without that copy loaded the old Windows system DLL and failed with `0x887A0004`; packaging the redistributable resolved it without changing the OS or driver.

DirectML uses Direct3D 12 internally. Session options disable memory patterns and use sequential execution, as required by the provider. Adapter 0 is the default DXGI adapter, not a promise to choose the fastest GPU on every laptop. CPU remains available on machines without a suitable DX12 device. GPU setup requires no Python/CUDA installation.

Current official documentation places DirectML in sustained engineering and points newer Windows applications toward WinML. The small `InferenceSettings` boundary keeps provider configuration separate from model contracts and allows later migration. See [DirectML execution-provider requirements](https://onnxruntime.ai/docs/execution-providers/DirectML-ExecutionProvider.html).

## Ownership and transfers

Capture still copies into pooled CPU BGRA. Preprocessing produces reusable CPU RGB tensors. DirectML uploads inference inputs; PP-HumanSeg returns its mask to CPU. RVM binds foreground/alpha outputs to CPU and its four recurrent outputs to DML device memory. The next frame consumes those GPU states directly. The diagnostic inspected actual allocation names: `Cpu, Cpu, DML, DML, DML, DML`. CPU source binding is refreshed every frame because a binding may cache an upload. Output synchronization completes before any CPU span is read. A changed-source test catches stale input binding.

The single processing worker owns each session and binding. At most the previous and current output sets coexist while inference runs. Reset clears bindings before disposing retained outputs. Session disposal follows capture/worker join. Cancellation uses RunOptions.Terminate; stopping waits for native work to return rather than disposing underneath it. No per-frame tasks or additional queues were introduced.

Composition remains CPU-side. RVM now caches two horizontally resized color rows and uses Vector4/SSE2 arithmetic and saturating pixel packing, reducing repeated full-resolution interpolation. PP-HumanSeg uses SIMD pixel blending/packing. The scalar fallback is retained. Pixel tests compare the optimized result against an independent scalar reference within one byte, across odd sizes, up/downscaling and changing frames. Transparent alpha stays continuous and predicted foreground is premultiplied before resize.

Direct3D texture composition and GPU preprocessing were evaluated as architectural options, not implemented in this slice. Current WPF rendering requires CPU BGRA and a WriteableBitmap upload; adding a standalone GPU compositor would introduce another upload/readback boundary. The measured CPU improvements reduce RVM composition to about 7–8 ms, while its inference still dominates. A coherent GPU texture path across capture, inference and preview is the remaining interop work. No zero-copy or GPU-resident end-to-end pipeline is claimed.

## Reproduce measurements and provider verification

Build normally after running both model setup scripts. Use a person image with both foreground and background:

```powershell
dotnet run --project tools/Veylo.AiDiagnostic -c Release -- <person-image> .local/rvm-cpu rvm cpu
dotnet run --project tools/Veylo.AiDiagnostic -c Release -- <person-image> .local/rvm-dml rvm directml
dotnet run --project tools/Veylo.AiDiagnostic -c Release -- <person-image> .local/pp-cpu pphumanseg cpu
dotnet run --project tools/Veylo.AiDiagnostic -c Release -- <person-image> .local/pp-dml pphumanseg directml
dotnet run --project tools/Veylo.AiDiagnostic -c Release -- <person-image> .local/rvm-profile rvm directml profile
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Smoke-Test.ps1 -Capture -Acceleration -DurationSeconds 5 -ModeWidth 1920 -ModeHeight 1080
```

Run performance cases sequentially, not concurrently. Normal diagnostics measure 100 frames after five warmups. `profile` measures only five frames and enables an operator trace; its timings are not the unprofiled benchmark. DirectML diagnostics compare output against CPU, including three recurrent frames, reset, changed image/resolution and cancellation recovery for RVM. They fail if maximum error exceeds .02 or mean error exceeds .001. Actual errors were much smaller. The profile run fails if no DML node execution is recorded. Traces contain operator/shape/timing metadata, not camera pixels; they are opt-in and never enabled in the application.

## What was demonstrated

Hardware: NVIDIA Quadro RTX 4000, **8 GiB VRAM**, driver **596.71** (Windows version 32.0.15.9671), WDDM 2.7, DX12 feature level 12_1. CPU: Intel i3-10100F, eight logical processors. OS: Windows 10 Pro 19045. No power/driver settings were changed. NVIDIA reported P8 at the pre-run snapshot; active-run clocks and application-specific GPU utilization were not captured. Results depend on normal desktop load.

Unprofiled 1080p static-image measurements, same input dimensions and optimized composition:

| Model/provider | Mean frame time | Headless FPS | Prepare | Inference including transfer/sync | Composition |
| --- | ---: | ---: | ---: | ---: | ---: |
| PP-HumanSeg CPU | 26.89 ms | 37.19 | 1.06 ms | 9.65 ms | 15.10 ms |
| PP-HumanSeg DirectML | 18.73 ms | 53.40 | 1.00 ms | 2.63 ms | 13.98 ms |
| RVM CPU | 159.52 ms | 6.27 | 3.57 ms | 146.65 ms | 8.37 ms |
| RVM DirectML | 66.58 ms | 15.02 | 3.38 ms | 54.94 ms | 7.25 ms |

PP-HumanSeg mask refinement adds about .2 ms. Whole-frame time also includes restoring source pixels. These are completed synchronous calls, not asynchronous GPU submission times. Inference combines native run, synchronization/transfers and output validation; separate GPU hardware timestamps, upload/readback costs and application GPU utilization are **unavailable**, not zero.

Raw benchmark artifacts are `.local/m4-{pp,rvm}-{cpu,dml}/result.json`. Matched runtime comparisons show about **1.44× PP-HumanSeg** and **2.40× RVM** throughput gains from DirectML. Compared with historical unoptimized CPU baselines, the combined changes improve roughly 37→19 ms for PP-HumanSeg and 188→67 ms for RVM; runtime version differences mean those historical figures are not an isolated GPU comparison.

Final profile evidence: PP-HumanSeg recorded 12 DML execution events and no CPU execution events. RVM recorded 4,518 DML and 162 CPU events over the validation/profile calls; CPU operations were Slice (126) and Concat (36). These are node event counts, not time/utilization percentages. RVM's dynamic graph produces many DML dispatches, so it is not one fully fused GPU graph. Maximum observed CPU/GPU difference was approximately 0.0000153 on changed-image foreground; initial recurrent alpha differences were at most 0.0000055. GPU reset and cancellation recovery reproduced the initial alpha exactly in this fixture.

The 30-FPS goal remains unmet for RVM. PP-HumanSeg's headless processing capacity exceeds 30 FPS in this run, but actual camera/WPF throughput must be read separately from the live results in [PERFORMANCE.md](PERFORMANCE.md). Physical-camera/Windows 11, multi-GPU selection, forced device removal and long-duration memory stability remain unverified.
