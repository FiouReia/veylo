# Virtual-camera output

The displayed input name is **Veylo Camera**. Rerun `scripts/Setup-VirtualCamera.ps1` to update an earlier Veylo-managed registration, then restart consumer apps to refresh cached device names. The underlying OBS component, CLSID and shared-memory protocol are unchanged. A separate existing OBS installation is preserved and may still display its original name.

Milestone 6 exposes processed Veylo frames as **Veylo Camera** to compatible 64-bit desktop applications. It uses the official OBS user-mode DirectShow component and a Veylo publisher; OBS Studio does not need to run. It is not a branded native Windows 11 camera or a kernel driver.

## Setup and use

From the repository root, run:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Setup-VirtualCamera.ps1
dotnet build Veylo.sln -c Release --no-restore
dotnet run --project src/Veylo.App -c Release --no-build
```

Select your physical/software input camera, start capture, and select the desired processing/background. Click **Start virtual camera**, then open or refresh the consumer and select **Veylo Camera**. Start publishing before the consumer negotiates its format. Output is fixed at 1280×720 with a bilinear center crop; the provider offers NV12/I420/YUY2 and nominal 30 FPS. When input or inference is slower, the consumer repeats frames. The UI reports **new FPS**, not duplicated consumer frames.

**Stop virtual camera** leaves preview running. Stopping capture also stops output; output must be explicitly started again after capture restart. Closing Veylo releases the writer. Select a different input camera from the OBS output to avoid feedback. Only one publisher can use Veylo Camera at a time; stop OBS's virtual output or another Veylo instance before starting this one. An existing mapping is never overwritten. If a consumer still holds an old stopped mapping, wait briefly or close/reopen that consumer before retrying.

Setup downloads and verifies the official OBS 32.2.2 x64 archive, extracts only the signed camera DLL and license, and installs them under `%LOCALAPPDATA%\Veylo\VirtualCamera`. It registers the component only for the current user's 64-bit desktop applications under `HKCU\Software\Classes`. It changes no drivers, system-wide registration, Windows camera privacy setting or FrameServer configuration. An existing OBS registration pointing elsewhere is preserved. An existing installed OBS provider may have a different version; only the pinned component was tested here.

To remove only Veylo's registration:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Setup-VirtualCamera.ps1 -Uninstall
```

Uninstall checks the ownership marker and DLL path before deleting its two exact registry subtrees. It retains the DLL/license files so already-open consumers can finish safely. `-DownloadOnly` verifies/extracts assets without registering. No binary is committed to Git.

## Why this implementation

Microsoft's [MFCreateVirtualCamera documentation](https://learn.microsoft.com/en-us/windows/win32/api/mfvirtualcamera/nf-mfvirtualcamera-mfcreatevirtualcamera) requires Windows build 22000 or later. The [Microsoft sample](https://github.com/microsoft/Windows-Camera/tree/master/Samples/VirtualCamera) also requires a registered media-source component. This development machine is Windows 10 build 19045, so that native path cannot be executed here.

