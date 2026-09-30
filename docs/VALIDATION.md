# Milestone 1 validation

Validation date: 2026-09-30. This document separates implementation checks from product acceptance.

Historical Milestone 1 report: the user subsequently accepted Milestone 1 and authorized Milestone 2. Current processing results and remaining environment limitations are tracked in [PERFORMANCE.md](PERFORMANCE.md) and [ROADMAP.md](ROADMAP.md).

## Environment

- Windows 10 Pro x64, build 19045 (the product target is Windows 11).
- .NET SDK 10.0.301, desktop runtime 10.0.9.
- Native enumeration found one color source: Iriun Webcam. This is a software webcam source, not evidence of a directly connected physical webcam.
- Negotiated mode: 1280×720 YUY2, 30000/1001 FPS. Windows converts to CPU BGRA for the application.

## Completed checks

- Release solution build: successful, zero warnings/errors, warnings treated as errors.
- 13 Core tests: latest-frame overload, ownership, close/publication races, invalid dimensions, startup rollback, cancellation, stop serialization, late callbacks across restart, engine-owned failure cleanup, disposal.
- 3 Windows tests: native SoftwareBitmap to pooled bytes to WPF, including 3-pixel and 641-pixel widths, pixel ordering and bitmap reuse; MVVM no-camera state and shutdown.
- All 16 tests passed; none skipped. TRX files are generated under the two test projects' `TestResults` directories (ignored build artifacts).
- NuGet vulnerability query including transitive dependencies: no known vulnerable packages reported by the configured feeds at validation time. This does not assess the installed Windows/.NET runtime.
- Actual app UI automation: discovery, supported-mode loading, Refresh, frame presentation, stop, restart, and zero-exit-code shutdown exercised against Iriun Webcam.
- A real-run shutdown re-entry bug was found and fixed by deferring final Close until the original Closing event returns.

## Measurement methodology

Release app, default advertised mode above. UI automation waits for the first rendered-frame sample, warms up for three more seconds, then polls 30 one-second metric windows. CPU is process CPU time divided by wall time and logical processor count. Memory is a single working-set snapshot, not an allocation rate or leak assessment. UI metrics are rounded before the script averages them; averages are approximate and are not latency percentiles.

Initial 30-second run:

| Metric | Observed |
| --- | --- |
| Capture FPS | 21.47 |
| Preview submissions FPS | 21.47 |
| Mean callback-to-preview latency | 15.8 ms |
| Application drops at end | 0 |
| Queue depth at end | 0 / 1 |
| Normalized process CPU | 2.34% |
| Working set | 160.9 MiB |
| Stop/restart/close | Passed |

These numbers do **not** satisfy the approximately 30 FPS target. Matching capture/preview rates and zero application drops show no backlog in the application handoff in this run; they do not prove the cause of the source's lower delivery rate. Windows acquisition drops and camera/network behavior remain outside these counters. Callback acquire/copy/publish timing is additionally logged at stop for diagnosis.

Final repeat run after adding callback profiling and verifying fresh frames after restart: 30 samples, 21.37 capture/preview FPS, 15.91 ms callback-to-preview mean, zero application drops, 2.38% normalized process CPU, 166.8 MiB working set. The first session acquired and presented 728 frames including warmup; acquire/copy/publish averaged 1.585 ms, maximum 15.057 ms. The restarted session acquired/presented six fresh frames before closing, also with zero drops. This suggests average application callback work is not the primary delivery-rate limit, but does not establish the source/driver bottleneck. The automated run exited with code zero.

The latest machine-readable smoke summary is `.local/smoke-result.json` (ignored local artifact). Per-run JSON logs contain negotiated modes, aggregate timing, frame totals and cleanup events.

## Pending product acceptance

- Windows 11 with at least one physical USB/integrated webcam at a supported approximately 30 FPS mode, for at least 60 seconds.
- Visually confirm a changing real scene, correct color/orientation, and responsiveness while moving/resizing the window. Frame counters alone cannot prove scene quality.
- Physical unplug/reconnect, privacy denial, busy-device conflict, and alternate camera/mode switching.
- Cancel startup and close while initialization is pending against a real driver; deterministic tests cover application behavior but cannot prove driver cooperation.
- Longer soak, allocation profiling, and hardware-specific performance diagnosis; no zero-copy or leak-free soak claim.

For physical acceptance record device/driver, OS, selected and negotiated mode, duration, capture/preview FPS, drops, latency and observed UI behavior. Do not mark Milestone 1 accepted or begin Milestone 2 until unresolved acceptance gaps are addressed.
