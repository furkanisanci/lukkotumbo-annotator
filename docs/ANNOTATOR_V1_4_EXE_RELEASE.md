# Annotator 1.4.0 portable Windows release

Double-click `app/LukkoTumboAnnotator.exe` after extracting the whole package.
No arguments, PowerShell window or .NET installation are needed for normal
manual annotation. Keep all adjacent native and managed DLLs. The folder-based
self-contained win-x64 publish retains Avalonia/Skia/HarfBuzz assets directly;
single-file extraction and trimming are deliberately disabled. There is no
installer, auto-update, code signing or automatic dependency download.

From the main project root, developers can reproduce a new exclusive package:

```powershell
.\tools\annotator-desktop\publish.ps1
```

Outputs are under the annotator checkout's ignored `.runtime/releases/`, in a
new versioned folder and ZIP. Existing releases are never replaced. The original
`run.ps1` remains the optional development/debug launcher. Release assembly and
file versions are 1.4.0 and 1.4.0.0. No existing project-specific icon was available;
the default apphost icon is retained. This local private build is unsigned.

Inside a prepared Detector checkout, its workspace is detected from the EXE's
ancestors. Outside it, a writable `Data/` folder next to the EXE holds the manual
workspace. Dataset > Workspace / MobileSAM setup selects a different workspace
for the next launch. Paths are relative to the executable when stored; there is
no developer-machine path in code. Preserve the selected workspace and local
workspace settings across upgrades. Do not unzip over an old release/Data folder;
use a new application folder and explicitly select the existing workspace.

Standalone manual import uses a managed .NET adapter for JPG/JPEG/PNG folders,
YOLO detection/polygon labels, safe Roboflow ZIP extraction and self-contained
LukkoTumbo schema-v1 manifests. It accepts common plain YAML names lists/numeric
maps; complex YAML expressions are unsupported. Preview, explicit class mapping,
immutable controlled source copies, stable identities, holds, versioned JSON and
working exports use the existing data architecture. Prepared Detector workspaces
retain their existing Python import adapter and prior dataset identities.

MobileSAM is optional. Its Python interpreter, PyTorch/CUDA, Detector scripts and
licensed local weights are not made self-contained by the EXE and are not bundled.
Choose the already prepared Detector workspace to enable it. File preflight is
shown in the MobileSAM section; actual runtime failures remain explicit when a
proposal is requested. Missing bridge files leave manual editing available and
do not turn an image into an artificial SAM-failure annotation.

All data writes remain in the selected workspace's existing import/review/working/
session paths. No alternate annotation database is introduced. Runtime errors are
shown in status/setup/startup UI and diagnostic files under `.runtime/diagnostics`
next to the executable. Error logs and workspace settings are private runtime
files and must not be added to Git or shared as part of a clean release package.

Distribute only the new ZIP and its accompanying notices/file checksums. No
dataset images, labels, user sessions, model weights or developer caches are
bundled. Existing dependency licenses and the annotator NOTICE remain applicable.
Human acceptance is separate from automated and native input smoke tests.
