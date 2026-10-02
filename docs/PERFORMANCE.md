# Processing and AI performance baselines

## Milestone 7: reliability regression check (2026-10-02)

Live Iriun capture at advertised 1920×1080 / 29.97 FPS delivered about 21.5 FPS on this run (higher than the earlier 14 FPS source delivery). On the same Windows 10 / Quadro RTX 4000 host, five one-second samples after warmup measured RVM DirectML at 21.48 preview FPS, 37.87 ms processing and 55.86 ms callback-to-preview. A later RVM sample measured 38.83 ms and 56.60 ms; PP-HumanSeg measured 21.68 preview FPS, 23.96 ms processing and 38.78 ms callback-to-preview. Virtual output was off for this regression check. Model loading caused startup drops; measured steady windows had zero drops except one in the final RVM window.

The run switched processors, stopped/restarted capture and closed cleanly, with exactly two capture starts and no error logs. Artifact: `.local/milestone-7-smoke.json`. These short measurements do not prove a speedup, long-term stability or 30 FPS; source delivery changed. Existing one-frame queues, GPU selection and bounded background decoding remain the tuning policy. Settings and recovery introduce no per-frame storage work; no hot-path rewrite was justified by this evidence.

## Milestone 6: virtual output (2026-09-30)

The compatibility sink was tested on Windows 10 build 19045 with the same i3-10100F / Quadro RTX 4000 host. It publishes fixed 1280×720 NV12 to the signed OBS 32.2.2 camera component. A synthetic 640×360 red/blue source produced 374 frames during the final consumer diagnostic; 373 had completed when sampled, no queued frame was dropped, and conversion/publication averaged 19.81 ms. The final in-flight frame is cancelled during stop. This synthetic capacity is separate from actual camera/inference throughput.

FFmpeg's real DirectShow receiver captured 91 frames over approximately three seconds: 46 red and 45 blue. Chrome 153 `getUserMedia` negotiated 1280×720 / 30 FPS and sampled 14 red and 18 blue frames, proving changing real-device content in a second consumer. Chrome used automatic permission acceptance in an isolated profile, not fake video input. Neither test saved camera frames. Setup uninstall/reinstall was verified before this run.

Final live run used Iriun at advertised 1920×1080 / 29.97 FPS, approximately 14 FPS delivered. Five one-second samples followed first model output and three settling windows:

| Processor, virtual output enabled | Capture FPS | Local preview FPS | Processor-call ms | Callback-to-preview ms |
| --- | ---: | ---: | ---: | ---: |
| PP-HumanSeg / DirectML | 14.34 | 14.16 | 27.36 | 53.46 |
| RVM MobileNetV3 / DirectML | 14.62 | 14.22 | 36.94 | 66.18 |

The final output sample showed **14.1 new FPS**, **18.45 ms/output**, **0 output drops**, and queue **0/1**. Output work occurs on a separate worker and is excluded from processor-call time. The processor's bounded frame copy to output is included in callback-to-preview latency. Consumer delivery at nominal 30 FPS repeats frames and does not establish 30 unique processed FPS. Real consumer display latency and long-soak/multi-user behavior were not measured.

The live smoke test deliberately occupied the mapping, verified a recoverable busy-output warning with preview still live, then retried. It switched both AI models, received live RVM output through FFmpeg, stopped/restarted output independently, stopped/restarted capture, and closed with output active. Exactly two capture starts and clean exit were recorded. The warning was expected; no application errors were logged. Original preview before output was about 8.36 FPS, consistent with prior WPF submission observations.

Locked restore and Release build passed with zero warnings/errors. All **80 tests** passed: 66 Core/AI and 14 Windows. Output coverage includes copied ownership, stale-frame dropping under a blocked sink, cancellation, late publication, initialization/write/disposal failure isolation, recovery, NV12 colors and protocol/exclusive-writer behavior. Consumer/setup evidence is separate from unit tests. See [setup, repeatable diagnostics and compatibility limits](VIRTUAL-CAMERA.md). Local artifacts: `.local/m6-consumer-verification.jsonl` and `.local/milestone-6-smoke.json`.

