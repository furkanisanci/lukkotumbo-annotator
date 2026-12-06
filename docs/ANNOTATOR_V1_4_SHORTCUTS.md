# Annotator V1.4 shortcuts and undo

| Context / shortcut | Behavior |
|---|---|
| N | Start a polygon on the current image |
| Enter / click first vertex | Close a valid polygon; creation is one history step |
| Ctrl+Z while drawing | Remove the last draft vertex; never silently ignore the shortcut |
| Ctrl+Y / Ctrl+Shift+Z while drawing | Restore a removed draft vertex |
| Escape | Cancel the active tool without committing its preview |
| Ctrl+Z outside text inputs | Undo the last real annotation change on this image |
| Ctrl+Y / Ctrl+Shift+Z | Redo the last undone annotation change |
| Ctrl+Z/Y inside a TextBox | Native text undo/redo; polygons remain untouched |
| Ctrl+S, including text focus | Persist a draft; reviewer is optional |
| Backspace / Delete outside inputs | Remove only the selected polygon; Undo restores it |
| Backspace / Delete inside text | Normal text editing |
| Left / Right outside inputs | Previous / next visible image; dirty navigation asks to save |
| F | Fit image |
| O | Toggle polygon fill; selected handles remain visible |
| 1 / 2 | Choose target class and apply to selected instance |
| Ctrl+click | Cycle overlapping selection candidates |
| Shift+click selected boundary | Insert a valid vertex |
| Alt+click selected vertex | Remove it while keeping at least three vertices |
| Right/middle drag / wheel | Pan / zoom |

Undo/redo buttons show the active editor's available history. Completed drags
commit once, on release. Pointer movement must exceed two logical screen pixels
from the press point to become a vertex drag; near-vertex clicks, capture jitter
and zero-motion releases cannot manufacture invisible geometry undo steps.
No-op class/geometry edits do not enter history or invalidate redo. A real new
edit invalidates redo. Pending drawing redo is separate from committed geometry
redo; cancel the empty drawing tool before redoing a committed operation.

The confirmed V1.3 defects were an unconditional early return while the editor
was interacting (so Ctrl+Z never reached an unfinished polygon), and snapshots
being pushed even for unchanged geometry. Real OS input also exposed tiny capture
coordinate differences, addressed by the drag threshold. Shortcuts now dispatch
at the active window in tunnel routing, with handled-event deduplication and a
TextBox focus guard. Flyout/developer-path handlers remain compatible. No generic
window KeyBinding steals text-editing undo.

Saving retains the immutable committed JSON/TXT history and resets the dirty
baseline. Subsequent undo can return to that baseline without overwriting its
files. Changing image creates a fresh EditSession; undo cannot reach another
image. Restart recovers disk revisions and source identities, not process-local
undo stacks. Incomplete drafts, source deletion resolution, quarantine, human
review and training approval remain independent gates.

Developer regression command from the main workspace:

```powershell
.\tools\annotator-desktop\run.ps1 -BuildOnly
dotnet .\tools\annotator-desktop\.runtime\bin\Annotator.dll --workspace . --synthetic-v14-ui-tests
```

The V1.4 suite uses generated data, window-routed keyboard events and pointer
events. It is distinct from Computer Use Windows SendInput tests on the published
EXE, and both are distinct from a human physically using their own keyboard.
User physical-device acceptance remains required; see the main project's V1.4
manual acceptance report.
