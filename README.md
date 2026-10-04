# Veylo

**Your camera. Your scene.**

Veylo is a Windows desktop app for live AI background removal and video matting, with GPU acceleration and a real-time preview. It supports selectable backgrounds and OBS-compatible virtual-camera output.

Milestones 0–7 implement **camera → bounded processing → accelerated AI person segmentation/matting → blur/color/image/video composition → live preview**. Original, Horizontal Flip and Grayscale remain selectable. Processed frames can also be sent to **Veylo Camera** for compatible desktop consumers.

The UI supports camera/mode selection, live processor switching, start/stop/restart, asynchronous shutdown and structured logs. **RVM MobileNetV3** is now a second selectable AI model; **AI background removal** remains PP-HumanSeg. Metrics show capture/processing/preview FPS, dropped frames, queue depths, callback-to-preview latency and AI stage times. Veylo saves processed photos and videos only on your capture commands. It does not send frames over the network; enabled virtual output shares processed frames with local camera consumers.

## Photos and recording

Use the preview camera icon (**Ctrl+Shift+P**) to save a full-resolution PNG, or **Record / Ctrl+R** for silent MP4. **None removes the background and preserves PNG transparency**; choose **Original** to keep the camera scene. MP4 uses a dark backing for transparent areas. Folders, recording FPS and quality are in Settings. See [capture architecture, controls and limitations](docs/CAPTURE.md).

## Current status

Milestone 7 adds saved preferences, bounded camera reconnect, safe startup after a crash, diagnostic collection and versioned per-user installation. See [reliability and installation](docs/HARDENING.md). Virtual-camera output retains explicit start/stop controls and failure isolation. Both AI models, all four backgrounds, DirectML and explicit CPU choices remain available. Release builds with zero warnings/errors; 111 automated tests pass. FFmpeg and Chrome received the real virtual-camera test pattern; live capture/output switching and cleanup passed. Provider traces verify actual GPU execution and image diagnostics compare CPU/GPU output. Live switching, stop/restart and close passed on Windows 10 with an Iriun software camera; physical-camera/Windows 11 acceptance remains outstanding.

The Milestone 4 baseline on the available Quadro RTX 4000 measured **18.73 ms/frame for PP-HumanSeg** and **66.58 ms/frame for RVM** with DirectML, versus 26.89 and 159.52 ms on the same runtime's CPU path. Live RVM measured about 31 ms processing and 14.4 FPS preview, limited by the source's delivered rate. The different static/live results are reported separately; end-to-end 30 FPS is not established. See [acceleration details](docs/GPU.md), [measurements](docs/PERFORMANCE.md) and [model setup](docs/MODEL.md).

## Prerequisites

- Product target: Windows 11 x64. Development API floor: Windows 10 build 19041.
- .NET SDK 10.0.301 or a compatible newer .NET 10 feature band; see `global.json`.
- An accessible color camera and Windows camera access enabled for desktop applications.
- Internet for initial NuGet restore and verified model setup. No Python or separate ONNX Runtime installation. Video backgrounds additionally use the optional pinned FFmpeg setup script.
- A DirectX 12 GPU for DirectML acceleration. The required DirectML DLL ships with the build; initialization falls back to CPU if unavailable.

The unpackaged application is framework-dependent. Running its executable without the SDK requires .NET 10 Desktop Runtime x64.

## Build, test, and run

