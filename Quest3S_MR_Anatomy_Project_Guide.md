# Mixed-Reality Human Anatomy Overlay on Meta Quest 3S
## Project specification, architecture, and implementation guide

**Project type:** Mixed Reality (MR) / Augmented Reality (AR)  
**Target headset:** Meta Quest 3S  
**Recommended engine:** Unity 6 (or Unity 2022.3 LTS if your course/toolchain requires it)  
**Core experience:** Detect a real person standing in front of the headset wearer, estimate their body pose, and align a 3D anatomical visualization—skeleton, muscles, and organs—to that person's body. When the person moves, the virtual joints and muscle models should follow the movement.

---

## 1. Important feasibility note

This project is feasible as an academic prototype, but it is not a simple “turn on passthrough and attach a skeleton” feature.

The Quest 3S provides:
- Full-colour passthrough.
- Forward-facing RGB camera access through Meta's Passthrough Camera API (PCA), subject to OS, SDK, and permission requirements.
- Environment-depth capabilities for mixed-reality occlusion.
- Head and hand tracking.

The Quest 3S does **not** have the dedicated depth sensor found on Quest 3. Its environment depth is estimated using computer vision/AI. Do not assume that the headset provides a ready-made, accurate full-body skeleton for a *different person standing in front of it*.

The project therefore needs a computer-vision pipeline:
1. Read camera frames using PCA.
2. Detect a person.
3. Estimate 2D/3D body landmarks (pose estimation).
4. Estimate the person's scale and position relative to the headset.
5. Retarget those landmarks to a 3D anatomical rig.
6. Render the skeleton, muscles, and organs in alignment with the person.

**Recommended academic scope:** First achieve a stable upper-body overlay (head, shoulders, elbows, wrists, chest, pelvis). Then extend to hips, knees, ankles and a full-body overlay if camera coverage and pose-estimation quality permit. The headset is worn at head height; the camera view may not see the person's feet or all body parts, especially at close range.

The output is an educational visualization, not a medical scanner or diagnostic system. It cannot see a person's actual internal anatomy. The organs and muscles are generic anatomical models aligned approximately to the person's estimated pose and proportions.

---

## 2. Project objectives

### Main objective
Develop a Quest 3S mixed-reality application that detects a person in front of the headset wearer and displays an articulated anatomical model aligned with the person's visible body.

### Functional objectives
- Show the real environment through passthrough.
- Detect one target person in front of the headset.
- Estimate body landmarks continuously.
- Display a 3D skeleton aligned with the detected body.
- Display clearly differentiated muscle groups.
- Display major organs in anatomically plausible positions.
- Update joint positions and rotations as the person moves.
- Highlight a selected anatomical structure and show its name/information.
- Provide a calibration step and a way to reset alignment.
- Display tracking confidence and warn when the person is partly outside the camera view.

### Non-functional objectives
- Maintain a comfortable, stable frame rate.
- Minimize motion-to-visual-update delay.
- Avoid visible jitter and sudden model jumps.
- Keep the experience safe: the headset wearer must remain aware of the physical room.
- Process camera data locally where possible; do not store or transmit camera frames by default.

---

## 3. User experience

### 3.1 Application flow
1. **Start screen:** Explain camera use and request the required permissions.
2. **Passthrough view:** Show the real room.
3. **Target acquisition:** Ask one person to stand approximately 1.5–2.5 metres in front of the wearer, facing the headset.
4. **Detection:** Draw a subtle outline or landmark overlay around the detected person.
5. **Calibration:** Ask the person to stand upright in a neutral pose (A-pose or relaxed T-pose). Estimate body scale and initial alignment.
6. **Anatomy mode:** Fade in the skeleton, muscles and organs.
7. **Movement mode:** Ask the person to raise/lower arms, rotate shoulders, bend elbows, turn the torso, and perform a shallow squat.
8. **Explore mode:** Let the wearer select a structure to highlight and inspect.
9. **Reset / exit:** Recalibrate or return to the start screen.

### 3.2 Visual modes
Provide separate toggles instead of displaying every anatomical layer at full opacity all the time:

