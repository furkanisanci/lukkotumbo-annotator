# Annotator V1.2 session recovery

Private entries live at `annotations/.local-session/<machine-user-hash>/<manifest-path-hash>/s<UTC-ticks>-<GUID>.json` in the selected workspace. Workspace/profile/manifest separate sessions. Source code embeds no Windows username or absolute workspace path. Reordering a manifest preserves its session; renaming/moving it intentionally creates a separate session.

State includes canonical manifest fingerprint (sorted source identities, paths, original annotations/format and declared image checksum), last viewed identity, last saved identity/version, last completed identity, filter/search/order/queue, safe overlay preferences, unsaved-work marker and timestamp. Completed means explicit approved_for_training; viewing, drafts and human review do not advance it. The last-saved pointer records this session's successful save; current geometry/revision always comes from validated disk history.

Position/save/preference/dirty changes write small immutable entries, flushed and atomically moved. No clean-exit callback is required. .pending entries are ignored; corrupt newest entries fall back to prior valid entries with a warning. Journals are append-only and are not automatically pruned in this release. The whole dataset manifest is never rewritten during navigation/save.

Opening the same manifest automatically resolves last_viewed_identity in an identity dictionary. A changed fingerprint warns and resolves identity again instead of trusting a numeric index. Latest valid revisions and source holds are restored. Missing/removed images warn and fall back to an available source; none available leaves an empty canvas. Failed decoding preserves a previous usable bitmap. Resume Last Session and Start from Beginning are explicit controls. Sorting/filtering never changes source identity; a restored source can be outside the visible filter, with actual dataset position still shown.

Crash recovery restores only successfully committed geometry. HadUnsavedChanges warns that prior edits/unfinished tools were not saved. No autosave polygon is silently promoted. Normal dirty navigation/close offers Save Draft or Cancel. Active drawing/dragging must finish or cancel before navigation/save.

Next Pending / Next SAM Failed / Next Needs Correction wrap once across identities and retain dirty navigation protection. SAM status describes original model evidence; manual correction does not rewrite old masks or metrics. Geometry-valid is not human-approved. Correction, quarantine and reviewed are orthogonal filters. Record/group counts are labeled separately; metadata groups do not prove independent scenes.

Large manifests prepare on a worker and publish one UI snapshot. Only matching local revision folders are read at startup; source images load on demand. Shared path ancestors are not repeatedly queried for every manifest declaration; actual file access always uses the full path policy. Save changes one source revision/TXT and small session state; progress uses in-memory summaries.

## User acceptance still required

1. Open the V1.2 M2-1C handoff. Inspect 01/04/07, seven failures and the 06/07 family warning. Toggle raw mask and polygon independently.
2. Select a failed source bbox, draw a polygon (N, vertices, Enter), Ctrl+S. Verify Saved, real JSON path and TXT path or explicit incomplete status if other prompts remain.
3. Navigate elsewhere, close/reopen the same manifest: verify last viewed identity and exact saved geometry/revision, even when viewed and saved differ.
4. Repeat with filter/order changes; exercise Resume, Start from Beginning, queue jumps, arrows, text focus, Undo/Redo, zoom/pan and vertex edits.
5. In an isolated throwaway workspace, force-close with an unsaved edit. Reopen: only saved geometry returns with an unsaved warning. Do not corrupt real human history for testing.
6. Confirm Draft, Mark human reviewed and Mark corrected do not clear split quarantine or automatically approve training data.

Automated Avalonia checks use generated fixtures, editor methods and routed events in real control/render trees. They are not native OS mouse/keyboard acceptance. Live V1.2 acceptance remains NOT VERIFIED until the user performs these steps.
