# Annotator V1.5 polygon resizing

Select an editable polygon. Eight dark square handles appear on a cyan selection
rectangle, offset 12 display pixels from the polygon bounds. Round dots remain
the individual vertex editing controls. Ctrl+click still cycles overlapping objects.

Corner handles scale both axes, keeping the opposite corner anchored. Side
handles scale one axis with the opposite edge anchored. Every vertex is transformed
from its original normalized-image bounding box; a side drag never translates the
whole polygon. Zoom and pan affect only the screen-to-image delta conversion.
Changing canvas size or using Fit during a resize cancels the uncommitted gesture.

The editor previews geometry without changing the revision. Releasing a valid drag
creates one EditSession change: Ctrl+Z restores the complete prior geometry and
Ctrl+Y reapplies it. Escape/capture loss cancels the preview. Ctrl+S commits through
the existing JSON revision and checksum-verified YOLO label mechanism.

`PolygonResize.TryTransform` rejects nonfinite coordinates, invalid source polygons,
negative/crossing scales, out-of-image bounds and degenerate output. Configurable
minimum changed-axis dimensions default to two original image pixels. An invalid
pointer position retains the last valid preview and reports the restriction.
Only the selected instance's editable points change. IDs, class, component groups,
source boxes and original SAM raster metadata remain provenance. Editing clears
the desktop human-review marker as before; quarantine and training gates remain.

The Core suite verifies proportional coordinates, anchored bounds, all eight
handles and unsafe inputs. V1.5 Avalonia tests use routed pointer events for every
handle, transient previews, one-step Undo/Redo, zoom/pan, invalid drags and saved
pair recovery. These are distinct from native Windows mouse acceptance checks.