- **Skeleton:** bones, joints and joint labels.
- **Muscular system:** major superficial muscle groups, separated by anatomical region.
- **Organs:** heart, lungs, liver, stomach, kidneys and intestines.
- **Combined:** semi-transparent muscles with skeleton and selected organs.
- **Movement:** joint axes, estimated joint angles and highlighted muscles around the moving joint.

Use distinct but restrained colours and a legend. Do not make every structure glow simultaneously; it becomes visually confusing.

---

## 4. Recommended system architecture

```text
META QUEST 3S
|
+-- Mixed Reality presentation
|   +-- Passthrough layer
|   +-- Anatomical 3D rendering
|   +-- Labels, selection and UI
|
+-- Camera input
|   +-- Meta Passthrough Camera API
|   +-- Camera frames + timestamps
|   +-- Camera intrinsics/extrinsics
|
+-- Computer vision
|   +-- Person detector / person segmentation (optional but useful)
|   +-- 2D human pose estimator
|   +-- Landmark confidence filtering
|   +-- Temporal smoothing
|
+-- Spatial reconstruction
|   +-- Camera-to-world coordinate conversion
|   +-- Approximate depth / scale estimation
|   +-- 3D landmark reconstruction
|   +-- Calibration and body proportions
|
+-- Anatomical animation
|   +-- Skeleton rig
|   +-- Joint rotations
|   +-- Skinned muscle mesh
|   +-- Organ hierarchy
|   +-- Highlight/selection system
|
+-- Performance and safety
    +-- Frame-time monitoring
    +-- Tracking confidence display
    +-- Recalibration / lost-target handling
    +-- Local-only data handling
```

### Suggested data flow

```text
PCA camera frame
    -> resize / normalize
    -> person detection
    -> pose estimation
    -> landmarks + confidence
    -> temporal filtering
    -> camera-space 3D estimate
    -> world-space conversion
    -> body calibration / retargeting
    -> update anatomical rig
    -> render MR overlay
```

Keep the pose-estimation pipeline independent from the anatomical model. This lets you replace the ML model without rebuilding the Unity rig.

---

## 5. Technology choices

### 5.1 Unity and Meta XR
Use:
- Unity 6 or Unity 2022.3 LTS.
- Meta XR All-in-One SDK / Meta XR Core SDK compatible with your chosen Unity version.
- OpenXR as appropriate for the selected Meta integration.
- Mixed Reality Utility Kit (MRUK) where useful.
- Meta Passthrough Camera API through the supported Unity/MRUK camera-access component.
- Meta Environment Depth / Depth API for occlusion where supported and appropriate.

Do not mix arbitrary versions of Meta XR packages. Start from Meta's current Unity PCA sample project and retain its known-compatible package versions.

### 5.2 Camera access
Use the **Passthrough Camera API**, not a screenshot/casting API. PCA is intended to expose forward-facing camera frames for computer vision.

Check the current Meta documentation for:
- Minimum Horizon OS version.
- Supported headset list.
- Runtime camera permission.
- Required Android manifest permission.
- Camera resolution and frame-rate limits.
- Camera intrinsics, extrinsics and timestamp handling.
- Current MRUK component/API names.

Camera frames are sensitive. Request permission clearly and explain the purpose. Avoid recording or uploading images unless the participant explicitly consents.

### 5.3 Pose estimation
Choose one pose-estimation route and benchmark it on the actual headset.

**Route A — On-device inference (preferred if performance is adequate)**
- Export a lightweight human-pose model to ONNX.
- Run it using Unity Sentis (verify operator/model compatibility first).
- Candidate model families to investigate: MoveNet Lightning, a lightweight YOLO pose model, or another compact keypoint model.
- Test model input size, inference time, landmark accuracy and thermal behaviour on Quest 3S.

**Route B — External local workstation inference (fallback)**
- Send camera frames over a private Wi-Fi LAN to a PC running Python/OpenCV and a pose model.
- Return landmarks, confidence values and timestamps to Unity.
- This is easier for experimenting with larger models, but adds network latency and requires a local server.
- Do not make the experience depend on internet access. Keep all traffic on the private LAN.