## Milestone 5: background effects (2026-09-30)

Final live validation used the i3-10100F / Quadro RTX 4000 machine, Windows 10 build 19045, DirectML and Iriun Webcam at advertised 1920×1080 / 29.97 FPS. Actual capture was approximately 14 FPS. Each row is three one-second samples after three seconds of settling; these are short local observations, not a soak or 30 FPS acceptance result.

| Model | Background | Processing ms | Preview FPS | Callback-to-preview ms |
| --- | --- | ---: | ---: | ---: |
| PP-HumanSeg | Solid | 25.42 | 14.37 | 49.30 |
| PP-HumanSeg | Blur | 31.84 | 14.53 | 61.60 |
| PP-HumanSeg | Image | 24.15 | 14.53 | 46.70 |
| PP-HumanSeg | Video | 29.24 | 13.90 | 56.23 |
| RVM MobileNetV3 | Solid | 37.76 | 14.63 | 67.33 |
| RVM MobileNetV3 | Blur | 45.97 | 14.23 | 80.20 |
| RVM MobileNetV3 | Image | 37.82 | 14.33 | 66.00 |
| RVM MobileNetV3 | Video | 43.33 | 14.47 | 77.80 |

Video used a generated one-second test pattern, looped silently at 640×360 / 15 FPS. The image was a generated blue PNG. No camera frames were saved. Background preparation is included in Composite timing. RVM now interpolates alpha and adds the full-resolution background per output pixel; earlier fixed-dark compositor timings are historical and not directly equivalent.

The initial direct four-sample resize measured PP blur at 75.69 ms and RVM blur at 94.26 ms. Caching horizontal weights and two resized rows substantially reduced that overhead. Images additionally cache the resized result by source version and output dimensions. Blur and changing video still require CPU resizing; this is not a GPU composition pipeline.

All eight combinations maintained live preview. The same run switched RVM → Original → RVM with Video still selected, then stopped/restarted capture and closed. Logs reported exactly two capture starts, no errors, and clean exit. A separate process check found no remaining Veylo or FFmpeg processes. Original preview in this run was about 8 FPS despite approximately 14 FPS capture; WPF submission cadence is distinct from processing throughput. Small differences between capture/processing/preview sample rates reflect interval boundaries.

Release build: zero warnings/errors. Tests: 69 passed (61 Core/AI, 8 Windows), none skipped. New coverage includes solid/soft alpha, full-resolution background detail, scalar-reference center cropping at changing aspect ratios, blur behavior/cancellation, model retention, corrupt images, missing decoder/media, moving/looping video, cancellation before first frame and file release. Physical-camera hair/motion quality, Windows 11, longer soaks and end-to-end 30 FPS remain unverified.

Reproduce with the [background setup and test instructions](BACKGROUNDS.md). Local evidence is `.local/milestone-5-smoke.json`; generated media and decoder assets remain ignored. App CPU/working-set counters in smoke output exclude the FFmpeg child process.

## Milestone 4: DirectML and composition improvements (2026-09-30)

See [GPU.md](GPU.md) for hardware, provider configuration, output-equivalence checks, actual GPU memory placement and reproducible benchmark commands. The runtime is now ONNX Runtime DirectML 1.24.4 with DirectML 1.15.4, including CPU execution. Earlier sections below retain historical runtime/baseline measurements.

Matched-runtime, unprofiled static-image runs at 1080p output:

| Model | Optimized CPU total | DirectML total | CPU / DirectML inference | CPU / DirectML composition |
| --- | ---: | ---: | ---: | ---: |
| PP-HumanSeg, 192×192 input | 26.89 ms (37.19 FPS) | 18.73 ms (53.40 FPS) | 9.65 / 2.63 ms | 15.10 / 13.98 ms |
| RVM, 512×288 input | 159.52 ms (6.27 FPS) | 66.58 ms (15.02 FPS) | 146.65 / 54.94 ms | 8.37 / 7.25 ms |

Each run used five warmup frames and 100 measured frames, including restoration of original pixels before processing. CPU and DirectML used identical model/input/output sizes and the same optimized compositor. The provider-only throughput improvements were 1.44× and 2.40×. RVM's earlier unoptimized CPU composition was about 41 ms; caching horizontal interpolation and SIMD pixel packing reduced it to 7–8 ms. GPU composition is not implemented.

Execution traces demonstrated DML operations for both networks. RVM also executed Slice/Concat nodes on CPU; this is explicitly reported rather than claiming full GPU graph execution. RVM recurrent outputs were confirmed in DML memory, while alpha/foreground were CPU-readable. Worst CPU/GPU output difference across initial/recurrent/changed-frame checks was about .0000153. Profiling was disabled for the throughput table. Timing includes completed native execution, synchronization/transfers and validation; separate GPU hardware duration/utilization figures are unavailable.

Final live command: `powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Smoke-Test.ps1 -Capture -Acceleration -DurationSeconds 5 -ModeWidth 1920 -ModeHeight 1080`. Available source: Iriun Webcam, 1920×1080/29.97 FPS YUY2. Each selection settled for three seconds, followed by five one-second UI samples:

| Selection | Capture FPS | Processing FPS | Preview FPS | Processing ms | Callback-to-preview ms | Interval drops | Normalized CPU |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Original | 14.38 | 14.38 | 7.96 | <.01 | 13.10 | 32 | 3.67% |
| PP-HumanSeg CPU | 14.40 | 14.40 | 14.20 | 27.04 | 51.72 | 1 | 16.94% |
| PP-HumanSeg DirectML | 14.70 | 14.70 | 14.50 | 18.81 | 38.62 | 1 | 7.00% |
| RVM CPU | 14.14 | 5.90 | 5.90 | 167.62 | 237.90 | 41 | 26.85% |
| RVM DirectML | 14.04 | 14.42 | 14.42 | 30.96 | 57.14 | 0 | 5.52% |
| Original, return | 14.26 | 14.26 | 8.90 | <.01 | 13.96 | 27 | 3.55% |
| RVM DirectML, return | 14.42 | 14.42 | 14.42 | 30.54 | 56.06 | 0 | 7.36% |

Live last-sample RVM GPU inference was 18.6–18.7 ms, composition 7.5–7.7 ms. This is materially faster than the unpaced static-image diagnostic; workload/session history and desktop GPU scheduling conditions differ, and the cause has not been isolated. Do not substitute the best live stage time for a controlled 30-FPS capacity claim. Source rates and rounded interval samples can also differ by an in-flight frame.

Load timings were approximately 1,974 ms for PP-HumanSeg DirectML and 248 ms for RVM DirectML; native initialization remains off the UI thread. Working-set snapshots reached 603–668 MiB after exercising all four model/provider instances; sessions are retained for fast switching and released at shutdown. Those snapshots are not evidence of a leak or of long-run stability.

Queues remained bounded. Processor switches did not reopen capture; explicit stop/restart produced exactly two capture starts, fresh GPU frames followed restart, and closing while capturing exited cleanly without logged errors. Raw evidence: `.local/m4-smoke-result.json`. All 57 automated tests passed; 11 relevant pixel tests also passed with hardware intrinsics disabled. A local publish check verified that the app includes the exact DirectML redistributable from NuGet.

Milestone 4 demonstrates acceleration and CPU fallback, but does not establish end-to-end 30 FPS on the available source. Full GPU capture/preprocessing/composition/preview, multi-GPU selection, physical camera/Windows 11 validation, and forced device-removal tests remain outside this measured slice.

