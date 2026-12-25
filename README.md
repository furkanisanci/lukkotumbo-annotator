# LukkoTumbo Annotator V1.5.3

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

Ctrl+S saves a draft even with text focus; reviewer is optional for draft and required for approval. A successful atomic write shows Saved / revision / time; clean save creates no revision; failure retains dirty state. Arrows browse the filtered list when focus is outside input controls. F fits, N starts a polygon, Escape cancels, Ctrl+Z/Y undo/redo, Delete removes a selected instance. Navigation and regular closure wait for automatic draft saving. A failed save keeps edits and blocks navigation. MobileSAM / display contains overlays and mask opacity.

Only 0:pothole and 1:speed_bump are supported. Source data is never overwritten. Draft is not approval; quarantine, rejection and correction holds remain independent of human review. There is no training, publication or remote sync service.

See [setup](docs/ANNOTATOR_SETUP.md), [portable release](docs/PORTABLE_RELEASE.md) and [Detector integration](docs/MAIN_PROJECT_INTEGRATION.md). Distribution authority was confirmed by the project owner; see NOTICE.md. Third-party package licenses remain separate.

V1.2 adds persistent source-identity Resume Last Session, separate viewed/saved/completed positions, review queues/progress, explicit human-review marking and revision conflicts. Changed drafts create immutable JSON revisions. Complete valid geometry also produces a checksum-bound working YOLO TXT for that revision; unfinished prompts remain JSON-only. Working labels are not published training data. Raw source files are never overwritten.

Session entries stay private under the selected workspace's ignored annotations/.local-session. Restart resolves source identity and loads the latest valid disk revision; crash-time unsaved polygons are never silently promoted. Resume and Start from Beginning are visible controls. See [storage](docs/ANNOTATOR_V1_2_STORAGE.md) and [resume/manual acceptance](docs/ANNOTATOR_V1_2_RESUME.md). Native V1.2 acceptance remains NOT VERIFIED until the user tests it.

Use -V12Tests for generated session/persistence UI fixtures, and -SamPilotTests -Manifest <workspace-relative pilot manifest> to inspect existing pilot evidence without inference. Core tests: 47 data-free, 49 integrated; existing V1.1 UI: 28; new V1.2 UI: 30. Repeated runs are not additional distinct checks. Recovery also has an owned-worker forced termination/fresh-process test.

V1.3 adds edge/vertex/interior polygon selection, Ctrl+click overlap cycling, Backspace removal with retained provenance, native dataset pickers and explicit class mapping, a virtualized source-class-filtered sidebar, dataset-specific working image/label collections and portable working exports. See [editing](docs/ANNOTATOR_V1_3_EDITING.md), [dataset import](docs/ANNOTATOR_V1_3_DATASET_IMPORT.md) and [export](docs/ANNOTATOR_V1_3_EXPORT.md). Run `-V13Tests` for 36 generated UI/import/large-list checks. Core now has 57 data-free or 59 integrated checks. Native selection, drag, undo/redo and draft save were exercised on generated fixtures; user acceptance and native picker acceptance remain pending.

V1.4 provides a self-contained Windows x64 portable EXE. Double-click `app/LukkoTumboAnnotator.exe` in the extracted release; ordinary startup needs no PowerShell, arguments or installed .NET. Manual folder/YOLO/ZIP import and annotation work without Python; MobileSAM remains an optional prepared Detector integration. The developer `run.ps1` is unchanged. Build a new exclusive package with `publish.ps1`. See [EXE release](docs/ANNOTATOR_V1_4_EXE_RELEASE.md), [UI inventory](docs/ANNOTATOR_V1_4_UI_SIMPLIFICATION.md), and [shortcuts](docs/ANNOTATOR_V1_4_SHORTCUTS.md). V1.4 fixes in-progress drawing Undo, no-op snapshots and near-vertex capture jitter, with window-level dispatch and context-aware history buttons. Current Core checks: 59 data-free / 61 integrated; V1.4 UI suite: 46. Earlier counts above describe prior versions. Windows OS-input simulation and published-EXE tests are separate from physical user acceptance, which remains pending.

V1.5 adds eight anchored polygon resize handles, one-step resize Undo/Redo, mapping-free image folder/ZIP import, optional dropdown-based source mapping, exactly one active dataset and non-destructive Close Dataset with durable restart behavior. Complete saved pairs share `datasets/working/labeled-output/`. See [resizing](docs/ANNOTATOR_V1_5_POLYGON_RESIZE.md) and [dataset workflow / EXE](docs/ANNOTATOR_V1_5_DATASET_WORKFLOW.md). Core: 76 data-free / 78 integrated checks; new V1.5 routed UI suite: 51, including the real Farzad ZIP when available. Current Detector status and manual acceptance reports identify native Windows checks and remaining physical-user checks.

V1.5.1 replaces successful navigation/closure save confirmations with automatic draft persistence through the existing atomic revision store. The top-right indicator shows Saved / Unsaved changes / Saving... / Auto-saved ✓ / Save failed, with Retry Save on failure. Failed or conflicting writes retain the active image and edits. Ctrl+S and per-image Undo/Redo remain available. See [automatic saving](docs/ANNOTATOR_V1_5_1_AUTOSAVE.md). Current integrated Core: 79; new V1.5.1 UI: 36 checks. Earlier version counts describe their historical suites.

V1.5.2 synchronizes a single current image/TXT pair on manual save or navigation. See the [output and team upgrade guide](docs/ANNOTATOR_V1_5_2_OUTPUT_SYNC.md).

V1.5.3 saves unchanged eligible source polygons on Ctrl+S, Save Draft or navigation. See the [save and upgrade guide](docs/ANNOTATOR_V1_5_3_SAVE_BEHAVIOR.md).

V1.6.0 adds YOLO and SAM model proposals that become labels only after a person accepts them. See the [model proposals guide](docs/ANNOTATOR_V1_6_0_MODEL_PROPOSALS.md).

V1.7.0 adds box labels, separate outputs for the two training models and a fully English interface. See the [dual output guide](docs/ANNOTATOR_V1_7_0_DUAL_OUTPUT.md).