The implemented compatibility adapter uses OBS's existing user-mode camera, allowing a real end-to-end vertical slice on this host. DirectShow is a legacy API; a native Windows 11 media-source adapter remains future work, rather than an untested implementation reported as complete. Registration follows Microsoft's [DirectShow registry layout](https://learn.microsoft.com/en-us/windows/win32/directshow/layout-of-the-registry-keys). Only capture-device enumeration is registered; no automatic filter merit selection is needed.

## Processing, ownership and failure boundaries

The processing worker snapshots and completes the selected processor, then `VideoOutput.Publish` copies the processed BGRA bytes before the original is transferred to preview. Output owns one waiting copy and one in-flight copy, plus a transient copy during publication. Replaced frames are disposed. A dedicated worker creates the sink, converts/writes frames and disposes it. Preview does not wait for conversion, a consumer, a subprocess, or browser rendering. The bounded copy itself runs on the processing worker; it is included in callback-to-preview latency but outside the reported processor-call time.

Output errors, including initialization, writes and disposal, are recorded separately. The failed output stops accepting frames. The UI reports/logs the failure while capture and preview continue, and allows a retry. Stop cancels and joins the output worker before releasing its signal/token. Sink writes borrow the copied frame and cannot retain it. A slow sink replaces its waiting frame instead of accumulating delay.

The Windows sink converts top-down BGRA to limited-range BT.601 NV12, averages 2×2 chroma samples, and publishes into the `OBSVirtualCamVideo` named memory mapping. There are three protocol slots. Header offsets and alignment follow the pinned [OBS queue implementation](https://github.com/obsproject/obs-studio/blob/32.2.2/shared/obs-shared-memory-queue/shared-memory-queue.c). The complete slot is copied before its read index and Ready state are published. Timestamp metadata uses monotonic nanoseconds; the provider assigns consumer delivery timestamps at its 100-nanosecond frame interval. Stop marks the map Stopping before closing handles. This is a CPU-copy pipeline, not shared GPU textures.

The mapping is local to the Windows session with default user access. Veylo saves processed photos/videos only when you use its capture commands; it does not send frames to a network service. Once output is enabled, local camera consumers can read processed frames; those applications control any subsequent recording or transmission.

## Provenance and license

Pinned archive: [OBS Studio 32.2.2 Windows x64](https://github.com/obsproject/obs-studio/releases/tag/32.2.2), 187851583 bytes, SHA256 `4d6e40e3ab155f56b30de517380566a206d74b63cdf5ad49aa596924768f97e1`. The extracted `obs-virtualcam-module64.dll` has a valid OBS Project signature. Source is the same release's `plugins/win-dshow/virtualcam-module` plus its shared queue, scaling and DirectShow support dependencies. The CLSID is `{A3FCE0F5-3493-419F-958A-ABA1250EC20B}`.

OBS is GPL-2.0-or-later; its supplied [license](OBS.LICENSE.txt) is retained. This repository downloads the upstream binary instead of committing or silently relicensing it. A distributed binary bundle must include the required license and corresponding source materials for its third-party components. RVM and FFmpeg retain their separate licenses.

## Verification

Build/test with the README commands. Unit tests cover independent ownership, slow-sink dropping, cancellation, late publication, initialization/write/disposal failure, recovery, NV12 colors, dimensions and shared-memory publication/exclusive writer behavior.

The standalone diagnostic publishes only an alternating synthetic red/blue pattern:

```powershell
dotnet run --project tools/Veylo.VirtualCameraDiagnostic -c Release --no-build -- 30
dotnet run --project tools/Veylo.VirtualCameraDiagnostic -c Release --no-build -- --verify
```

`--verify` requires the optional FFmpeg setup and installed Chrome. It receives the real camera through FFmpeg DirectShow, then through browser `getUserMedia`, checking both colors. It uses an isolated local Chrome profile under `.local`, a local HTML page and automatic permission acceptance; it does **not** use a fake camera device. The browser may briefly open the default camera to obtain device-label permission, immediately stops that stream, and then selects Veylo Camera explicitly. It saves no images. Only its own isolated browser process tree is terminated after the check.

Live validation:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Smoke-Test.ps1 -Capture -VirtualCamera -DurationSeconds 5 -ModeWidth 1920 -ModeHeight 1080
```

This checks a busy publisher failure without losing preview, retries, switches both AI models, receives the live output through FFmpeg, stops/restarts output, stops/restarts capture and closes with output active. See [measurements](PERFORMANCE.md) for actual results.

Verified locally: FFmpeg DirectShow and Chrome getUserMedia at 1280×720; Veylo/Iriun live output lifecycle. Not verified: OBS as a receiver, Teams, Zoom, Discord, 32-bit or elevated consumers, UWP/Media-Foundation-only consumers, physical cameras, Windows 11 and multi-user sessions. This per-user 64-bit compatibility registration is not advertised as universal camera compatibility.