## RVM MobileNetV3 CPU addition (2026-09-30)

RVM FP32 v1.0.0 runs through ONNX Runtime 1.30.0 CPU, two intra-op threads, RGB input bounded to a 512-pixel longest side and downsample_ratio=1. At 1920×1080 preview size the network sees 512×288. Continuous alpha and predicted foreground are composed at model resolution and bilinearly upsampled. GPU execution and full-resolution RVM detail are not claimed.

The public person-image diagnostic processed 100 warmed-up frames, including restoration of original 1080p pixels before each processor call. Cold model initialization was **453.78 ms**. Mean total was **187.63 ms/frame**, equivalent to **5.33 headless FPS**. Stage means: **3.70 ms preprocessing**, **141.77 ms inference/output validation**, **41.24 ms composition**. Managed allocation was approximately **1,256 bytes/frame** for small runtime/shape/output wrappers and diagnostics; native output allocation is separate. Source tensors and composition buffers are reused; recurrent outputs are retained for only the next inference. This is a baseline rather than an allocation-free implementation.

Visual inspection confirmed the main person was retained while the surrounding field/stadium was removed. Alpha coverage above .5 was 14.6%. Some edge softness and small background remnants remain; the limited input resolution softens foreground detail. The single-image check does not establish motion or hair-quality superiority over PP-HumanSeg. Artifacts: `.local/rvm-diagnostic/{mask.png,composite.png,result.json}`.

Live smoke command: `powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Smoke-Test.ps1 -Capture -Rvm -DurationSeconds 5 -ModeWidth 1920 -ModeHeight 1080`. Each selection settled for three seconds before five rounded UI samples. Source: Iriun Webcam, advertised 1920×1080/29.97 FPS YUY2, same Windows 10 machine as below.

| Selection | Capture FPS | Processing FPS | Preview FPS | Processing ms | Callback-to-preview ms | Interval drops |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Original | 13.90 | 13.90 | 13.90 | <.01 | 12.98 | 0 |
| RVM, first | 15.34 | 4.96 | 5.16 | 200.85 | 255.48 | 60 |
| PP-HumanSeg | 24.42 | 22.82 | 22.82 | 40.67 | 69.22 | 7 |
| RVM, return | 18.88 | 4.48 | 4.48 | 222.17 | 261.70 | 74 |

RVM load diagnostics reported 361 ms. Last inference samples were 150–156 ms, composition 46–50 ms. Normalized process CPU was approximately 28%, and RVM working-set snapshots were 448–484 MiB. Input queue snapshots stayed at one waiting frame; replaced frames were dropped rather than accumulating delay. Switching did not restart capture. Explicit stop/restart produced exactly two capture starts, fresh RVM frames followed restart, and close completed without logged errors. Source delivery varied substantially between intervals; rates are observations, not a controlled source comparison. Local evidence is `.local/rvm-smoke-result.json`.

**RVM is functional but not 30-FPS live processing on this CPU baseline.** PP-HumanSeg is the faster selectable option here. RVM inference is its largest measured cost; GPU inference/provider compatibility and composition are the next performance investigations. Physical camera, Windows 11, long-run memory stability and broad temporal quality remain unverified.

## Milestone 3 CPU AI baseline (2026-09-30)

Same Windows 10 x64 machine and eight logical processors as the Milestone 2 measurements below. Model: PP-HumanSeg FP32, 192×192 RGB input, ONNX Runtime 1.30.0 CPU with two intra-op threads. Output composition remains full-resolution CPU BGRA. No GPU optimization is claimed.

