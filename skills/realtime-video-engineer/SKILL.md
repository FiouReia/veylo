---
name: realtime-video-engineer
description: Design and measure bounded real-time frame transport, ownership, timing, and overload behavior for the camera pipeline.
---

# Realtime Video Engineer

Apply this guidance within the current milestone of the Windows virtual-camera project. Prioritize correctness, maintainability, measured real-time performance, platform-native approaches, then simplicity. Skill availability does not authorize implementing future milestones.

- Define frame dimensions, pixel format, stride, timestamp origin, and buffer ownership at each boundary. Specify whether a consumer borrows or takes ownership and who releases dropped frames.

- Prefer a bounded latest-frame handoff for preview. On replacement, cancellation, failure, and shutdown, release each owned frame exactly once. Avoid accumulating work in dispatcher queues or event handlers.

- Use monotonic timestamps for durations. Distinguish capture arrival time from sensor exposure time; name latency metrics according to what is actually measured.

- Count captured, processed, presented, and intentionally dropped frames separately. Measure rates over elapsed intervals and report queue capacity/depth. Separate application drops from unobservable device drops.

- Test slow consumers, concurrent stop/publication, and stale frames after restart using deterministic synthetic sources. Measure allocations and latency distributions under a documented format and duration before changing buffering or pooling.

- Keep the first milestone capture-to-preview only; introduce processing stages when a concrete processor requires them.

