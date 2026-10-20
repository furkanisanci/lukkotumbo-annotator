# Annotator V1.2 persistent storage

All paths are relative to the selected main workspace. The annotator submodule owns editor/persistence implementation; detector owns datasets, Python SAM, training and final publishing. It requires no second dataset copy.

## Ctrl+S

A changed draft creates `annotations/desktop-review/<SHA256(dataset_source + ':' + source_image_id)>/vNNNNNNNN.json`. Inspector shows the exact path and Saved · revision N. Reviewer is optional for a draft; clean save creates no revision. Failure shows Save failed and retains dirty state. Finish polygon drawing with Enter before saving.

The existing Polygon.WriteSegmentation serializes all valid instances with round-trip double precision to `datasets/working/labels/<identity-hash>/vNNNNNNNN.txt`. JSON contains working_export: state, exact label_path, SHA256, revision, instance_count and is_training_export=false. Unfinished detection prompts produce JSON-only drafts with an explicit incomplete export reason; no misleading partial TXT. Empty TXT requires an explicit negative record. Old revisions without export metadata remain readable, labeled legacy/not exported; clean saves do not rewrite them.

Resolve current working labels through the latest valid JSON's pointer, never by globbing the highest TXT. Source images/labels are never overwritten. Working TXT is a persistence derivative, not the detector's signed training publication. Existing publish_reviewed.py remains unchanged and is not called by Save Draft.

## Atomicity and conflicts

An exclusive per-source writer.lock (FileShare.None) and optimistic base annotation_version check prevent silent last-write-wins. A stale editor gets RevisionConflictException and keeps dirty edits. Reconcile deliberately; Undo to its clean opened baseline allows navigation/reload. Cross-machine Git revision collisions still require explicit reconciliation preserving both versions.

TXT is exclusively created, flushed and moved first. JSON is created as a unique .pending file, flushed, then moved with overwrite=false LAST: it is the authoritative commit. TXT failure commits no JSON. JSON failure may leave orphan TXT/.pending files, which are retained, ignored as commits, and skipped when reserving the next version. Versions may have gaps. On reload, a committed pair's revision/path/checksum/exact polygon text must agree; a corrupt newest pair falls back to a prior valid revision. No history deletion or cleanup occurs.

Session-write failure is reported separately from an already committed annotation. Raw path writes are denied. Actual access checks traversal, device names, project boundaries and reparse ancestors. Manifest declarations are checked lexically in bulk; actual image access also verifies supplied image_sha256. A renamed source or changed source annotation/hash cannot silently reuse an incompatible revision.

## Review and sharing

Draft saved, model geometry/fidelity, human reviewed, geometry corrected, approved and quarantine are separate. Mark human reviewed explicitly sets desktop_human_reviewed/timestamp; Ctrl+S persists it. It never changes imported raw human decisions or clears holds. Geometry/class edits invalidate that desktop mark; Undo can restore it. Mark corrected requires actual geometry change and is not semantic approval. Source rejection, quarantine, correction and unfinished-instance approval gates remain.

Original SAM masks/metrics remain attached through manual edits/restarts and are labeled original, not recomputed. Source family warnings are re-applied when older drafts load. No proposal is automatically approved.

Versioned review records and paired TXT may be deliberately transferred under the detector's annotation contract. Session journals are private and ignored by annotations/ in both Git repositories. Never automatically publish datasets, models, sessions or caches. The editor performs no Git changes.
