---
name: testing-engineer
description: Validate camera application behavior with deterministic lifecycle tests, hardware integration checks, and reproducible performance measurements.
---

# Testing Engineer

Apply this guidance within the current milestone of the Windows virtual-camera project. Prioritize correctness, maintainability, measured real-time performance, platform-native approaches, then simplicity. Skill availability does not authorize implementing future milestones.

- Separate deterministic tests from camera-dependent tests. Use synthetic frames and controllable sources for application state, ownership, overload, and cancellation behavior; clearly label hardware-dependent checks.

- Target meaningful failure modes: concurrent start/stop, cancellation during initialization, late callbacks, replaced-frame disposal, repeated restart, disconnect, and cleanup after failure.

- Use controllable synchronization or clocks instead of timing-sensitive sleeps. Verify observable outcomes and resource release rather than matching private implementation details.

- For hardware runs record device, selected versus negotiated mode, duration, UI responsiveness, capture/render rates, application drops, and the precise latency definition.

- Build and run appropriate tests after changes. Report passed, failed, skipped, and unperformed checks separately. A synthetic source does not prove physical capture works.

- Avoid hard universal performance assertions on shared machines; compare documented baselines and report distributions and allocations. Do not advance a milestone with known fundamental failures.

