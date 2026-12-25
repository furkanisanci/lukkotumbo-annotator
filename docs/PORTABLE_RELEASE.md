# Annotator portable Windows releases

For V1.5.4 and later workspace setup, see the [V1.5.4 workspace guide](ANNOTATOR_V1_5_4_WORKSPACE.md).
V1.6.0 adds model proposals; see the [model proposals guide](ANNOTATOR_V1_6_0_MODEL_PROPOSALS.md).

## Historical instructions for V1.5.1

Download the ZIP and its matching .sha256 file from the private Annotator
releases. Compare the SHA256 before extracting.

```powershell
Get-FileHash .\LukkoTumboAnnotator-v1.5.1-win-x64.zip -Algorithm SHA256
Get-Content .\LukkoTumboAnnotator-v1.5.1-win-x64.zip.sha256
```

Extract the entire ZIP into a new writable folder and double-click
`app/LukkoTumboAnnotator.exe`. Keep the complete app folder together. Manual
folder/ZIP import, labeling, saving and working export work offline without
Python, a Detector checkout or installed .NET. The package is unsigned and
contains the dependency notices. Share it only with authorized collaborators.

Outside Detector the default workspace is `app/Data`. Use **Dataset >
Workspace / MobileSAM setup** to select a separate local workspace for the next
launch. Put input folders or ZIPs in that workspace's `datasets/raw` if the
sibling-path protection rejects their current location. Keep the workspace
when upgrading and select it from the new extracted app. Use **Resume** or the
registered dataset menu to reopen saved progress.

MobileSAM is optional. Select a prepared Detector workspace with the compatible
local Python/PyTorch runtime, Detector bridge scripts and verified MobileSAM
weights. The package includes no Python runtime, model, dataset or user record.

## Build from source

Use the source commit and .NET SDK listed in `build-metadata.json`, then run
`powershell -NoProfile -File .\publish.ps1` from the Annotator checkout. The script
produces a versioned ZIP in `.runtime/releases/`, a separate SHA256 file, a file
manifest for the complete app and the resolved dependency versions and hashes.
Compare dependency metadata when rebuilding. ZIP timestamps and build paths can
vary, so the file checksum authenticates the particular distributed ZIP.

For the local V1.5.2 candidate, use the [workspace upgrade instructions](ANNOTATOR_V1_5_2_OUTPUT_SYNC.md).