The static person-image diagnostic (`tools/Veylo.AiDiagnostic`) measured 100 frames at 1920×1080 after five warmup frames. It restores the original image before each call; that copy is included in total time. Cold model initialization: **260 ms**. Mean frame time: **37.00 ms**, equivalent to **27.03 headless FPS**. Stage means: preprocessing **1.05 ms**, inference **9.74 ms**, refinement **0.21 ms**, composition **25.17 ms**. Managed allocations were **301 bytes/frame**, including small runtime wrapper/diagnostic overhead; this excludes native allocations and does not imply an allocation-free processor. Large tensor, mask and image buffers were reused. Results: `.local/ai-diagnostic/result.json`.

The fixture produced 15.2% foreground mask coverage. Visual inspection of `mask.png` and `composite.png` confirmed the person was retained and the stadium/field removed. Some boundary halos/coarse edges remain. This is one static person image, not a quality benchmark across motion, hair, skin tones, lighting or multiple people.

Live command: `powershell -NoProfile -File scripts/Smoke-Test.ps1 -Capture -Ai -DurationSeconds 10 -ModeWidth 1920 -ModeHeight 1080`. Iriun Webcam advertised 1920×1080 at 29.97 FPS, YUY2. Three seconds of settling preceded each ten-second interval. Rounded UI samples produce approximate means:

| Selection | Capture FPS | Processing FPS | WPF preview FPS | Processor time | Callback-to-preview | Interval drops | Normalized CPU |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Original, first | 14.35 | 14.35 | 8.40 | <0.01 ms | 12.76 ms | 61 | 4.57% |
| AI, first | 14.49 | 14.39 | 14.39 | 37.69 ms | 67.43 ms | 0 | 21.11% |
| Original, return | 14.36 | 14.36 | 8.02 | <0.01 ms | 13.03 ms | 71 | 2.98% |
| AI, return | 14.22 | 14.32 | 14.32 | 37.27 ms | 66.34 ms | 0 | 20.57% |

Last AI stage samples were 1.32–1.44 ms preprocessing, 10.09–10.41 ms inference, .14–.15 ms refinement and 24.05–25.32 ms composition. AI working sets were 245–260 MiB. Queue snapshots remained bounded at zero/one. Live switching required no capture restart; the explicit stop/restart produced exactly two capture starts. Fresh AI frames followed restart, close exited cleanly, and the session logged no errors. Raw metrics are retained locally in `.local/milestone-3-smoke-10s.json`.

**The 1080p/30 goal is not met by this CPU AI baseline.** Composition accounts for roughly two thirds of processing time and is the concrete Milestone 4 optimization target. Live source delivery was also below its advertised rate, including Original. Original's lower WPF submission rate/drop count differed from the earlier Milestone 2 run; it is reported as observed and has not been isolated to source/display scheduling. Neither software-camera delivery nor static-image throughput establishes physical-camera/Windows 11 performance. Timing figures are means, not tail-latency guarantees.

The final build was rechecked with five seconds per selection: AI averaged 37.35–40.03 ms/frame, 14.08–14.22 preview FPS and 67.56–69.48 ms callback-to-preview, with no AI interval drops. Model-load diagnostics reported 188 ms. Switching/restart/close passed again with no logged errors. This shorter confirmation is in `.local/smoke-result.json`; the ten-second baseline above is retained separately.

## Historical Milestone 2 baseline

Measured on 2026-09-30 using Release builds, .NET SDK 10.0.301/runtime 10.0.9, Windows 10 Pro x64 build 19045, eight logical processors (`Intel64 Family 6 Model 165 Stepping 3`). Windows 11 and a physical USB/integrated camera were not independently validated. The user accepted Milestone 1; these are measurements of the Milestone 2 changes, not a new physical-camera certification.

## What was measured

The production flow is capture → capacity-one input → one processing worker → capacity-one output → existing WPF renderer. Each effect modifies the owned BGRA array in place. Both buffers drop replaced waiting frames, and shutdown drops pending/aborted work. Windows/driver acquisition drops are not observable here.

Processing time is the processor call duration. Callback-to-preview latency starts at native frame callback arrival and ends after the WPF bitmap copy; it includes copying and both queues, but excludes sensor exposure, source transport before callback, and display scanout. All latency figures below are means, not percentiles. Queue snapshots may be zero even though frames passed through them.

