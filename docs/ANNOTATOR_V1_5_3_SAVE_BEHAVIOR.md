# Annotator V1.5.3 save behavior

Inspect or edit the current image, then press Right Arrow, Ctrl+S or Save Draft.
Valid imported segmentation polygons are saved even when their coordinates
have never changed and the image has no revision. The same save pipeline also
runs for other navigation actions and normal closure. Opening a dataset does
not save its untouched images in bulk.

Import the supplied segmentation annotations as editable labels when you want
to keep them. In the import preview, enable **Use source annotations as editable
labels** and map the original classes. Use target class **0** for Farzad potholes.
An existing workspace already using editable source polygons can be resumed
without reimporting. Images-only import keeps original annotations as read-only
references until a polygon is present in the editor.

When an image first has eligible output, the app commits a revision and verifies
the matching image, TXT and metadata under
`datasets/working/labeled-output/<dataset-id>/{images,labels,metadata}/`.
An identical verified output reports **Saved — Output already current** and
reuses the existing files and revision. Edits replace the existing label at the
same path. Working output preserves review, correction and quarantine metadata
and does not grant training approval.

Unannotated images and unresolved box prompts produce no empty label. Explicit
negative confirmation is still available. Invalid or incomplete edits remain
recoverable as drafts; unresolved deleted objects and malformed import data
still prevent a partial segmentation export. After a disk error, resolve the
reported problem and use **Retry Save**.

## Upgrade without losing annotations

1. Close the prior version normally and back up the entire workspace, including
   its annotations, sessions, configs, imported sources and working outputs.
2. Verify the SHA256 sidecar and extract the complete V1.5.3 ZIP into a new
   writable folder. Keep the whole `app/` directory, then open
   `app/LukkoTumboAnnotator.exe`.
3. If the previous workspace is elsewhere, select it in **Dataset > Workspace /
   MobileSAM setup**, restart, and use **Resume** or reopen the registered
   dataset. Use the existing workspace rather than importing another copy.
4. To save a previously skipped image, open it and press Right Arrow or Ctrl+S.
   Earlier eligible working outputs and JSON revisions can be reused or repaired
   in place. See the [output and legacy migration guide](ANNOTATOR_V1_5_2_OUTPUT_SYNC.md).

The EXE is unsigned. This package is a local acceptance candidate.

