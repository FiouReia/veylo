# ADR-001: WinRT native capture and a measured CPU preview baseline

Status: accepted for Milestone 1; hardware acceptance still required.

## Context

The Windows C# application needs selectable formats and actual frame access for later processing. Handwritten Media Foundation COM bindings would add significant interop and callback ownership code before the first measurable preview.

## Decision

Use Windows MediaCapture and MediaFrameReader behind IVideoSource. These Windows-native APIs provide device groups, supported media modes, asynchronous lifecycle, and color frames through the Windows camera/media stack. Initialize asynchronously on the STA dispatcher for API permission requirements; acquire frames on native callback threads. Start with CPU BGRA and a reusable WPF bitmap. Keep a capacity-one owned handoff.

## Alternatives

Direct Media Foundation Source Reader is a strong future option for explicit device/sample/D3D control but needs more interop surface. DirectShow is a legacy alternative. OpenCV and FFmpeg introduce additional native deployment dependencies unnecessary for this slice. WinUI 3 adds no required capture capability over WPF here.

## Consequences

No custom native library or kernel driver. Windows projections isolate platform types to the adapter. Native color conversion and CPU copies are measurable debt, not a zero-copy claim. Some drivers expose virtual as well as physical sources; names are displayed without pretending enumeration can universally prove hardware provenance. A combined resolution/FPS/subtype picker preserves supported combinations. Format discovery briefly opens the selected device and releases it before capture. Driver-specific failures remain visible and need hardware testing.
