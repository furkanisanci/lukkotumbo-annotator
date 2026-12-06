# Annotator V1.5 dataset workflow and portable EXE

Keep the entire published `app` folder together. Double-click
`app/LukkoTumboAnnotator.exe`; no .NET installation or PowerShell is required.
The prepared Detector workspace is detected from ancestors. Outside that checkout,
the app uses a portable Data folder unless a workspace was explicitly selected.
Dataset > Workspace / MobileSAM setup changes the next launch's workspace.
Manual annotation needs no Python or models; optional SAM requires the prepared
local Detector runtime and weights. The release contains neither datasets nor models.

1. With no active dataset, click **Import Dataset** for a folder, or
   **Dataset > Open ZIP / Manifest** for a ZIP.
2. Inspect the dataset name, readable image count, splits, source label count and
   destination. Default import requires no JSON or class mapping. Source labels,
   original text and parsed rows remain immutable references, not editable targets.
   Unknown source classes are never automatically converted to 0 or 1.
3. Optionally enable editable source annotation import and choose each source
   class's target using the dropdowns. Existing explicitly mapped workspaces remain
   compatible. Matching image identities, checksums and original labels reopen the
   previous registered manifest and its saved progress rather than create a duplicate.
4. Draw/edit polygons, choose **0: pothole** or **1: speed_bump**, Save Draft, Next.
   Imported images are never automatically negative, human-reviewed or approved.
5. **Close Dataset** unloads the sidebar, canvas and current counters. In V1.5.0, unsaved work
   offers Save Draft / Cancel / explicit Discard. An unfinished drawing must be
   completed or explicitly discarded. Closing deletes no files, revisions, sessions,
   exports, source labels or ZIPs. A durable close journal prevents automatic reopen
   next launch. Dataset > registered datasets explicitly reopens saved progress.

Exactly one manifest can be active. Close A before opening/importing B; search,
queues, counters and navigation operate on the active manifest only. A registered
integration manifest can already contain several named sources; V1.5 preserves that
legacy manifest as one workspace and does not split or rewrite it automatically.

Cancel import interrupts controlled copying/managed processing at safe checkpoints.
No canceled partial import becomes active. Private unfinished copy/extraction files
may remain in the controlled import cache; they are not registered as completed
datasets. No automatic cleanup deletes historical files or user work. Cancel in the
preview leaves only the immutable controlled source/inspection audit.

## Shared labeled output

**Dataset > Open Labeled Output Folder** opens `datasets/working/labeled-output/`.
Each stable dataset ID has `images/`, `labels/` and `metadata/`. A complete saved
annotation copies the byte-exact image once. Versioned labels use
`labels/<image-key>/vNNNNNNNN/<image-key>.txt`, matching the image basename.
Use the explicit working export to create a flat image/label bundle when needed.
Do not give the revision tree directly to a training loader.

JSON revisions under `annotations/desktop-review/` remain authoritative. Metadata
receipts point to those commits; an orphan receipt/label before JSON commit is not
a successful saved revision. Incomplete drafts save JSON without misleading TXT.
All working outputs remain separate from training approval, split and quarantine
guards. Old canonical TXT and old working paths remain readable. Opening labeled
output projects verified complete legacy revisions of the active manifest into the
new root without moving, overwriting or deleting older files or rewriting JSON.
Inactive legacy workspaces are projected only when explicitly opened.

For a current build and checksum see [portable release](PORTABLE_RELEASE.md). The historical V1.5.0 publish script created an exclusive GUID-named
`.runtime/releases/v1.5.0-win-x64-...` portable release and ZIP. Packages retain
third-party notices. Builds are unsigned. The release must be tested through its
actual EXE, separately from a successful development build.
