# HumanXR

**Author:** Othmane Ferrah

HumanXR is a mixed-reality anatomy application for the Meta Quest 3 and 3S. It has two experiences:

1. **BodyParts3D exhibit** — the starting scene. An adult male reference body lies on a bed in a hospital room. Each of the 2,234 structures can be selected and named.
2. **Passthrough anatomy overlay** — the headset camera detects a real person, estimates their pose, and overlays a 3D skeleton, muscles, and organs that follow their movement.

The application is an educational visualization. It does not image the inside of a body, and it is not a medical or diagnostic tool.



## Two modes

The app starts in the BodyParts3D hospital exhibit. The **Passthrough detection** button opens the camera overlay. The **BodyParts3D** button returns to the exhibit. On the Quest, left controller **X** opens passthrough detection from the exhibit and **Y** returns to the exhibit.

| | BodyParts3D exhibit | Passthrough detection |
|---|---|---|
| Scene | `Assets/HumanXR/Scenes/BodyParts3D.unity` | `Assets/HumanXR/Scenes/AnatomyMR.unity` |
| View | Immersive hospital room | Quest color passthrough of the real room |
| Anatomy | BodyParts3D 4.0, 2,234 selectable structures | Rigged BodyParts3D body driven by the detected pose |
| Views | Full human, muscles, skeleton, organs | Skeleton, muscles, organs, combined, movement |

Magic Leap 2 builds use `Assets/HumanXR/Scenes/AnatomyMR_ML2.unity` for the detection scene.

<table>
  <tr>
    <td align="center"><img src="Docs/images/layer_skeleton.png" alt="Skeleton" width="180"><br>Skeleton</td>
    <td align="center"><img src="Docs/images/layer_muscles.png" alt="Muscles" width="180"><br>Muscles</td>
    <td align="center"><img src="Docs/images/layer_skin.png" alt="Skin" width="180"><br>Skin</td>
  </tr>
  <tr>
    <td align="center"><img src="Docs/images/layer_organs.png" alt="Organs" width="180"><br>Organs</td>
    <td align="center"><img src="Docs/images/layer_nervous.png" alt="Nervous system" width="180"><br>Nervous system</td>
    <td align="center"><img src="Docs/images/rig_bones.png" alt="Animation rig" width="180"><br>Animation rig</td>
  </tr>
</table>

BodyParts3D layers used by HumanXR: skeleton, muscles, skin, organs, nervous system, and the 19-bone animation rig.

## Passthrough overlay

The Quest 3S does not provide a full-body skeleton for another person standing in front of the headset. HumanXR estimates that pose itself.

![Real-time pipeline from the headset camera to the anatomy overlay](Docs/images/pipeline.png)

```text
headset camera frame + camera pose
  (Quest: Passthrough Camera API | Magic Leap 2: MLCamera)
  -> letterbox -> YOLO11n-pose ONNX (Unity Inference Engine)
  -> person tracking and explicit person selection
  -> 3D lifting from body proportions and the floor
  -> One Euro smoothing
  -> BodyParts3D body aligned to the person
```

A button appears above each detected person. The wearer chooses who receives the overlay. The anatomy follows walking, arm raises, elbow flexion, and knee raises. Selecting a structure shows its anatomical name, system, and FMA identifier.

### Compact pose model

Pose estimation runs on the headset. The model is Ultralytics **YOLO11n-pose**, exported to ONNX with a fixed **320×320** input.

| | |
|---|---|
| File | `Assets/HumanXR/ML/Models/yolo11n-pose-320.onnx` |
| Parameters | about 2.87 million |
| Keypoints | 17 COCO keypoints per person |
| Runtime | Unity Inference Engine, GPU compute, asynchronous readback |
| Privacy | frames stay in memory on the headset; they are not stored or sent |

Camera images come from the Meta Passthrough Camera API at 1280×960. The camera permission `horizonos.permission.HEADSET_CAMERA` is requested once at startup.

## BodyParts3D exhibit

The body lies on its back on the hospital bed, head on the pillow. It is the BodyParts3D 4.0 adult male reference, baked into the scene with one object per structure. Each structure is simplified separately for the Quest: 2.29 million triangles become about 511,000.

Selecting a structure makes it glow and puts a name card over it with its name, system, FMA id, and a short description. The left-hand panel shows the full entry. Selecting the same structure again clears it. The panel follows the left hand when that hand is tracked, otherwise the left controller.

The right grip cycles the body between four views: full human (skin see-through), muscles (muscles and tendons over the bones), skeleton, and organs (organs, vessels, and nerves). Hidden structures cannot be selected.

The external genitals are covered by a soft, skin-coloured blur. It faces the viewer from every angle and shows in the full human and organs views.

Head look, left-stick walk, and a 30-degree right-stick snap turn move the wearer inside the room.

### Rebuilding the exhibit body

```powershell
uv run --python 3.12 --with numpy --with fast-simplification python Assets/HumanXR/Tools~/decimate_bodyparts3d_quest.py
```

The script writes the simplified meshes to `3d/bodyparts3d_quest/`. Then use these menus:

| Menu | What it does |
|---|---|
| **HumanXR > Exhibit > Bake BodyParts3D Body For Quest** | Bakes the meshes, materials, and prefab into `Assets/HumanXR/Art/BodyParts3D/Baked/` and lays the body on the bed |
| **HumanXR > Exhibit > Lay Body On Bed** | Places the body on the object named `Bed` again after the bed moves |
| **HumanXR > Exhibit > Add Genital Blur** | Creates the blur material and assigns it to the exhibit |

## Requirements

- Unity **6000.0.66f2**, Universal Render Pipeline 17.0.4
- Meta XR Core and MR Utility Kit 210, OpenXR 1.19
- Unity Inference Engine 2.6
- Android, IL2CPP, ARM64 for Quest
- A Quest 3 or 3S with developer mode, for the passthrough camera

The Magic Leap SDK used by the second headset target is `Packages/com.magicleap.unitysdk-2.6.0.tgz`.

## Setup

1. Open the project in Unity 6.
2. **HumanXR > 1. Configure Project for Quest** enables passthrough and Passthrough Camera Access.
3. Switch the build target to Android, then run **Meta > Tools > Project Setup Tool** and apply the required fixes.
4. The pose model is already in `Assets/HumanXR/ML/Models/`. To export it again:

```powershell
python Assets/HumanXR/Tools~/export_pose_model.py
```

In PowerShell, do not use a bash heredoc. The export script writes `yolo11n-pose-320.onnx` into `Assets/HumanXR/ML/Models`.

5. Build and run to the headset. Accept the camera permission prompt.

**HumanXR > Target** switches the project between Meta Quest 3 / 3S and Magic Leap 2. **HumanXR > Build > Current Target (Development APK)** writes `Builds/HumanXR_Quest.apk` or `Builds/HumanXR_ML2.apk`.

### Editor testing

In the detection scene, press Play without a headset. The webcam feeds the same pipeline. Set the webcam field of view in the inspector if the overlay scale looks wrong.

In the exhibit, click a structure to select it and press **G** to change the body view.

| Keyboard (detection scene) | Action |
|---|---|
| C | Calibrate |
| R | Reset calibration and tracking |
| V or 1–5 | View mode |
| T | Switch to the next person |
| D | Debug view |
| Click | Select a structure |
| F9 | Start or stop the CSV tracking log |
| Esc | Return to the exhibit |

## Quest controls

### BodyParts3D exhibit

| Control | Action |
|---|---|
| Left stick | Walk |
| Right stick | Snap turn, 30 degrees |
| Right trigger or right-hand pinch | Select a structure |
| Right grip, or right-hand thumb-to-middle-finger pinch | Cycle full human, muscles, skeleton, organs |
| Passthrough detection button, or left controller X | Open the camera overlay |

### Passthrough detection

| Control | Action |
|---|---|
| Right trigger on a person button | Show or hide the anatomy on that person |
| Right trigger on the body | Select a structure |
| A | Calibrate. The participant stands on the 2 m floor marker in a relaxed A-pose |
| B | Reset calibration and tracking |
| X | View mode: skeleton, muscles, organs, combined, movement |
| Y, or the BodyParts3D button | Return to the exhibit |
| Right stick click | Switch to the next person |
| Left stick click | Debug view |
| Left trigger + Menu | Start or stop the CSV log |

Movement mode highlights muscles that cross a moving joint and shows elbow and knee angles. That highlight is inferred from joint speed. It is not a measurement of muscle activity.

## Project layout

| Path | Contents |
|---|---|
| `Assets/HumanXR/Scripts` | Detection, tracking, reconstruction, anatomy, exhibit, UI |
| `Assets/HumanXR/Scenes` | `BodyParts3D.unity`, `AnatomyMR.unity`, `AnatomyMR_ML2.unity` |
| `Assets/HumanXR/ML/Models` | YOLO11n-pose ONNX model |
| `Assets/HumanXR/Tools~` | Pose-model export and anatomy preparation scripts |
| `Assets/HumanXR/README.md` | Implementation notes |
| `Docs` | Specification, report, and headset captures |

## Limits

- Depth comes from one camera and estimated body proportions. Scale error follows proportion error.
- Torso twist is not recovered. The 17 COCO keypoints do not include fingers, feet, or spinal rotation.
- The anatomy is one adult male reference, scaled to the estimated proportions. It does not match the observed person's real internal anatomy.
- A poster or screen showing a person can produce a false detection.
- The overlay trails real movement by about one inference cycle plus filtering.
- Frame rate and latency on the headset should be read from the in-app HUD during a session.

Camera frames are processed locally. The CSV log stores numbers only.

## Attribution

BodyParts3D, © The Database Center for Life Science, licensed under [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/). Mitsuhashi et al. (2009), *BodyParts3D: 3D structure database for anatomical concepts*, Nucleic Acids Research, doi:[10.1093/nar/gkn613](https://doi.org/10.1093/nar/gkn613). Adaptations: axis conversion, mesh simplification, rigging, and skin weights.

HumanXR is the work of Othmane Ferrah.

YOLO11n-pose is from Ultralytics and is licensed under AGPL-3.0. That license matters if the application is distributed commercially. Academic and educational use is the intended scope of this repository.
