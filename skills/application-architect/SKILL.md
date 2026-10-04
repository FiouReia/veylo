---
name: application-architect
description: Design cross-layer changes in the Veylo desktop application, defining pipeline boundaries, service ownership, lifecycle, failure isolation and validation before implementation.
---
# Application Architect

Inspect the current Core, Windows, AI and WPF boundaries before designing a change. Trace actual data ownership, command availability and shutdown order. For significant features, maintain an ExecPlan under docs/plans following .agents/PLANS.MD.

Reuse the canonical processed-frame pipeline rather than opening additional camera or inference sessions for consumers. Define whether each boundary borrows, clones or transfers pooled memory, bound all queues, and identify disposal responsibilities for replacement, failure, cancellation and close.

Keep persistence and encoding behind application-owned services. Keep UI commands asynchronous and state-driven. Isolate optional output failures from capture and inference. Include time-base, format, alpha and dimension contracts for media changes; do not infer codec support from file extensions.

Document the smallest useful vertical slice, integration files, deployment dependencies and observable acceptance tests. Preserve existing user functionality, explicitly describe changed semantics, and distinguish measured behavior from untested hardware or platforms. Do not introduce future abstractions without a concrete consumer.
