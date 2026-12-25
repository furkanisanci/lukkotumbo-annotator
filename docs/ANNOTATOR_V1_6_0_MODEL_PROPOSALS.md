# Annotator V1.6.0: Model proposals

The program proposes masks with YOLO and SAM. **No proposal becomes a label until you accept it.** Arrow keys, Ctrl+S, Save Draft,
closing, Export working and Reconcile never turn proposals into labels.

Button names below match the English interface of V1.7.0.

## Setup

1. Select the Detector folder with Dataset → MobileSAM backend (needed only once).
2. Models come from the `models\` folder inside Detector. Each `.pt` file needs a `.json` file with the same name next to it.
   Required fields: `dosya`, `sha256`, `sinif_sirasi`, `imgsz`. A model with a missing field or a wrong SHA256 is not loaded.
3. If exactly one model has `"demo_modeli": true`, it is selected at startup. With none or several, you choose.

## Creating proposals

Use the **Model proposals** section on the right.

| Setting | Meaning |
|---|---|
| A: Existing boxes + SAM | SAM mask for boxes that have no polygon |
| B: YOLO + SAM | YOLO finds the object, SAM makes a mask for the same box |
| pothole / speed_bump | Threshold per class. Defaults are 0.15 and 0.25. Rule: score > threshold |
| Use demo thresholds | Loads the values from the model JSON and does not change the file |
| Labeling thresholds | Returns to the defaults |

- **This image:** only the open image. **Whole dataset:** starts at once and runs in the background; you can keep labeling meanwhile.
- The first image is slow because the models are loading.
- When a job stopped with **Cancel** or left unfinished is started again, work already done for the same model, the same two thresholds and the same image is skipped.
- A YOLO result that overlaps an existing object or box of the same class by half or more is not proposed (IoU ≥ 0.5).
- Raising a threshold hides low-score proposals. After lowering a threshold, run again to get new results.

## Deciding

Proposals are pink with dashed lines and show their source and score. In the list on the left, `[3]` means three pending proposals.

| Key | Action |
|---|---|
| A | Accept the selected proposal |
| X | Reject the selected proposal. The source box stays |
| M | Switch between the SAM and YOLO polygons |
| Shift+A | Accept all proposals in this image only |
| Shift+X | Reject and also remove the empty source box |
| Ctrl+Z / Ctrl+Y | Undo / redo the decision |

- Accepting a box proposal adds no new object; it fills the polygon of that box.
- Correct the shape with its vertices after accepting. Model information is kept and `human_edited` is set.
- Shortcuts do nothing while you are typing in a text box.
- The **Pending proposals** filter shows only images that wait for a decision. V1.7.0 hides the filter; use the `[n]` marks in the list.
- Rejecting every proposal does not make an image negative. Only **No target objects** does.
- After changing the model, only YOLO proposals of the selected model are shown. Box + SAM proposals do not depend on the YOLO model and are always shown.
- Results of "SAM: draw box" and "SAM: selected object" are proposals too. If the selected object already has a polygon, accepting replaces it. V1.7.0 hides these two buttons.

## Protected images (optional)

To keep models away from your own test images, add `configs\protected_images.json` to the workspace.
YOLO and SAM do not run on the listed images. The format is a list of SHA256 values:

```json
["64-character SHA256", "..."]
```

Without a list the program works normally. If the list is damaged, the program says so and runs no model on any image until it is fixed.

## Files

- Proposals: `annotations\model-proposals\`. Accept and reject decisions are stored in the image's own record, not here.
- Each proposal holds the image, YOLO and SAM SHA256 values, the scores, the threshold, both polygons and the converter version.
- On the Detector side: `scripts\annotator_model_worker.py`, `sam_geometry_v3.py`, `sam_raster_job_v3.py`.
- Temporary image copy: Detector `.runtime\annotator-jobs\`. One file per session, overwritten for each image.

## Troubleshooting

- If one image fails, the job continues and the image is retried on the next run. Five failures in a row stop the job.
- If the model worker crashes, it restarts by itself. It closes when the Annotator closes.
- If you open the workspace with an older version, accepted labels are visible and pending proposals are not.

For workspaces, sessions and moving data, see `docs/ANNOTATOR_V1_5_4_WORKSPACE.md` in the source.