## Synthetic 1920×1080, requested 30 FPS

Command from the repository root:

```powershell
dotnet run --project tools/Veylo.Benchmarks -c Release -- --seconds 20
```

Each effect has a three-second warmup followed by about 20 seconds of measurement. A background producer fills pooled BGRA frames and publishes at wall-clock deadlines. Missed producer deadlines are skipped instead of producing catch-up bursts. A separate headless consumer drains completed frames and marks them presented; it does **not** upload pixels to WPF or a display. `wpfRenderFps` is explicitly null in its JSON output.

| Effect | Produced FPS | Processing FPS | Headless sink FPS | Mean processing | Arrival-to-sink mean | Application drops |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Original | 29.98 | 29.98 | 30.03 | 0.00085 ms | 15.50 ms | 0 |
| Horizontal Flip | 29.93 | 29.93 | 29.88 | 2.33 ms | 15.53 ms | 1 output replacement |
| Grayscale | 30.03 | 30.03 | 30.03 | 4.38 ms | 15.70 ms | 0 |

All input queues ended empty with zero input replacements. Both queue snapshots were zero at each measurement end. Producer scheduling skipped two deadlines in the Flip run and zero in the others. The approximately 15 ms headless end-to-end figures include producer filling and consumer/producer sleep scheduling, not just transformation time. Windows timing granularity and interval boundaries can produce rates slightly above 30 or a one-frame difference between produced/consumed interval counts; they are not exact synchronized snapshots.

The Core pipeline sustained approximately 1080p/30 for all three effects in this run. This establishes processing capacity with the synthetic workload, not physical camera capture or WPF rendering at 30 FPS.

### Allocation measurements

The diagnostic counts process-wide managed allocations after warmup, producer-thread allocations around frame creation/filling/publication, and processor-call allocations on the worker. It does not count native/graphics allocations. The small allocation-observation wrapper itself is part of the headless timing overhead; the production UI does not install it.

| Effect | Process-wide allocated bytes / captured frame | Producer frames allocating over 1 MiB | Allocated inside processor calls |
| --- | ---: | ---: | ---: |
| Original | 14,068 | 1 | 0 bytes |
| Horizontal Flip | 14,080 | 1 | 0 bytes |
| Grayscale | 74 | 0 | 0 bytes |

The large averages in the first two rows include one additional approximately 8 MiB pooled-array allocation each after warmup. Producer totals were 8,431,832 bytes over 600 frames and 8,431,760 over 599 frames, respectively. Grayscale producer allocation was 43,272 bytes over 601 frames, approximately 72 bytes per frame for the managed frame wrapper. Arrays are reused, but the shared pool can grow when scheduling creates new concurrent demand; this is not an allocation-free pipeline. These observations do not justify introducing a more complex custom pool yet.

Normalized process CPU was approximately 0.22%, 0.81%, and 1.67%; working-set snapshots were 57.4, 70.1, and 85.3 MiB in effect order. CPU percentages divide process CPU time by wall time and eight logical processors; memory snapshots do not establish leak-free behavior.

## Real WPF preview through the available source

Command:

```powershell
powershell -NoProfile -File scripts/Smoke-Test.ps1 -Capture -Effects -DurationSeconds 10 -ModeWidth 1920 -ModeHeight 1080
```

Source: **Iriun Webcam**, an installed software camera. Negotiated mode: **1920×1080, 30000/1001 FPS (29.97), YUY2**, converted by Windows to BGRA. Each effect was selected on the same running camera session, followed by three seconds of settling and ten one-second UI metric samples. UI metrics are rounded before averaging, so these values are approximate.

