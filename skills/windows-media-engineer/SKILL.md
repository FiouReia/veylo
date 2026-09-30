---
name: windows-media-engineer
description: Implement Windows camera enumeration, format negotiation, native capture lifecycle, and later virtual-camera integration.
---

# Windows Media Engineer

Apply this guidance within the current milestone of the Windows virtual-camera project. Prioritize correctness, maintainability, measured real-time performance, platform-native approaches, then simplicity. Skill availability does not authorize implementing future milestones.

- Investigate Media Foundation first for Windows-native capture. Verify API availability, Windows build requirements, and managed interop support against Microsoft documentation before choosing a binding.

- Isolate COM and native media calls in the Windows platform adapter. Document apartment requirements, initialization/shutdown pairing, callback lifetime, HRESULT translation, and ownership of samples, buffers, and device handles.

- Enumerate actual device media types; preserve rational frame rates and distinguish native capture format from converted preview format. Honor stride, orientation, padding, and format changes instead of assuming tightly packed BGRA.

- Do not block native capture callbacks on UI work. Bound retained samples and explicitly release locked buffers and COM references on every exit path.

- Serialize lifecycle operations and prevent late callbacks from publishing into a new session. Test unavailable/busy devices, cancellation, stop/restart, unplugging, and shutdown where hardware permits.

- Keep virtual-camera output deferred until its milestone. At that point verify supported user-mode Windows APIs, registration/lifetime requirements, and consumer compatibility; keep output a sink independent of processing.

