# Source and distribution notice

The project owner explicitly confirmed authority to share the supplied legacy annotator source and its V1/V1.1 derivatives in the two private project repositories on 2026-10-17. The original legacy ZIP contained no LICENSE; this confirmation is not represented as a newly discovered upstream open-source license. Access is for authorized project collaboration; no additional public redistribution grant is implied here. The original archive and private migration backups are not included.

Adaptation retains the legacy editor rendering/coordinate/pointer approach and startup structure. Remote synchronization, destructive legacy history and the old ONNX engine were excluded in V1. Polygon/workflow, draft revision and V1.1 focus/UI changes are retained. Migration adds portable launch/test integration and synthetic fixtures, without changing SAM geometry.

NuGet dependencies are restored rather than vendored: Avalonia 12.0.5 (MIT), CommunityToolkit.Mvvm 8.4.1 (MIT), bundled Inter font (SIL OFL in its package). Preserve upstream package notices when distributing packaged binaries. MobileSAM/Ultralytics execute through the main project and have separate license terms; no weights are included in this repository.