For a first prototype, a 2D pose model is sufficient to validate detection and joint animation. Accurate 3D body alignment requires depth/scale estimation and calibration; 2D keypoints alone do not reveal true depth.

### 5.4 3D anatomy assets
Use anatomically appropriate, rigged assets with clear licensing:
- A humanoid skeleton with named bones/joints.
- A muscular system with separated muscle groups or a rigged muscular body.
- Major internal organs as separate meshes.
- A consistent coordinate convention and scale.

Prefer models whose skeleton hierarchy is documented and whose meshes can be animated or attached to bones. Check whether the licence permits academic use, modification, redistribution and public demonstration. Do not assume that a model found online is free to use.

---

## 6. The most important technical challenge: mapping a real person to a 3D body

A pose estimator usually returns 2D image coordinates `(u, v)` and confidence scores. Your 3D rig needs 3D positions or rotations in Unity world space.

### 6.1 Coordinate spaces
Keep these spaces explicit:
- **Image space:** pixel coordinates in the camera frame.
- **Camera space:** coordinates relative to the RGB camera.
- **Headset/world space:** Unity world coordinates.
- **Avatar local space:** coordinates relative to the anatomical rig root.

Use the PCA camera intrinsics and extrinsics to transform coordinates correctly. Do not assume that the RGB camera is located exactly at the Unity headset origin.

### 6.2 Depth and scale
Possible sources:
1. Environment depth / Depth API, where available and suitable for the target point.
2. A calibrated known body dimension (for example, approximate shoulder width) combined with camera intrinsics.
3. A fixed-distance calibration position for a controlled academic demonstration.
4. Stereo/depth reconstruction only if you have a validated implementation and sufficient camera calibration.

For a first academic prototype, use a **controlled calibration zone**:
- Ask the participant to stand at a marked distance.
- Ask them to face the headset.
- Ask them to hold a neutral pose.
- Estimate shoulder width, torso length and other stable proportions.
- Scale and position the anatomical rig to fit the observed landmarks.

This controlled setup is more achievable than claiming arbitrary, markerless, full-body reconstruction in any room.

### 6.3 Person tracking
A person detector identifies the person in the image; a pose estimator identifies joints. They are different tasks.

Recommended sequence:
1. Detect the largest/most central person.
2. Select one target and assign a tracking ID.
3. Run pose estimation on that person's crop.
4. Reject low-confidence landmarks.
5. Smooth the landmarks over time.
6. If the person is lost, freeze briefly, then fade the overlay and request reacquisition.

If multiple people are in view, make target selection explicit rather than silently switching between them.

### 6.4 Smoothing
Raw pose landmarks jitter. Apply a low-pass filter or One Euro Filter per landmark. Use confidence-weighted updates and timestamp-aware filtering. Avoid excessive smoothing because it makes the anatomy lag behind the real person.

---

## 7. Anatomical rig and movement

### 7.1 Skeleton
Build or import a humanoid skeleton with at least:
- Pelvis / hips
- Spine segments
- Chest
- Neck
- Head
- Left and right clavicle / shoulder
- Upper arm
- Elbow
- Forearm
- Wrist
- Hand
- Hip joint
- Thigh
- Knee
- Calf
- Ankle
- Foot

Map the pose model's landmark names to your rig's bone names in a dedicated retargeting table.

### 7.2 Joint rotations
Do not independently teleport every bone to a noisy landmark. Instead:
1. Estimate joint positions.
2. Derive bone directions from parent-to-child landmark vectors.
3. Convert those directions into local rotations.
4. Apply rotations through the hierarchy.
5. Clamp impossible joint ranges.
6. Preserve anatomical bone lengths after calibration.

For example:
- Upper-arm direction = shoulder to elbow.
- Forearm direction = elbow to wrist.
- Thigh direction = hip to knee.
- Lower-leg direction = knee to ankle.

Use a stable reference axis to calculate rotations and handle near-collinear vectors carefully.

### 7.3 Muscles
The muscular system should be a rigged, skinned mesh—not a collection of flat labels.

