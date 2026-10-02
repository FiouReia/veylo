# Reliability, installation and updates

Milestone 7 adds saved preferences, bounded camera recovery, safe startup after an unclean exit, bounded log retention, local diagnostic collection and versioned per-user installation.

## Preferences and recovery

Preferences live in `%LOCALAPPDATA%\Veylo\settings.json`. Camera identity, advertised mode, processor, background kind/color/blur, image/video paths and the reconnect checkbox are saved when changed (sampled once per second) and on close. No camera frames are saved. Background paths remain local and missing media falls back to a solid background. `VEYLO_DATA_DIRECTORY` overrides the data folder for isolated tests or portable profiles.

Capture and virtual output always start off. An exclusive `session.lock` prevents two app instances from using the same profile. A leftover marker after a crash selects Original processing on the next launch and displays a recovery notice. Clean shutdown clears the marker. An unhandled exception is logged as critical and is allowed to terminate; Veylo does not try to continue with potentially damaged native state. Malformed or unsupported settings show a defaults notice; subsequent saves replace them with current settings.

During an explicitly started session, a capture error or ten seconds without new camera frames releases capture, preview, video background and virtual output. With reconnect enabled, Veylo tries the **same device identity and exact mode** five times, waiting 2, 4, 6, 8 and 10 seconds. Another available camera is never substituted. Stop / Cancel and closing cancel pending retries. Permission errors stop retries immediately. Processing/model errors require selecting another processor and restarting manually. After successful camera recovery, virtual output still requires an explicit Start virtual camera.

The watchdog detects lack of camera frames, not poor image quality or a frozen picture still arriving as frames. Retry count and delay are bounded, but a native driver call that never returns can still delay cancellation/shutdown. Automatic recovery cannot forcibly interrupt native inference or driver code safely. Physical unplug/replug remains a manual acceptance test.

## Package and install

Build and test first, then run from the source checkout:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Package.ps1 -Version 0.7.0
```

The script uses the restored dependencies and creates `.local\packages\Veylo-0.7.0-win-x64.zip`, its SHA-256 file, and a staging directory. It refuses to overwrite an existing ZIP. The package is framework-dependent: the receiving PC needs **.NET 10 Desktop Runtime x64**. It contains locally set-up models and FFmpeg only when present before publishing; use the existing setup scripts in the source checkout before packaging for full functionality. Licenses for models and included FFmpeg accompany those assets; the docs retain OBS component provenance. This local artifact is unsigned and has not been published as a public release.

Extract the package into an empty folder and run its installer:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Install.ps1
```

It checks file hashes, installs into `%LOCALAPPDATA%\Veylo\App\0.7.0`, and creates a Start menu shortcut. No administrator access is needed. The ZIP's separately supplied hash can detect download corruption; the internal manifest does not authenticate an untrusted publisher. Obtain releases from the intended project owner. Virtual-camera registration is a separate optional action: run the installed `scripts\Setup-VirtualCamera.ps1`. The installer does not change existing camera registration.

For portable use, run `Veylo.App.exe` from the extracted package. Settings still use LocalAppData unless the environment override is set. Test installation can use `-InstallRoot 'D:\some-test-folder' -NoShortcut`.

## Update, rollback and uninstall

Updates are explicit: close Veylo, extract a newer version into an empty folder, verify the provided ZIP hash, then run its installer. Versions are installed side by side; a completed install updates the shortcut. A failed staging copy leaves the old version intact. There is no background update service, network update check, or automatic download. Release signing, public hosting and an MSI/MSIX installer are not part of this local milestone.

To roll back, launch `Veylo.App.exe` in the retained older version folder. Create a shortcut to that executable if desired. Settings schema version 1 is shared across these versions; back up `settings.json` before trying a future version with a different schema. An older build may reject newer settings and reset preferences.

To remove a version, close it and run **that version's** installed script:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Install.ps1 -Uninstall
```

Only the version folder with the matching ownership marker is removed. Its shortcut is removed only if it still targets that version. User settings and logs remain. Optional camera unregistration is separate: `scripts/Setup-VirtualCamera.ps1 -Uninstall` before removing the app, or from the source checkout. Retained `.staging-*` directories after a failed install can be inspected and removed manually; they are never activated automatically.

## Diagnostics and verification

Each log is capped at approximately 10 MiB; startup retains ten prior logs plus the current one. Inaccessible or locked old files are left alone. Collect the most recent three logs and basic OS information locally:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Collect-Diagnostics.ps1
```

The ZIP is written to `Desktop\Veylo-Diagnostics`. Nothing is uploaded. Review before sharing: exception details can contain local file paths. Settings, media and camera images are excluded.

`scripts/Smoke-Hardening.ps1` launches isolated profiles, verifies saved selections across clean launches, terminates only its own test app to simulate a crash, checks safe startup, then checks corrupt settings. `scripts/Smoke-Test.ps1 -Capture -Rvm -DurationSeconds 5` checks real capture, switching, restart and shutdown. Both support `-ExecutablePath` for an installed build. Core recovery tests simulate device disappearance, return, unavailable modes, failed starts and cancellation without camera hardware.

## Compatibility matrix

| Environment or behavior | Evidence |
| --- | --- |
| Windows 10 build 19045 x64, Iriun, Quadro RTX 4000 | Live capture, both AI models, effects and virtual output tested across milestones |
| Settings, malformed JSON, crash marker, same-profile exclusion, log retention | Automated tests; real UI restart/crash test |
| Framework-dependent package on this development PC | Installed executable: real capture and both AI models, settings/crash tests, altered-package rejection, diagnostic ZIP and uninstall passed; Start menu shortcut not exercised by workspace test |
| Reconnect same device/mode, cancellation, exhaustion, failed startup cleanup | Synthetic source tests; physical unplug not tested |
| OBS-compatible Veylo Camera, x64 FFmpeg DirectShow and Chrome | Real consumer evidence from Milestone 6 and camera-name verification |
| Windows 11 / native Windows 11 virtual-camera provider | Not tested / native provider not implemented |
| Physical USB camera disconnect/reconnect; sleep/resume | Manual verification outstanding |
| Teams, Zoom, Discord, OBS receiver; 32-bit/elevated consumers | Not verified; provider is current-user x64 desktop |
| Fresh PC without SDK; other GPU vendors; long soak | Not verified; runtime prerequisite documented |

Short local performance samples are in PERFORMANCE.md. Queue capacities remain one and recovery/settings add no per-frame disk work. This milestone does not establish 30 unique processed FPS or claim production certification across the untested matrix.

Local validation on 2026-10-02: **92 automated tests passed** (70 Core/AI, 22 Windows). Source smoke covered 1080p; installed-package smoke covered 720p and recorded exactly two capture starts and clean exit. Artifacts are `.local/milestone-7-smoke.json`, `.local/milestone-7-installed-smoke.json` and `.local/hardening-result.json`. The package contains both models, DirectML and FFmpeg with retained licenses. The installer was tested with `-NoShortcut` and a workspace-local root, preserving the real user's app settings and registration.
