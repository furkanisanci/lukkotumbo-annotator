# Annotator setup

Source development requires Windows and .NET SDK 10.0 (validated with 10.0.301). For self-contained manual use, see [portable release](PORTABLE_RELEASE.md). The launcher disables SDK telemetry and HTTPS development-certificate generation and uses .runtime for CLI, NuGet, temp and output files. It preserves existing files. NuGet.Config pins the official package source; project files pin Avalonia 12.0.5 and CommunityToolkit.Mvvm 8.4.1.

Run run.ps1 -BuildOnly, -Tests, -UiTests, -V12Tests and -Demo from this checkout. No Python, CUDA, dataset or model is needed for build, 47 pure Core checks, 28 existing synthetic UI checks and 30 V1.2 persistence/session UI checks. Integrated Core mode adds two real-data checks. Synthetic images are generated, not copied road images. Offline use requires restored packages; first restore needs package access. See ANNOTATOR_V1_2_STORAGE.md and ANNOTATOR_V1_2_RESUME.md for save/restart semantics and required manual acceptance.

For actual work, select a main workspace containing configs/annotation_classes.json and a schema-v1 desktop manifest, then supply -MainRoot and optionally -Manifest. Paths inside the manifest are workspace-relative, never relative to the C# repository. Integration tests require manually transferred datasets and prepared manifests. The SAM bridge additionally requires the main local .venv and models/mobile_sam.pt.

The data-free test entry point is -UiTests. -UiTests -Integration uses local source data and isolated output copies; it does not approve production annotations. Build success is not a claim of native pointer/keyboard acceptance. Existing V1.1 manual acceptance was reported by the user; migration validates the programmatic tests separately.

Source migration initially copied and hash-verified all 18 original source/config/doc files, retaining the original directory until remote and backup verification. Portability changes are limited to launcher/workspace selection, standalone test separation and generated fixtures; polygon and SAM geometry algorithms were not changed.
