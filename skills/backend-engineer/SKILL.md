---
name: backend-engineer
description: Implement in-process application orchestration and infrastructure services for the desktop video application when service boundaries need work.
---

# Backend Engineer

Apply this guidance within the current milestone of the Windows virtual-camera project. Prioritize correctness, maintainability, measured real-time performance, platform-native approaches, then simplicity. Skill availability does not authorize implementing future milestones.

- Interpret backend as in-process application services for this project unless a network backend is explicitly required. Do not introduce a server, database, broker, or cloud dependency by default.

- Keep orchestration independent of WPF and native capture details. Introduce interfaces for real replaceable boundaries, not speculative future services.

- Model session transitions and serialize conflicting operations. Define cancellation, idempotent stop, partial-start rollback, and resource ownership before composing asynchronous workers.

- Propagate actionable errors and observe background task failures. Use structured lifecycle logs and aggregate metrics rather than per-frame logs.

- Pass frames through explicit bounded ownership contracts. Keep UI notification delivery from becoming an unbounded secondary queue.

- Test lifecycle behavior through controlled adapters. Add configuration persistence or output services only when the current milestone needs them.

