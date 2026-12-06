# Annotator V1.3 saves and working exports

All paths below are relative to the selected independent workspace. Nothing is
written to raw sources, sibling projects or the original M1 checkout.

**Save Draft / Ctrl+S** commits authoritative immutable JSON:
`annotations/desktop-review/<source-identity-sha256>/v00000001.json`.
Subsequent saves increment the version. Optimistic revision checks and a per-source
writer lock prevent stale overwrites. Failed writes keep the editor dirty and the
previous revision readable. Restart checks committed JSON/TXT consistency; pending
files are never successful revisions. Original metadata/annotations remain present.

Complete geometry produces checksum-bound revision TXT plus a working collection:

```text
datasets/working/labels/<identity-sha256>/v00000001.txt
datasets/working/<dataset-id>/images/<identity-sha256>.<original-extension>
datasets/working/<dataset-id>/labels/<identity-sha256>/v00000001.txt
datasets/working/<dataset-id>/drafts/<identity-sha256>/v00000001.json
```

The image is copied once with byte/hash verification, without hardlinks. Later
saves verify/reuse it and create new labels/receipts. The receipt points to the
authoritative revision. The dataset ID is the first 24 lowercase hex characters
of SHA256(dataset_source). Legacy complete drafts can be upgraded on explicit
working export without altering their older revisions.

Unfinished prompts, unresolved removed source objects, malformed-label holds and
unresolved multi-component source objects remain JSON drafts without partial TXT.
An empty label is not automatically a reviewed negative. A complete working pair
can still be quarantined or pending human review: it is **not training data**.
Incomplete working labels also cannot receive training approval.

**Export Working Dataset** explicitly creates a portable snapshot:

```text
datasets/working/<dataset-id>/exports/<new-id>/images/<identity-sha256>.<extension>
datasets/working/<dataset-id>/exports/<new-id>/labels/<identity-sha256>.txt
datasets/working/<dataset-id>/exports/<new-id>/export-manifest.json
```

Image and label basenames match in this portable layout. Mixed-source manifests
use `datasets/working/export-bundles/<new-id>/datasets/<dataset-id>/...` instead.
The relative-path manifest preserves source identity, committed version, hashes,
original/current splits, quarantine and review status, with training approval
explicitly false. Incomplete drafts are counted and excluded. Pair checksums are
verified; a changed working image or label stops export. The manifest is the last
commit marker. Interrupted folders without it are incomplete, never publishable.

Export may snapshot unchanged imported polygons or upgrade a legacy revision; the
active editor reloads its new committed base afterward. **Open Labeled Dataset
Folder** opens that source's `datasets/working/<dataset-id>/` folder. Export is
manual; saving never recopies the full dataset. No publishing/training action is
implemented. A future publication gate must enforce all independent review,
semantic, family leakage, split, license and quarantine decisions.

Sessions remain private under
`annotations/.local-session/<machine-user-hash>/<manifest-path-hash>/s*.json`.
Do not commit sessions, working data, import caches, images, labels or local logs.
