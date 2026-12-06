# Annotator V1.3 editing

Run from the independent main workspace:

```powershell
.\tools\annotator-desktop\run.ps1 -Manifest datasets/staging/sam-m21c-review-v12-20261020/desktop-manifest.json
```

Click a polygon interior, edge (6 screen pixels) or vertex (10 screen pixels).
Candidates rank vertex, edge, interior, then empty source box; within a rank the
last drawn instance wins. Ctrl+click cycles overlapping candidates. Empty canvas
deselects. Zoom/pan transforms apply to selection and editing. Selected outlines
and vertex handles remain visible when mask fill is hidden. Raw overlays are
rendered imagery, not a separate input-blocking control.

Drag a selected vertex; release commits one undo step. Invalid geometry is
rejected. Shift+click inserts a vertex on the selected polygon; Alt+click removes
a vertex while retaining at least three. N starts a polygon, Enter closes, Escape
cancels. A selected empty detection prompt receives the drawn polygon; otherwise
a new instance is created. Source detection boxes remain reference metadata.

Backspace and Delete remove only the selected instance. Removed geometry and SAM
references remain in the draft's `deleted_polygons` metadata and older immutable
revisions. Removing a source object creates a correction hold. Working TXT remains
incomplete until the user explicitly confirms removed polygons were extra
components/false proposals. This action does not clear quarantine or approve
training. A source object's disconnected components sharing `component_group_id`
cannot silently become multiple YOLO instances.

Ctrl+Z undoes; Ctrl+Y or Ctrl+Shift+Z redoes. New edits invalidate redo. Geometry,
class, creation, removal and proposal changes use snapshot history. Text fields
keep their own Backspace/Delete/undo behavior. Ctrl+S saves a draft with text focus
too; empty reviewer is allowed for drafts. A clean save creates no revision.
Dirty navigation requires saving or cancellation. The UI never treats a draft or
geometry-valid SAM proposal as human acceptance or training approval.

The sidebar is virtualized and includes all source images, including unlabeled
images. Search, status/SAM filters, source-class filter, sort, previous/next and
review queues work on source identities. Dataset sessions restore viewed/saved/
completed identities separately, plus filters and display preferences. Reordered
manifests resolve identities rather than numeric list positions. Unsaved changes
after a crash are reported; only committed revisions are recovered.

Automated editing checks: `run.ps1 -V13Tests`; persistence checks:
`run.ps1 -V12Tests`. Tests use isolated generated workspaces. Human acceptance is
still required for the actual review decisions and native picker workflow.
