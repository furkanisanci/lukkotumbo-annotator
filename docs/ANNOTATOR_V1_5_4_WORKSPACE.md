# Annotator V1.5.4 portable Windows release

Extract the entire Windows x64 ZIP and launch app/LukkoTumboAnnotator.exe.
Keep the app folder together. The package includes .NET. Use the matching
.sha256 file to verify the ZIP before extracting.

## Workspace and sessions

Use Dataset > Annotation Workspace settings to select an existing workspace.
Windows keeps this preference under %LOCALAPPDATA%/LukkoTumbo/Annotator/settings.json.
A first launch inside Detector discovers Detector/annotator-workspace when it exists.
A fresh standalone installation uses a Workspace folder under the same per-user
settings directory. If the selected folder is unavailable, the app shows a recovery
window and allows you to locate it. Preserve your workspace and settings during upgrades.

The Dataset menu opens the workspace and the active dataset's labeled-output folder.
Close Dataset, choose the registration from Registered datasets, and reopen it to
return to its saved image. To go to the first image, use Start from Beginning.
Annotations and revision histories stay in the workspace. Reimporting equivalent
content reuses an existing registration when the class mapping can be matched.
When several mappings have saved work, select the intended registered manifest.

## MobileSAM

Dataset > MobileSAM backend selects a prepared Detector project. The local Python
environment, bridge script and model weights remain there; the annotation workspace
continues to hold all sessions and outputs. Inference runs for the selected box when
requested. Manual annotation works offline with a standalone workspace.

## Saving

Right Arrow, Left Arrow, Ctrl+S, Save Draft and normal closure use the output
synchronization behavior described in the V1.5.3 saving guide. A complete save writes
one canonical image/TXT pair and a revision. Pending detections needing geometry
keep their revision history. Training approval is a separate workflow.
