# Annotator V1.5.1: automatic draft saving

Navigation no longer asks “Save Draft before leaving this image?”. Previously,
`RequestOpen` invoked the modal `ConfirmSave` whenever EditSession was dirty.
All UI image transitions now await the shared `SavePendingAsync` gate. Next/Previous,
arrow keys, sidebar selection, queue jumps and filter/search transitions use that
path. Clean navigation creates no revision. A filter with no matching image keeps
the current image open. Search-driven transitions preserve the search field's focus.

Close Dataset and normal application window closure also await automatic draft
save. Closing a dataset still writes the V1.5 durable close marker and preserves
its resume journal, sources, revisions, exports and registry. To switch datasets,
close the current dataset first; datasets are never merged.

## Storage and safety

`WorkspaceViewModel.SaveAsync` and manual `Save` use the same RevisionStore,
source-hold policy, completion logic and failure handling. The worker receives
a copied ImageRecord with stable source identity, image path, instance identities
and provenance. It never mutates live UI geometry. Only after the atomic JSON
commit succeeds does EditSession adopt the committed record and saved baseline.
Its existing Undo/Redo stacks remain intact. Undo metadata uses the latest revision
as before. Navigating to another image opens its latest valid disk revision and
starts that image's independent history.

Automatic saving writes versioned JSON to
`annotations/desktop-review/<SHA256-of-source-identity>/vNNNNNNNN.json` in the
selected workspace. The JSON remains authoritative. Complete valid working YOLO
labels and byte-exact images retain the V1.5 checksum-bound output under
`datasets/working/labeled-output/<dataset-id>/`. Incomplete annotations remain
recoverable JSON drafts without misleading complete TXT output. Save never marks
human review, correction or training approval automatically; split/quarantine
guards remain independent. Old immutable revisions are preserved.

While a save is in progress, the UI disables editing/navigation and rejects
overlapping navigation requests. The model also blocks mutation/open/unload during
the background write. Keys pressed during that short interval are not queued.
One image's data cannot be written under the next image's identity.

An unfinished drawing or captured pointer gesture must be finished or canceled
before navigation/closure. It is not silently discarded or promoted to a completed
polygon. No source files or previous revisions are deleted.

## Toolbar and errors

The top-right indicator shows Saved, Unsaved changes, Saving..., Auto-saved ✓,
or Save failed. Auto-saved appears only after persistence succeeds, lasts about two
seconds, then reflects the new image's state. A new edit or failure takes precedence.
Revision/time or the failure detail is available in its tooltip. Manual Ctrl+S and
Save Draft remain available and do not navigate.

On failure, the current image, geometry, revision baseline and dirty state stay
in memory; navigation/normal closure is canceled. Retry Save appears next to Save
Draft. Retry after fixing a write-permission/lock problem, or continue editing.
The canceled destination is not silently retried. Concurrent-writer conflicts
remain conflicts; Retry never overwrites another writer's newer revision.
Forced process termination or power loss cannot persist unsaved in-memory work;
the previous valid atomic revision remains recoverable.

## Build and verification

From the Detector root, `tools/annotator-desktop/run.ps1 -BuildOnly` keeps the
developer launcher functional. Run the new suite with:

```powershell
dotnet tools/annotator-desktop/.runtime/bin/Annotator.dll --workspace (Get-Location).Path --synthetic-v151-ui-tests
```

Use `tools/annotator-desktop/publish.ps1` to produce a new exclusive
`.runtime/releases/v1.5.1-win-x64-<id>/app/LukkoTumboAnnotator.exe` and ZIP.
Keep the complete app folder together; ordinary double-click launch needs neither
PowerShell nor installed .NET. Packages contain no dataset, model or user revision.
MobileSAM remains optional and uses only the prepared local workspace runtime.
The build is unsigned. Existing release folders are not overwritten.

The V1.5.1 suite exercises routed keyboard/sidebar/filter/queue events, toolbar
states, unchanged saves, multi-instance and deletion persistence, Undo/Redo,
writer locks, concurrent revisions, rapid requests, close/restart and Window.Closing.
Core tests separately cover interrupted atomic writes and previous-revision recovery.
These are automated Avalonia events, distinct from Windows SendInput and physical
user acceptance. The Detector status report records final counts and exact EXE path.

Manual acceptance: resize/edit a polygon, press Right without Ctrl+S, return Left
and verify geometry; repeat with sidebar/filters. Delete an unwanted polygon and
verify it remains deleted after restart. Close a dirty dataset and application
without a confirmation dialog. Verify Saved/Saving/Auto-saved status, Undo/Redo,
target classes and source holds on representative real data and your normal DPI.
