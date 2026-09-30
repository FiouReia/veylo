---
name: computer-vision-engineer
description: Integrate and evaluate pretrained background segmentation or matting models in later video-processing milestones.
---

# Computer Vision Engineer

Apply this guidance within the current milestone of the Windows virtual-camera project. Prioritize correctness, maintainability, measured real-time performance, platform-native approaches, then simplicity. Skill availability does not authorize implementing future milestones.

- Do not add inference to the live-camera milestone or train a model. Begin when the capture and processing pipeline has a measured stable baseline.

- Before selecting a model, verify its license, provenance, input/output shapes, color order, normalization, resolution constraints, and temporal-state requirements against authoritative model documentation.

- Keep preprocessing, inference, mask refinement, and composition independently measurable. Make model-specific tensor conventions internal to an adapter.

- Validate masks on known inputs and check resizing alignment, alpha range, foreground semantics, and color space. Evaluate edge quality, motion, hair, low light, and temporal stability.

- Own and reuse tensors and sessions deliberately. Reset recurrent state on source/format changes. Record actual execution provider placement and fallback behavior; do not infer GPU execution from configuration alone.

- Report end-to-end latency as well as inference latency. Keep model loading and inference off the UI thread and release sessions on shutdown.

