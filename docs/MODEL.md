# Milestone 3: pretrained person segmentation

## Current acceleration behavior (Milestone 4)

The normal PP-HumanSeg and RVM picker entries now try DirectML on adapter 0. Entries ending in **(CPU)** explicitly use CPU. If DirectML initialization fails, the normal entry falls back to CPU, displays that status and logs the reason. An execution/device failure stops the session; select a CPU entry and restart. Model artifacts, input dimensions and normalization are unchanged.

The runtime is now **Microsoft.ML.OnnxRuntime.DirectML 1.24.4** with the matching managed package and **DirectML 1.15.4** redistributable. CPU remains included in that runtime. RVM binds its four recurrent states to GPU memory and synchronizes CPU foreground/alpha output before composition. Composition uses cached rows/SIMD on CPU. The model-specific CPU descriptions and initial figures below document the original integration; current behavior and measurements are in [GPU.md](GPU.md) and [PERFORMANCE.md](PERFORMANCE.md).

## Selectable RVM MobileNetV3

The Processing picker also offers **RVM MobileNetV3**. The original **AI background removal** entry remains PP-HumanSeg. RVM predicts continuous alpha and foreground RGB, then composites them over the same dark background. It does not use PP-HumanSeg's thresholding or exponential mask smoothing. Four recurrent tensors retain temporal memory between processed frames. Session/selection changes, source dimensions changes, backwards timestamps, gaps above 500 ms and inference errors/cancellation clear that state.

Run the additional setup before building:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Setup-RvmModel.ps1
dotnet build Veylo.sln -c Release --no-restore
```

The asset is `rvm_mobilenetv3_fp32.onnx`, official release **v1.0.0**, 14,975,696 bytes, SHA-256 `88d4531297118f595bf2fd60f6f566aec2e559393802d1f436c380f0cbbd2828`. This hash was measured from the official HTTPS release download; upstream release metadata provided no digest. Setup and runtime both verify the pinned bytes before use. Repeating setup verifies the existing file. The application performs no downloads. Missing/corrupt RVM assets give instructions to run its setup script, rebuild and relaunch; other processors remain usable.

Provenance: [official release](https://github.com/PeterL1n/RobustVideoMatting/releases/tag/v1.0.0), [ONNX contract](https://github.com/PeterL1n/RobustVideoMatting/blob/53d74c6826735f01f4406b5ca9075eee27bec094/documentation/inference.md), [GPL-3.0 license](https://github.com/PeterL1n/RobustVideoMatting/blob/53d74c6826735f01f4406b5ca9075eee27bec094/LICENSE). The license is retained in `models/RVM.LICENSE.txt` and copied with the model. It is distinct from PP-HumanSeg's Apache-2.0 license; this integration does not establish permission for a proprietary distribution under different terms.

RVM uses the existing ONNX Runtime 1.30.0 CPU provider with two intra-op threads. Input is RGB float32 `[1,3,H,W]` normalized to `[0,1]`, four initial zero recurrent tensors `[1,1,1,1]`, and float32 `downsample_ratio=[1]`. Outputs are foreground `[1,3,H,W]`, alpha `[1,1,H,W]` and four new recurrent tensors. Named tensor ranks/types and actual foreground/alpha dimensions/ranges are validated. Input buffers are reused; native output tensors remain alive until the following inference completes, then are disposed. This bounds retained frame history; native allocation is managed by the runtime's arena and is not allocation-free.

For this CPU baseline, input is resized to at most 512 pixels on its longest side, preserving aspect ratio for normal camera formats; each dimension has a 32-pixel minimum for tiny/extreme inputs. A 1080p camera therefore uses 512×288 inference. Predicted foreground is multiplied by alpha and blended at model resolution before bilinear upsampling, avoiding transparent-color bleeding. Preview dimensions remain the camera dimensions, but foreground detail is limited by model input resolution. No full-resolution RVM refinement or GPU provider is claimed.

Validation commands:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Smoke-Test.ps1 -Capture -Rvm -DurationSeconds 5 -ModeWidth 1920 -ModeHeight 1080
dotnet run --project tools/Veylo.AiDiagnostic -c Release -- <person-image-path> .local/rvm-diagnostic rvm
```

The live test selects Original → RVM → PP-HumanSeg → RVM, restarts capture with RVM selected, and checks fresh preview frames and clean close. The diagnostic saves the supplied image's alpha/composite and measures 100 warmed-up frames. RVM's measured CPU throughput was approximately **5.3 FPS**, significantly slower than PP-HumanSeg here; see [performance evidence](PERFORMANCE.md). Fine-edge quality, motion and lighting still require a broader camera evaluation.

## PP-HumanSeg

