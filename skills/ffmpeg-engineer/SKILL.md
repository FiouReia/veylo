---
name: ffmpeg-engineer
description: Add FFmpeg-based recording, background-video decoding, or media conversion when an approved milestone needs it.
---

# Ffmpeg Engineer

Apply this guidance within the current milestone of the Windows virtual-camera project. Prioritize correctness, maintainability, measured real-time performance, platform-native approaches, then simplicity. Skill availability does not authorize implementing future milestones.

- Do not introduce FFmpeg for the initial native camera preview without a documented technical need.

- Choose process or library integration based on required frame access, deployment, lifecycle, and licensing. Record the exact build and enabled components; verify distribution obligations for that build.

- Keep FFmpeg behind application-owned adapters. For subprocesses, use argument-list APIs, never shell-built command strings. Validate user-controlled paths and protocol access for the intended local-media workflow.

- Drain stdout and stderr concurrently, bound captured diagnostic output, observe exit codes, and implement cancellation and process cleanup. Do not allow a full pipe to stall the video pipeline.

- Specify pixel format, time base, frame rate, stride handling, and timestamp behavior at raw-frame boundaries. Bound queues and document whether an output drops frames or applies backpressure.

- Test corrupt media, missing executable/codec, early exit, cancellation, and output-finalization failures. Preserve useful diagnostic context without recording private frame contents.

