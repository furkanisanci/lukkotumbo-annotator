# Annotator V1.3 dataset import

Use **Import Dataset Folder** for JPG/JPEG/PNG folders or YOLO datasets; use
**Open ZIP / Manifest** for a Roboflow YOLO ZIP or a LukkoTumbo schema-v1 JSON
manifest. The dialogs are native Avalonia storage pickers. Existing project-local
manifests open directly; external sources are read-only and copied to controlled
workspace storage before parsing. Main-workspace import uses the existing local
Python environment and `scripts/import_desktop_v13.py`; a standalone source-only
annotator checkout must be connected to that prepared workspace for import/SAM.
No automatic Python/package/model installation occurs.

Supported inputs:

| Input | Result |
|---|---|
| Plain image folder | Every readable image, initially unlabeled |
| YOLO detection | Pixel source boxes, pending manual/SAM polygon work |
| YOLO segmentation | Editable normalized polygons; existing masks retained |
| Roboflow YOLO ZIP / data.yaml | Explicit class mapping, source splits retained |
| LukkoTumbo schema-v1 manifest | Existing source identities and holds retained |

COCO/VOC and arbitrary JSON are unsupported. An external manifest must be
self-contained: image/annotation paths are relative to its selected parent
folder, never absolute or traversing upward. A local manifest uses workspace
relative paths and canonical target classes.

Preview shows readable images, corrupt image errors, label formats, missing/empty
labels, malformed labels, orphan text files, classes and splits. Map **every**
source class explicitly using JSON, e.g. `{"0":0,"1":1}`. Targets are only
`0:pothole`, `1:speed_bump`. The tool does not infer mappings from class names.
Unlabeled/empty-label images are never auto-marked as reviewed negatives. Corrupt
images are audited and excluded; malformed/invalid-encoding labels keep the image
with a correction hold. Valid rows remain available for manual repair. Original
label bytes are untouched. Inspect detailed errors in the registered import audit.

Storage:

- `datasets/imports/source-<sha256>/copy-<id>/`: independent byte-verified source copy.
- ZIP extraction remains under that copy; a completion receipt is written last.
- `datasets/imports/registered/<dataset-id>/desktop-manifest.json`: stable registration.
- `datasets/imports/registered/<dataset-id>/import-audit-<id>.json`: immutable audit.
- `annotations/.local-session/dataset-registry/`: private reopen registry.

Reimport of identical relative names/content/mapping reopens the same registration
without duplicating annotation history. Duplicate basenames in different folders
have distinct identities. Source class labels and original train/valid/val/test
assignments remain metadata; import does not resplit data or lift quarantine.

Safety checks reject protected sibling repositories, reparse links, traversal,
absolute ZIP paths, Windows device aliases, invalid/case-colliding ZIP entries,
symlinks and compression bombs. ZIP limits: 200,000 entries, 8 GiB expanded,
1 GiB per member, compression ratio at most 1000. Images are limited to 64 MP.
Project root, metadata/runtime folders and labeled working outputs are not raw
dataset import sources. Cached source copies are checksum-verified before reuse.
Cancellation/failure does not replace an active dataset or previous revisions;
unfinished copies remain local ignored evidence. There are no network downloads.

Use **Registered datasets → Reopen dataset** for independent dataset sessions.
List loading validates metadata in a worker; only the current image is decoded.
The virtualized sidebar avoids one visual control per dataset image.