From the repository root in PowerShell:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Setup-Model.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Setup-RvmModel.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Setup-FFmpeg.ps1 # optional: video backgrounds and MP4 recording
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Setup-VirtualCamera.ps1 # optional: virtual output
dotnet restore Veylo.sln --locked-mode
dotnet build Veylo.sln -c Release --no-restore
dotnet test Veylo.sln -c Release --no-build --no-restore --logger trx
dotnet run --project src/Veylo.App -c Release --no-build
```

Or launch `src\Veylo.App\bin\Release\net10.0-windows10.0.19041.0\Veylo.App.exe` after building.

1. Choose a camera on the main screen and a supported resolution in **Settings → Camera**. Reading modes briefly opens and releases the device.
2. Select **Start Camera**. The preview and metrics should update.
3. Select **AI background removal** (PP-HumanSeg) or **RVM MobileNetV3** in **Settings → AI Processing**. These try DirectML; diagnostics show the actual provider or CPU fallback. Entries ending in **(CPU)** force CPU execution. First use loads the model on the background worker. You can switch processors without restarting capture.
4. Choose **None**, **Color**, **Blur**, **Image** or **Video** under Background. Only relevant controls are shown; selecting an effect enables AI processing. Apply a hex color, adjust blur strength, or choose a local file. Video loops silently at 640×360 / 15 FPS. See [background setup and limits](docs/BACKGROUNDS.md).
5. Optionally select **Start virtual camera**, then choose **Veylo Camera** in the consumer. Run `scripts/Setup-VirtualCamera.ps1` once first. Output is 1280×720 / nominal 30 FPS; repeated frames do not increase actual processing FPS. **Stop virtual camera** leaves preview running. See [setup, compatibility and uninstall](docs/VIRTUAL-CAMERA.md).
6. You can change camera or mode while live; capture briefly restarts with the new selection. Controls are disabled only during the transition. Changing camera/mode stops virtual output; start it again explicitly. **Stop / Cancel** also cancels an in-progress change. The selected processor persists on restart; temporal mask history resets. Start virtual output explicitly again if needed.
7. Close the window to release capture, output, worker and native model resources.

The default mode prefers approximately 30 FPS and 1280×720 among advertised modes; advertised FPS is not a delivery guarantee. PP-HumanSeg performs coarse person segmentation; RVM predicts a continuous alpha matte. Background effects apply only to the AI processors.

RVM preserves continuous alpha and temporal model memory. Both providers use the same maximum 512-pixel input side; the preview keeps the selected camera resolution, with detail limited by inference resolution. PP-HumanSeg remains the faster option. RVM's GPL-3.0 license is retained separately in `models/RVM.LICENSE.txt`; see [model details](docs/MODEL.md).

The virtual-camera component is already verified on Windows 10 with FFmpeg DirectShow and Chrome. It is a current-user 64-bit desktop compatibility path, named **Veylo Camera**, not a native branded Windows 11 device. OBS Studio itself need not run. Teams/Zoom/Discord and Windows 11 remain unverified.

## Desktop interface

The gear **Settings** button groups Appearance, Camera, AI Processing, Virtual Camera and Advanced diagnostics. Choose **System**, **Light** or **Dark** under Appearance; the choice is remembered. The main screen keeps the preview, input, contextual backgrounds and capture/output actions prominent. See [UI design and verification](docs/UI-REDESIGN.md).

## Diagnostics and troubleshooting

JSONL logs are in `%LOCALAPPDATA%\Veylo\Logs`. Each run is capped at approximately 10 MiB before falling back to debug output; startup retains ten prior logs plus the current run. No image contents are logged. AI stage metrics are sampled once per second and logged every five samples.

- No camera: connect one and select **Refresh**. Software cameras can also appear.
- Access denied: enable camera access for desktop apps in Windows Settings.
- Busy camera: close competing camera apps; format selection requests exclusive control.
- Unsupported mode/conversion failure: choose another mode or **Reload modes**.
- Disconnect: Veylo retries the same camera and mode up to five times; Stop / Cancel ends recovery. Virtual output stays off after recovery.
- Missing/corrupt model: run `scripts/Setup-Model.ps1` for PP-HumanSeg or `scripts/Setup-RvmModel.ps1` for RVM, rebuild and relaunch. Original preview does not require a model.
- Processor failure: the session stops with an error. Select Original and start again.
- DirectML execution/device failure: select a **(CPU)** entry and restart capture. Relaunch before retrying GPU processing. Initialization fallback is automatic and logged.

Preview FPS counts WPF bitmap submissions, not monitor scanout. Callback-to-preview time excludes sensor/source transport before the callback and display scanout. Drop counters cover application buffers and cancelled/failed frames, not driver acquisition drops.

## Repeatable validation

Run UI tests from an interactive Windows desktop after a Release build:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Smoke-Test.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Smoke-Test.ps1 -Capture -Effects -DurationSeconds 10
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Smoke-Test.ps1 -Capture -Ai -DurationSeconds 10 -ModeWidth 1920 -ModeHeight 1080
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Smoke-Test.ps1 -Capture -Rvm -DurationSeconds 5 -ModeWidth 1920 -ModeHeight 1080
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Smoke-Test.ps1 -Capture -Acceleration -DurationSeconds 5 -ModeWidth 1920 -ModeHeight 1080
```

The script launches its own app, checks responsiveness and clean close, and writes metrics to `.local/smoke-result.json`. Capture runs also check stop/restart. AI runs switch Original → AI → Original → AI and restart in AI. Omit dimensions when the source lacks 1080p.

Headless diagnostics:

```powershell
dotnet run --project tools/Veylo.Benchmarks -c Release -- --seconds 20
dotnet run --project tools/Veylo.Benchmarks -c Release -- --seconds 10 --delay-ms 60
dotnet run --project tools/Veylo.AiDiagnostic -c Release -- <person-image-path> .local/ai-diagnostic
dotnet run --project tools/Veylo.AiDiagnostic -c Release -- <person-image-path> .local/rvm-diagnostic rvm
dotnet run --project tools/Veylo.AiDiagnostic -c Release -- <person-image-path> .local/rvm-gpu rvm directml
dotnet run --project tools/Veylo.AiDiagnostic -c Release -- <person-image-path> .local/rvm-profile rvm directml profile
```

The synthetic benchmark measures the original three processors and stale-frame dropping. The AI file diagnostic explicitly saves a mask, composite and timings for the supplied image. Neither tool measures actual camera/WPF throughput. Asset-free unit tests can exclude real inference with `--filter "Category!=ModelIntegration&Category!=MediaIntegration"`.

## Design and remaining work

See [architecture](docs/ARCHITECTURE.md), [model setup/contract](docs/MODEL.md), [capture ADR](docs/adr/001-native-capture-and-cpu-preview.md), [roadmap](docs/ROADMAP.md) and [historical Milestone 1 validation](docs/VALIDATION.md).

Core owns the bounded pipeline and sessions. The Windows adapter captures; the AI adapter owns ONNX tensors/session; WPF renders. CPU BGRA copies, CPU composition and WPF upload are deliberate baseline debt. Native initialization/driver hangs can delay cooperative shutdown. A ten-second capture watchdog, bounded reconnect, settings, crash detection and versioned packaging are implemented; native hangs still require manual intervention.

**Milestone 7: production hardening** is implemented with local validation; see the [compatibility matrix and install/update instructions](docs/HARDENING.md). Further RVM graph optimization and a shared GPU texture path remain performance work; capture/preprocessing/composition/WPF are not yet an end-to-end GPU pipeline. A native Windows 11 camera adapter, recording, release signing and wider hardware/consumer validation remain future work.
