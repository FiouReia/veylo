# Implementation roadmap

The user authorized Milestone 7. This iteration adds reliability, saved settings, crash-safe startup and versioned packaging. The native Windows 11 media-source path remains future work; see VIRTUAL-CAMERA.md.

| Milestone | Scope | Exit criteria | Status |
| --- | --- | --- | --- |
| 0 | Repository review, architecture, API decisions, risks | Architecture and ADR explain ownership, scheduling, dependencies and measurements | Documented |
| 1 | Physical camera to preview | Builds/tests pass; camera selection, supported modes, start/stop/restart/close; results documented | Accepted by user; prior local evidence remains limited to Iriun software camera on Windows 10 |
| 2 | Frame processing | Background worker; bounded input/output; live Original/Flip/Grayscale selection; timing, lifecycle tests and 1080p diagnostics | Complete in available environment: 30 tests; live 1080p Iriun switching/restart/close; synthetic approximately 30 FPS; physical-camera/Windows 11 evidence remains unavailable |
| 3 | Pretrained ONNX background removal | Replaceable model; validated masks and inference measurements | Complete locally: 52 passing tests, selectable PP-HumanSeg and RVM MobileNetV3, real inference, person-image inspection and live model switching/restart/close. CPU 1080p baseline below 30 FPS; see MODEL.md and PERFORMANCE.md |
| 4 | GPU optimization | Profile baseline and demonstrate measured improvement | Complete in available environment: verified DirectML node execution and recurrent GPU memory, measured CPU/GPU comparisons, 57 passing tests and live switching/restart/close; see GPU.md. RVM/end-to-end 30 FPS and full GPU texture pipeline remain unproven |
| 5 | Background effects | Blur/color/image/video with temporal stability | Complete in available environment: 69 tests, all four effects with both models, video loop/cancellation, live selection and stop/restart/close. Approximately 14 FPS AI preview on the Iriun source; see BACKGROUNDS.md and PERFORMANCE.md. Physical-camera/Windows 11 quality remains unverified |
| 6 | Virtual camera sink | Supported Windows implementation tested with external consumers | Compatibility slice complete locally: 80 tests, FFmpeg DirectShow and Chrome real reception, live model/output controls, busy failure isolation and cleanup. OBS-compatible current-user x64 provider; native Windows 11 and conferencing-app compatibility remain unverified |
| 7 | Production hardening | Reconnect, settings, recovery, packaging and compatibility matrix | Complete in available environment: 92 tests, settings/crash UI checks, live source and installed-package AI smoke, package integrity rejection and uninstall. Physical unplug, Windows 11, fresh-machine and conferencing-app acceptance remain outstanding; see HARDENING.md |

Milestone 1 sequence: establish solution → implement ownership/session tests → Windows adapter → WPF controls and preview → build/test → run and measure → record unresolved hardware/environment limits. No later milestone begins with fundamental failures in the current slice.

See [historical Milestone 1 validation](VALIDATION.md), the [Milestone 2 execution plan](plans/milestone-2.md), and [processing performance](PERFORMANCE.md). Local physical-camera/Windows 11 verification is not claimed; synthetic pipeline capacity and actual software-camera rates are reported separately.
