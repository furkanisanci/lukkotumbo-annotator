# LukkoTumbo Annotator V1.2

Private offline .NET 10 / Avalonia 12 polygon annotation editor. Preserves the V1 foundation and V1.1 saving, focus-aware keyboard navigation, undo/redo, atomic revision history and human review workflow. No datasets, model weights, runtime caches or build artifacts are distributed here.

From this checkout (Windows, .NET 10 SDK):

```powershell
.\run.ps1 -BuildOnly
.\run.ps1 -Tests
.\run.ps1 -UiTests
.\run.ps1 -V12Tests
.\run.ps1 -Demo
```

First build restores packages from NuGet; application operation is offline. Data-free tests use generated checkerboard images and synthetic records under ignored .runtime. Core data tests explicitly skip without a supplied main workspace. UI tests inject Avalonia routed events in real windows; they are not native OS keyboard automation.

Integrated use from this checkout, with a manually prepared main project:

```powershell
.\run.ps1 -MainRoot ..\lukkotumbo-detector
.\run.ps1 -Tests -Integration -MainRoot ..\lukkotumbo-detector
.\run.ps1 -UiTests -Integration -MainRoot ..\lukkotumbo-detector
.\run.ps1 -SamBridgeTest -MainRoot ..\lukkotumbo-detector
```

When checked out at main/tools/annotator-desktop, the launcher detects the main project by its bridge script. CLI/NuGet/temp/build files stay in this annotator checkout; workspace images, versioned review outputs and SAM jobs stay in the explicitly selected workspace. No links or shared caches are required.

Ctrl+S saves a draft even with text focus; reviewer is optional for draft and required for approval. A successful atomic write shows Saved / revision / time; clean save creates no revision; failure retains dirty state. Arrows browse the filtered list when focus is outside input controls. F fits, N starts a polygon, Escape cancels, Ctrl+Z/Y undo/redo, Delete removes a selected instance. Dirty navigation offers Save Draft or Cancel. View/more contains overlays and mask opacity.

Only 0:pothole and 1:speed_bump are supported. Source data is never overwritten. Draft is not approval; quarantine, rejection and correction holds remain independent of human review. There is no training, publication or remote sync service.

See docs/ANNOTATOR_SETUP.md and docs/MAIN_PROJECT_INTEGRATION.md. Distribution authority was confirmed by the project owner; see NOTICE.md. Third-party package licenses remain separate.

V1.2 adds persistent source-identity Resume Last Session, separate viewed/saved/completed positions, review queues/progress, explicit human-review marking and revision conflicts. Changed drafts create immutable JSON revisions. Complete valid geometry also produces a checksum-bound working YOLO TXT for that revision; unfinished prompts remain JSON-only. Working labels are not published training data. Raw source files are never overwritten.

Session entries stay private under the selected workspace's ignored annotations/.local-session. Restart resolves source identity and loads the latest valid disk revision; crash-time unsaved polygons are never silently promoted. Resume and Start from Beginning are visible controls. See [storage](docs/ANNOTATOR_V1_2_STORAGE.md) and [resume/manual acceptance](docs/ANNOTATOR_V1_2_RESUME.md). Native V1.2 acceptance remains NOT VERIFIED until the user tests it.

Use -V12Tests for generated session/persistence UI fixtures, and -SamPilotTests -Manifest <workspace-relative pilot manifest> to inspect existing pilot evidence without inference. Core tests: 47 data-free, 49 integrated; existing V1.1 UI: 28; new V1.2 UI: 30. Repeated runs are not additional distinct checks. Recovery also has an owned-worker forced termination/fresh-process test.
