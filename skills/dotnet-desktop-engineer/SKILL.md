---
name: dotnet-desktop-engineer
description: Build and troubleshoot the Windows C# WPF desktop application, including MVVM, dependency injection, lifecycle, and UI responsiveness.
---

# Dotnet Desktop Engineer

Apply this guidance within the current milestone of the Windows virtual-camera project. Prioritize correctness, maintainability, measured real-time performance, platform-native approaches, then simplicity. Skill availability does not authorize implementing future milestones.

- Keep views and view models responsible for presentation and commands; application services own capture sessions. Register concrete services at the composition root and dispose them through application lifetime.

- Use asynchronous commands with observed exceptions and explicit busy/running states. Serialize start/stop/restart transitions; cancellation during startup must release partially initialized resources.

- Only UI-bound updates and final preview presentation belong on the dispatcher. Do not use synchronous waits on tasks or enqueue one dispatcher operation per captured frame without a bound.

- Reuse preview resources when dimensions and format remain unchanged. Unsubscribe rendering callbacks on stop and close. Coordinate asynchronous shutdown before final window closure.

- Select a supported installed .NET SDK and Windows target using current official documentation; record prerequisites and exact package versions. Build for x64 and verify start, stop, restart, and close behavior. Do not equate a successful build with hardware validation.