Select **AI background removal** in Processing while capture runs. The CPU processor keeps foreground people over a fixed RGB(32,32,32) background. Original, Horizontal Flip and Grayscale remain available. First use loads the model on the processing worker; inference never runs on WPF's dispatcher. This is coarse person segmentation, not fine-hair matting or transparent camera output.

## Reproducible setup

From the repository root:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Setup-Model.ps1
dotnet restore Veylo.sln --locked-mode
dotnet build Veylo.sln -c Release --no-restore
dotnet test Veylo.sln -c Release --no-build --no-restore
```

The setup script downloads a pinned artifact, verifies its length and SHA-256, and replaces the destination only after verification. Repeating it keeps an already verified file. The ignored `models/*.onnx` asset is copied into `Models/` beside application/test/diagnostic binaries and into publish output. Run setup **before building**. The retained license is copied alongside it. The application never downloads models, sends frames, or saves camera images. Without the asset, ordinary preview still works; selecting AI stops the session with setup instructions. Choose Original and restart, or run setup and rebuild/relaunch.

## Provenance and contract

| Item | Value |
| --- | --- |
| Model | OpenCV Zoo PP-HumanSeg FP32, `human_segmentation_pphumanseg_2023mar.onnx` |
| Source revision | `47534e27c9851bb1128ccc0102f1145e27f23f98` |
| Size | 6,163,938 bytes |
| SHA-256 | `552d8a984054e59b5d773d24b9b12022b22046ceb2bbc4c9aaeaceb36a9ddf24` |
| License | Apache-2.0; `models/PPHumanSeg.LICENSE.txt` |
| Runtime | Microsoft.ML.OnnxRuntime 1.30.0, CPU, two intra-op threads, sequential execution |
| Input | Float32, 1×3×192×192, RGB planes, `(byte / 255 - .5) / .5` |
| Output | Float32, 1×2×192×192; background then foreground probabilities |

Sources: [pinned model documentation](https://github.com/opencv/opencv_zoo/tree/47534e27c9851bb1128ccc0102f1145e27f23f98/models/human_segmentation_pphumanseg), [reference preprocessing](https://github.com/opencv/opencv_zoo/blob/47534e27c9851bb1128ccc0102f1145e27f23f98/models/human_segmentation_pphumanseg/pphumanseg.py), [ONNX Runtime C# API](https://onnxruntime.ai/docs/get-started/with-csharp.html). The hash matches the upstream Git LFS object. Tensor dimensions/types are checked against actual session metadata; integration tests run the verified graph and check probability bounds.

BGRA is bilinearly resized with half-pixel coordinates into reusable RGB float planes. Interpolation remains floating point rather than rounding through an intermediate byte image. The foreground mask receives an exponential blend of 80% current and 20% previous probability, then a smoothstep between .35 and .65. Bilinear upsampling supplies alpha for in-place opaque BGRA composition. History resets on first activation, processor changes observed at frame boundaries, new sessions, resolution changes and callback gaps above 500 ms. These constants establish a baseline; rapid motion, occlusion, similar foreground/background colors and thin detail need further quality testing.

`IBackgroundRemovalModel` isolates model initialization, prediction into caller-owned mask memory, dimensions, reset and disposal. `PPHumanSegModel` owns a reusable session, RunOptions and pinned tensor buffers. Runtime cancellation sets `RunOptions.Terminate`; session construction itself is synchronous native work on the worker and can only observe cancellation before/after construction. Stop joins the worker before disposal. DI owns the processor and the processor owns the model. Loading verifies bytes before passing the same bytes to native parsing.

## Repeatable checks

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Smoke-Test.ps1 -Capture -Ai -DurationSeconds 10 -ModeWidth 1920 -ModeHeight 1080
dotnet run --project tools/Veylo.AiDiagnostic -c Release -- <person-image-path> .local/ai-diagnostic
```

The smoke test switches Original → AI → Original → AI, then stops, restarts in AI, checks fresh frames and closes while capturing. It writes metrics only to `.local/smoke-result.json`.

The explicit file diagnostic writes `mask.png`, `composite.png` and `result.json` for the image supplied by the caller. It checks for foreground and background, then measures 100 warmed-up 1080p frames, including source-restoration copies. This is a static-image/headless throughput measurement, not live camera or WPF FPS. The local visual check used the [OpenCV 4.12 sample person image](https://github.com/opencv/opencv/blob/4.12.0/samples/data/messi5.jpg); neither that downloaded image nor generated outputs are distributed in the source tree. Tests marked `Category=ModelIntegration` require the verified model; use `--filter "Category!=ModelIntegration"` for an asset-free unit-test run.

See [performance evidence](PERFORMANCE.md). CPU composition is the measured bottleneck. GPU providers, GPU composition, configurable background effects and virtual camera output remain subsequent milestones.
