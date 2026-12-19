# Annotator V1.5.2 current YOLO output

Right and Left arrows, Next and Previous, sidebar, filters, queues, Close
Dataset and normal window close wait for the same persistence operation as
Ctrl+S and Save Draft. After the immutable JSON revision is committed, the
app synchronizes the working pair and verifies its SHA256 and receipt.
The status distinguishes output updated, draft saved with pending output,
no changes and failure. On a failure use Retry Save or repeat navigation
after removing the write blocker. When the draft was already committed,
retry repairs that revision without creating another one.

Each output key is derived from the dataset and stable source image ID.
The workspace root comes from the current portable configuration.

```text
annotations/desktop-review/<source-key>/v00000001.json
annotations/.local-session/
datasets/working/labeled-output/<dataset-id>/
  images/<source-key>.<original-extension>
  labels/<source-key>.txt
  metadata/<source-key>.json
datasets/working/legacy-output/
datasets/working/exports/
```

The app reuses an existing image with the same bytes and atomically replaces
the TXT. A receipt records source identity, relative paths, revision, checksums,
review and hold flags. Use only a receipt in state **complete** with matching
hashes for a current pair. **Pending** indicates interrupted synchronization.
**Withdrawn** indicates an incomplete draft removed from the current output.
Derived files can be repaired from eligible saved JSON, and source files and
previous JSON revisions are preserved. Recovery uses a per-source writer lock.
Avoid opening a writable workspace from two processes at once.

Skipping an unedited image creates neither a revision nor an empty label.
Image-only imports stay unannotated until edited. To keep valid imported
polygons unchanged, use **Mark human reviewed** and then
navigate or Save Draft. An empty label requires **Confirm no target
objects** and explicit confirmation. Finite normalized geometry that fails
segmentation validation can remain in editable JSON, with no usable TXT.
Existing correction, quarantine, leakage and training-approval rules remain
part of downstream review. Working output does not approve data for training.

## Upgrade a V1.5.1 portable seat

1. Close V1.5.1 normally. Back up the entire workspace, including
   `annotations/`, `configs/` and `datasets/`. Keep its folder path and contents.
   The default workspace in V1.5.1 was `app/Data` outside Detector.
2. Verify the SHA256 sidecar shipped with the V1.5.2 ZIP. Extract into a fresh
   writable folder and run `app/LukkoTumboAnnotator.exe`. Retain the full
   app folder. Do not copy the new files over a running or old version.
3. In **Dataset > Workspace / MobileSAM setup**, select the existing workspace
   root. Restart and use **Resume** or reopen the registered dataset. Avoid
   reimporting a different subset or mapping if you intend to resume a batch.
4. Save or leave an eligible saved image to reconcile its pair. To repair an
   entire active dataset, run **Export working** after closing pending edits.
   This recovers eligible saved pairs from JSON, preserves V1.5.1 per-revision
   files under `legacy-output/` and puts the optional snapshot in
   `datasets/working/exports/`. Unreviewed, unchanged imports and incomplete
   historical drafts stay out. Use the backup when opening the old executable
   after migration, because V1.5.1 expects its old versioned TXT paths.
5. For delivery, use **Open Labeled Output Folder** before
   closing the active dataset to locate its directory. Close the app, then ZIP the current
   `images/`, `labels/`, and `metadata/` directories after reconciliation.
   Review the receipts for pending, withdrawn or held records. Keep any older
   `exports/` snapshot directories outside the delivery ZIP. Transfer through
   the private team channel and include the assigned dataset/source identity
   and ZIP SHA256. Use [the team handback guide](../../../docs/TEAM_ANNOTATION_GUIDE.md)
   when working from the Detector checkout.

The local portable build remains pending user acceptance. The V1.5.1 private
GitHub release is the latest published release until the V1.5.2 update is approved.

