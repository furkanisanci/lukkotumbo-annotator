# Main project integration contract v1

The C# repository owns editor/workflow/atomic revision source. The detector repository owns Python, datasets, models, training and SAM inference. The main repository pins an exact annotator commit as a submodule; do not maintain another divergent source copy.

The launcher takes -MainRoot (relative to this checkout or explicit path) and -Manifest (relative to that workspace). In nested submodule placement it discovers main using ../../scripts/annotator_sam_job.py. The application receives --workspace and sets its process working directory before loading models/configuration. No machine username is embedded.

Required workspace inputs: configs/annotation_classes.json; schema-v1 manifest with project-relative image/source_annotation; immutable original_annotation and source identities. Allowed workspace outputs remain annotations/desktop-review/<SHA256(dataset_source + ':' + source_image_id)>/vNNNNNNNN.json and .runtime/annotator-jobs/. Reparse/traversal/device path restrictions remain in Core/PathPolicy. Raw human decisions are independent of technical holds. Manifest path rebasing must preserve source identity and original annotation.

SAM CLI: main .venv/Scripts/python.exe -B scripts/annotator_sam_job.py --request <relative request.json> --output <relative result.json>, cwd main. Request schema: job_id (32 lowercase hex), image, source_image_id, class_id 0/1, pixel box [x1,y1,x2,y2], device. Result must match job/image/class and review_status pending_review; polygon_points must pass topology checks. Timeout is three minutes. Python is not duplicated in this repository and the runtime guard is not disabled. No network service or old four-class model is used.

Main datasets and review files are transferred/setup separately according to main/docs/DATASET_SETUP.md. Source-only clone can build/test/demo without them; it cannot perform real inference or reproduce user geometry without the matching image/source annotation files. Main review-history JSON is a portable snapshot, not an image dataset. Restore is explicit and refuses existing revision conflicts.

Concurrency: allocate different source identities/families to annotators. Current numeric revision names can collide across machines. Preserve both branch versions and resolve with a new explicit revision; never last-write-wins. Source holds cannot be cleared by moving repositories.
