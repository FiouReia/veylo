---
name: gpu-performance-engineer
description: Profile video bottlenecks and implement measured Direct3D or inference-provider optimizations in later milestones.
---

# Gpu Performance Engineer

Apply this guidance within the current milestone of the Windows virtual-camera project. Prioritize correctness, maintainability, measured real-time performance, platform-native approaches, then simplicity. Skill availability does not authorize implementing future milestones.

- Establish a CPU/basic pipeline baseline before introducing GPU complexity. Record hardware, driver, dimensions, format, frame rate, warmup, duration, and relevant power conditions with measurements.

- Separate CPU submission time, GPU execution time, synchronization stalls, transfers, and end-to-end presentation latency. Avoid interpreting asynchronous submission duration as completed GPU work.

- Map resource ownership, texture formats, adapter identity, device/thread requirements, and synchronization across capture, inference, composition, and preview.

- Prioritize measured bottlenecks. Reuse textures and buffers and reduce transfers when supported by evidence; verify output correctness after each change.

- Handle device loss and release dependent resources in a defined order. Bound in-flight resources so performance degradation cannot grow latency or memory without limit.

- Verify execution-provider fallback and texture interoperability with current official documentation. Report unavailable utilization metrics as unavailable, not zero.