For the first version, show major superficial groups:
- Deltoids
- Biceps brachii
- Triceps brachii
- Forearm flexor/extensor groups
- Pectoralis major
- Trapezius
- Latissimus dorsi
- Rectus abdominis / obliques
- Gluteal group
- Quadriceps
- Hamstrings
- Gastrocnemius / soleus

Muscle meshes should deform through skinning weights attached to the skeleton. A muscle model that simply follows a bone will not show realistic shape changes. True muscle bulging/physiological contraction is much more complex; treat it as a stretch goal, not a guaranteed result of pose tracking.

### 7.4 Organs
Attach organ meshes to stable torso/spine anchors:
- Heart and lungs: thoracic cage.
- Liver and stomach: upper abdomen.
- Kidneys: posterior upper abdomen.
- Intestines: abdominal cavity.

Organs generally move with the torso, not independently with arm joints. Use a parent hierarchy and subtle torso deformation only if your asset supports it.

### 7.5 Highlighting
Each anatomical part should be independently selectable:
- Give each mesh or anatomical group a stable ID.
- Use a highlight material, outline shader or controlled emission.
- Display a label and a short educational description.
- Add toggles for skeleton, muscles, organs and combined view.
- Highlight the joint currently being moved and show its estimated angle if the landmark quality is adequate.

---

## 8. Suggested Unity project structure

```text
Assets/
├── Art/
│   ├── Materials/
│   │   ├── Skeleton/
│   │   ├── Muscles/
│   │   ├── Organs/
│   │   └── Highlight/
│   ├── Models/
│   │   ├── Skeleton/
│   │   ├── Muscles/
│   │   └── Organs/
│   └── UI/
├── ML/
│   ├── Models/
│   ├── Preprocessing/
│   └── Labels/
├── Prefabs/
│   ├── MR/
│   ├── Anatomy/
│   └── UI/
├── Scenes/
│   ├── 00_Bootstrap.unity
│   ├── 01_CameraPassthroughTest.unity
│   ├── 02_PoseDetectionTest.unity
│   ├── 03_RigRetargetingTest.unity
│   └── 04_AnatomyMR.unity
├── Scripts/
│   ├── Camera/
│   │   ├── PassthroughCameraManager.cs
│   │   └── CameraFrameData.cs
│   ├── Detection/
│   │   ├── PersonDetector.cs
│   │   ├── PoseEstimator.cs
│   │   └── PoseLandmark.cs
│   ├── Tracking/
│   │   ├── TargetPersonTracker.cs
│   │   ├── LandmarkSmoother.cs
│   │   └── TrackingState.cs
│   ├── Calibration/
│   │   ├── BodyCalibration.cs
│   │   └── CoordinateTransformer.cs
│   ├── Anatomy/
│   │   ├── AnatomyRigController.cs
│   │   ├── SkeletonRetargeter.cs
│   │   ├── MuscleLayerController.cs
│   │   ├── OrganLayerController.cs
│   │   └── AnatomySelection.cs
│   ├── UI/
│   │   ├── AnatomyMenu.cs
│   │   └── TrackingStatusUI.cs
│   └── Diagnostics/
│       ├── PerformanceMonitor.cs
│       └── TrackingRecorder.cs
└── Tests/
    ├── EditMode/
    └── PlayMode/
```

This is a proposed structure. Create scripts as each phase requires them; do not create dozens of empty scripts at the start.

---

## 9. Step-by-step implementation plan

### Phase 0 — Validate the headset and toolchain
1. Confirm the Quest 3S OS version.
2. Install the Unity version required by your chosen Meta XR package set.
3. Install Android Build Support, SDK/NDK tools and OpenJDK through Unity Hub.
4. Create a clean Quest project.
5. Follow Meta's current Unity Passthrough Camera API sample exactly.
6. Build and deploy the sample to the physical Quest 3S.
7. Verify camera permission and live camera frames.

**Deliverable:** A Quest app that can access the PCA camera feed with the correct permissions.

### Phase 1 — Passthrough scene
1. Enable passthrough in the Unity scene.
2. Add the MR camera setup.
3. Add a simple reticle and status UI.
4. Verify the app remains stable while the wearer moves their head.
5. Add a clear exit and recenter option.

