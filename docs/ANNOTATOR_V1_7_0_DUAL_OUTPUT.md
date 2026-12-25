# LukkoTumbo Annotator V1.7.0

## Labeling

- Select **1: speed_bump** on the right. Press **N** to start drawing and drag the mouse to create the box. Select the box, drag inside it to move it, and use the edge or corner handles to resize it.
- For **0: pothole**, **Polygon** is the default. Press **N**, click the vertices and finish with **Enter**. Choose **Box** to draw only a box. Later you can select the box and complete the same object with **Polygon**.
- **Backspace** removes the selected object. **Ctrl+Z / Ctrl+Y** undo or redo geometry and proposal decisions.
- **Accept** saves the box of a speed_bump proposal. It accepts a pothole proposal in the selected **Polygon / Box** mode. **No target objects** explicitly confirms that neither class is present.
- **Ctrl+S**, **Save Draft** and the **right arrow** use the same save flow. Details of a save error appear in the status line. Moving to the next image is blocked until a failed save is fixed.

## Sharing outputs

**Dataset → Export working** creates current files from the saved revisions. **Open Labeled Output Folder** opens the folder of the active dataset. To share one or more datasets, archive each dataset folder completely.

In the workspace, each dataset is stored under **datasets/working/labeled-output/{dataset-id}**.

- **shared-records/** holds the source identity, revision, group and split information and the paths of both outputs.
- **model-1-mixed/images/{split}** and **model-1-mixed/annotations/{split}** are the Model 1 output. The JSON file holds the identity of every box and the identities linked to real pothole polygons only. An image with only speed bumps contributes to the box target. If any pothole is still only a box, the image is withheld from Model 1.
- **model-2-detection/images/{split}** and **model-2-detection/labels/{split}** are the standard YOLO detection output for Model 2.
- For earlier versions, projections are kept in **images/** and **labels/** at the root. Use the model folders above to prepare training.

## Preparing training

**scripts/train_dual_annotations.py** runs from the Detector root with the existing **.venv**. Use dataset splits that were obtained and verified before running the commands. An existing source split takes priority. Images with an unknown split stay under **unassigned**. The preparation tool stops if the same source image hash or scene family appears in different splits.

- **report** reports the shared test identities from record metadata only.
- **prepare-detection** creates the verified train/val copy and the YOLO **data.yaml** file for Model 2.
- **train-mixed** trains Model 1 with YOLO26 box assignment for both classes and mask loss for potholes only. The loader applies resizing, letterboxing and horizontal flips to the boxes and pothole polygons together. The loss outputs of this training adaptation are specific to Model 1.
- For Model 1 inference, use **load_mixed_predictor** and **predict** from the same module together. The result has a box and a mask for potholes, and a box for speed bumps.

The Windows package contains no Python or model weights. MobileSAM and local model proposals use the existing Detector backend.