| Effect | Capture FPS | Processing FPS | WPF preview FPS | Processing time | Callback-to-preview | Measurement drops |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Original | 21.52 | 21.52 | 21.52 | <0.01 ms | 15.69 ms | 0 |
| Horizontal Flip | 21.56 | 21.56 | 21.56 | 2.21 ms | 18.26 ms | 0 |
| Grayscale | 21.55 | 21.55 | 21.55 | 4.05 ms | 20.58 ms | 0 |

Final queue snapshots were 0/1 at both stages for each effect. Normalized process CPU was 5.12%, 4.63%, and 6.22%; working-set snapshots were 197.5, 206.1, and 194.4 MiB. The script verified Refresh, live effect selection, frames after stop/restart, and a clean exit while capture was running. Logs recorded exactly two capture starts (initial start and explicit restart), so effect changes did not restart the device. No error events were recorded.

Actual camera-to-WPF output is still approximately 21.5 FPS, below 30. Processing keeps pace with this input and produces no measured queue drops. Combined with the synthetic capacity result, this suggests the remaining rate limit is upstream of the new processor; the exact Iriun/driver/native-conversion cause has not been isolated. Do not label this as verified physical 1080p/30 capture or infer a hardware ceiling from it.

## Deliberately slow processing

```powershell
dotnet run --project tools/Veylo.Benchmarks -c Release -- --seconds 10 --delay-ms 60
```

This adds a cancellable artificial 60 ms wait inside each processor to make it slower than the requested source rate. The diagnostic delay is not a production effect and does not add an AI dependency. Actual processing times include the deliberate wait, timer granularity/scheduling and the effect itself.

| Effect plus delay | Produced FPS | Processing / sink FPS | Processing time | Arrival-to-sink mean | Input replacements | End input / output depths |
| --- | ---: | ---: | ---: | ---: | ---: | --- |
| Original | 29.96 | 16.08 | 62.29 ms | 92.52 ms | 140 | 0 / 0 |
| Horizontal Flip | 30.07 | 14.48 | 69.13 ms | 95.07 ms | 156 | 1 / 0 |
| Grayscale | 29.97 | 12.69 | 78.87 ms | 104.34 ms | 173 | 0 / 0 |

No output replacements occurred in these measured windows. The waiting input stayed bounded; obsolete frames were released instead of accumulating a FIFO backlog. A deterministic blocked-processor test separately proves that frames 2 through 8 are discarded while frame 1 is in progress and frame 9 is the next processed frame. The diagnostic latencies are interval means, not a hard bound against arbitrary operating-system stalls. Counts/rates at adjacent interval boundaries may differ by one frame because work was already in flight at the start.

## Verification and limits

Final locked restore and complete Release build succeeded with zero warnings/errors. All 25 Core and five Windows tests passed, none skipped. In addition to prior camera lifecycle checks, they verify pixel/alpha correctness, odd/even widths, newest-frame delivery while processing is deliberately blocked, queue disposal under concurrent publication, cancellation of active/idle workers, processor failure and subsequent restart, selection at frame boundaries, selection persistence across camera changes, output pixels through WPF, and processing off the UI thread. These tests do not require a webcam.

Technical debt remains CPU-only BGRA, native capture copies, WPF upload, one worker thread per running session, cooperative cancellation, pooled-array growth and a small wrapper allocation per frame. Future model processors must manage their initialization/resources before selection and retain them until workers stop. Multi-output leases/copies, GPU-resident frame types, percentiles, long soaks, device unplug/privacy/busy-driver matrices and physical-camera/Windows 11 verification are not implemented or claimed here. No AI or virtual-camera output was added.

Raw local summaries: `.local/processing-baseline.jsonl`, `.local/processing-overload.jsonl`, and `.local/smoke-result.json`. The diagnostic commands print JSON; pipe to `Tee-Object -FilePath .local/processing-baseline.jsonl` to retain another run after creating `.local` if needed. Application JSON logs are in `%LOCALAPPDATA%\Veylo\Logs`; no camera images are saved.