**Deliverable:** A stable MR scene.

### Phase 2 — Person detection
1. Integrate a person detector or begin with a pose model that also returns person keypoints.
2. Test with one person standing in front of the headset.
3. Draw a 2D bounding box and keypoints for debugging.
4. Add target selection and target-loss handling.
5. Measure inference speed and confidence.

**Deliverable:** Stable detection and landmark visualization in the camera image.

### Phase 3 — Pose estimation and calibration
1. Select a pose model with documented landmark order.
2. Convert model output back to original camera-frame coordinates.
3. Use PCA camera calibration data to form camera rays.
4. Estimate depth/scale using a validated source or controlled calibration.
5. Transform the landmarks into Unity world space.
6. Ask the person to hold a neutral pose and fit the rig proportions.
7. Add smoothing and confidence thresholds.

**Deliverable:** A virtual stick figure that follows the real person's movement with acceptable stability.

### Phase 4 — Skeleton retargeting
1. Import a humanoid skeleton.
2. Create a mapping from pose landmarks to rig joints.
3. Derive bone directions from joint pairs.
4. Calculate local rotations and apply them to the rig.
5. Preserve bone lengths.
6. Test arm raises, elbow bends, torso turns and shallow squats.
7. Hide joints that are not reliably visible instead of inventing confident movement.

**Deliverable:** An articulated skeleton aligned with the detected person.

### Phase 5 — Muscular and organ systems
1. Import licensed anatomical models.
2. Verify scale, orientation and anatomical hierarchy.
3. Add a rigged muscular mesh with skinning weights.
4. Attach the muscle mesh to the retargeted skeleton.
5. Attach organs to the torso hierarchy.
6. Create independent layer visibility controls.
7. Add selection, highlighting, labels and descriptions.
8. Tune transparency so the real person remains visible.

**Deliverable:** A combined skeleton, muscle and organ visualization.

### Phase 6 — Movement visualization
1. Calculate joint angles from three landmarks.
2. Display an angle only when all required landmarks have adequate confidence.
3. Highlight the relevant joint and nearby muscle groups.
4. Compare the movement with a simple reference animation if desired.
5. Record tracking confidence and latency for evaluation.

**Deliverable:** A person can move and the anatomical model follows, with joint information.

### Phase 7 — Optimization and evaluation
1. Profile camera processing, inference, retargeting and rendering separately.
2. Avoid running expensive inference on every render frame if unnecessary.
3. Reuse buffers and avoid per-frame memory allocations.
4. Consider GPU inference and lower input resolution.
5. Measure frame rate, end-to-end latency, landmark error and tracking-loss rate.
6. Test different distances, lighting conditions, clothing and body orientations.
7. Document known failure cases honestly.

**Deliverable:** A reproducible academic prototype and evaluation report.

---

## 10. Milestones and acceptance tests

| Milestone | Acceptance test |
|---|---|
| M1: PCA | Live camera frames received on Quest 3S |
| M2: Detection | One person detected reliably in the test zone |
| M3: Pose | Keypoints follow basic body movement |
| M4: 3D mapping | Stick figure aligns at the calibration position |
| M5: Skeleton | Major joints and limbs follow movement |
| M6: Muscles | Rigged muscle mesh deforms with the skeleton |
| M7: Organs | Major organs remain attached to torso |
| M8: Interaction | User can select/highlight anatomical parts |
| M9: Evaluation | Latency, frame rate and tracking accuracy measured |

Do not start with the complete anatomy model. The critical proof of concept is **camera → person pose → stable 3D stick figure**. If that does not work, detailed muscles and organs will not solve the alignment problem.

---

## 11. Research and evaluation plan

Possible academic title:

**“Development of a Markerless Mixed-Reality Human Anatomy Visualization System Using Real-Time Pose Estimation on Meta Quest 3S.”**

Possible research questions:
- How accurately can a standalone MR headset estimate and track another person's body pose?
- What is the end-to-end latency between a real joint movement and its virtual anatomical representation?
- How do distance, lighting and partial occlusion affect tracking?
- Can a lightweight on-device pose model meet the performance needs of an interactive MR application?

### Metrics
- **Detection rate:** percentage of frames in which the target person is detected.
- **Landmark error:** distance between estimated and manually annotated joint locations.
- **End-to-end latency:** time from camera capture to updated rendered pose.
- **Jitter:** variation in a stationary person's estimated joint position.
- **Tracking continuity:** percentage of the test duration with usable pose output.
- **Frame rate:** rendered frames per second.
- **Inference time:** time spent on each pose-estimation pass.

Use a small, consented test group and explain the camera processing to participants. If you record images or videos for research, obtain appropriate consent and follow your institution's ethics and data-protection requirements.

---

## 12. Risks and practical limitations

### Camera view and body coverage
A headset camera is mounted at the wearer's head. It may not see the target person's full body, particularly feet, and the target may leave the field of view. Start with upper-body tracking and a controlled distance.

### Occlusion
Arms crossing the torso, hands behind the body, loose clothing and other people can confuse pose estimation. Use confidence-aware tracking and do not show misleading joint positions when confidence is low.

### Depth ambiguity
2D pose landmarks are not a full 3D skeleton. Use calibrated camera geometry and depth estimation, and state the expected accuracy limits. A fixed-distance demonstration is a valid first prototype.

### Muscle realism
A skinned muscle mesh can follow joint motion, but ordinary pose estimation does not measure actual muscle activation or contraction. Do not claim to measure a participant's real muscle activity. Physiological muscle activation would require a separate sensing method such as EMG.

### Performance
The Quest 3S is a standalone mobile device. Large anatomical meshes and heavy neural networks can compete for GPU/CPU resources. Start with low-poly assets and lightweight inference; profile on the headset, not only in the Unity Editor.

### Safety
Keep the wearer stationary or seated during early tests, use a clear physical space, and never ask a participant to perform risky movements. Passthrough is not equivalent to normal eyesight.

---

## 13. Recommended first prototype (MVP)

Build only this first:

- One Quest 3S.
- One consenting person standing 1.5–2.5 m in front.
- Passthrough camera feed.
- One pose-estimation model.
- Upper-body landmarks: head, shoulders, elbows, wrists, hips.
- A simple 3D stick figure aligned to those landmarks.
- A neutral-pose calibration button.
- A tracking-confidence indicator.

After the stick figure tracks reliably, replace it with the detailed skeleton. Then add muscles and organs.

**Do not begin by importing a highly detailed anatomical asset.** Prove the tracking and alignment pipeline first.

---

## 14. Official documentation and starting references

Use official documentation as the source of truth because Meta SDK and OS requirements can change.

- Meta — [Getting Started with Passthrough Camera API in Unity](https://developers.meta.com/vr/documentation/unity/unity-pca-documentation/)
- Meta — [Passthrough Camera API Overview for Unity](https://developers.meta.com/vr/documentation/unity/unity-pca-overview/)
- Meta — [Passthrough Camera API Overview](https://developers.meta.com/vr/documentation/android-apps/spatial-sdk/spatial-sdk-pca-overview/)
- Meta — [Camera Viewer sample overview](https://developers.meta.com/vr/documentation/unity/unity-sample-camera-viewer/)
- Meta — [Depth API overview for Unity](https://developers.meta.com/vr/documentation/unity/unity-depthapi-overview/)
- Meta — [Passthrough and mixed reality](https://developers.meta.com/vr/essentials/horizon-os-passthrough/)
- Unity — [Sentis documentation](https://docs.unity3d.com/Packages/com.unity.sentis@latest)
- Unity — [Unity Manual](https://docs.unity3d.com/Manual/index.html)

### Final recommendation

Treat this as a **markerless MR pose-tracking and anatomical retargeting research project**, not simply a 3D anatomy viewer. The technically meaningful contribution is the pipeline that detects a real person, estimates their pose, maps it into 3D, and drives a detailed anatomical model with low latency.

The project should progress in this order:

**Passthrough → Camera access → Person detection → Pose estimation → 3D calibration → Skeleton → Muscles → Organs → Evaluation.**
