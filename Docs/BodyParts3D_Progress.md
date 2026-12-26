# BodyParts3D progress

This note is for Claude. It records what already exists in HumanXR and what is still wrong. The Unity project, Blender files, and scenes were not changed while this note was written. Nothing was committed or pushed.

Claude previously implemented the Quest passthrough and detection experience correctly. The working reference is the existing AnatomyMR scene and the earlier headset images in `Docs/images/`. Restore that Quest passthrough camera. Do not replace it with a webcam, a PC camera, or an external view of the wearer.

## Two modes

HumanXR now has two modes.

1. **BodyParts3D hospital exhibit** is the main scene. The app starts here.
2. **Passthrough detection and skeleton overlay** is the secondary mode. It is the existing AnatomyMR experience.

The top **Passthrough detection** button loads the detection scene. The detection scene **BodyParts3D** button returns to the exhibit. Left controller X also opens passthrough detection from the exhibit.

## What already exists

### Scenes

- Main scene: `Assets/HumanXR/Scenes/BodyParts3D.unity` (build index 0)
- Detection scene: `Assets/HumanXR/Scenes/AnatomyMR.unity` (build index 1)
- Unity version used for the editor checks: 6000.0.66f2
- Project path: `C:\Users\FERRA\OneDrive\Documents\VR\HumanXR`

### Hospital room

- Blender and FBX: `Assets/HumanXR/Art/HospitalRoom/HospitalRoom.blend` and `HospitalRoom.fbx`
- Textures and URP materials live under `Assets/HumanXR/Art/HospitalRoom/`
- Source kits used for the room: `C:\Users\FERRA\OneDrive\Documents\VR\Assets\Hospital_assets` and `C:\Users\FERRA\OneDrive\Documents\VR\Assets\LowPoly-Pharmacy-Clinic-Kit-FreeSampler`
- The exhibit is an immersive hospital room. It is not the passthrough detection view.

### BodyParts3D parts and attribution

- Adult male BodyParts3D 4.0, 2,234 selectable structures
- Meshes and catalog: `Assets/HumanXR/Art/BodyParts3D/`
- Attribution file: `Assets/HumanXR/Art/BodyParts3D/ATTRIBUTION_BodyParts3D.md`
- Credit that must stay visible: BodyParts3D, © The Database Center for Life Science, CC BY 4.0
- Runtime loader keeps one object per mesh id. Example: right femur is `FJ3365`, concept `FMA24474`

### Look, movement, and controls

- The exhibit uses `OVRCameraRig` at `(-3.55, 0, -0.45)`, yaw 180, floor tracking
- Head look, left-stick walk, and right-stick snap turn of 30 degrees
- Movement stays inside the room bounds
- If the headset pose is still zero, the rig holds a 1.60 m eye height until tracking arrives
- Left and right Meta hand and controller prefabs are on the rig
- Right trigger or right-hand pinch selects a structure
- MSAA is 4 and render scale is 1 on the PC and Mobile URP assets

### Left-hand info panel

- Script: `Assets/HumanXR/Scripts/Exhibit/ExhibitOverlay.cs`
- Placement: `Assets/HumanXR/Scripts/Platforms/Quest/ExhibitXrRig.cs`
- The panel follows the left hand when that hand is tracked, otherwise the left controller anchor
- It shows one readable block at a time
- Idle copy: BodyParts3D, Adult male reference, 2,234 structures, look and select instructions, and the CC BY 4.0 credit
- A selected part shows the part name, system, FMA id, mesh id, description, triangle count, and `BodyParts3D 4.0  ·  CC BY 4.0`
- The panel is Unity UI `Text`, not TextMeshPro

### Mode buttons and left controller X

- Exhibit button: **Passthrough detection** loads `AnatomyMR`
- Detection button: **BodyParts3D** loads the exhibit again
- Left controller X (`OVRInput.Button.Three` / `RawButton.X`) also loads `AnatomyMR`
- Mode switching script: `Assets/HumanXR/Scripts/Exhibit/ModeSwitchButton.cs`

### Existing detection scene

`Assets/HumanXR/Scenes/AnatomyMR.unity` already contains the detection pipeline Claude built earlier:

- `OVRCameraRig` with Insight Passthrough enabled and an `OVRPassthroughLayer`
- Eye cameras cleared with alpha 0 so Quest passthrough can show through
- `HumanXR` object with `HumanXRApp`, `QuestPlatform`, pose estimator, status HUD, person buttons, stick figure, anatomy overlay, and anatomy hands
- Quest device camera: `PCA Camera (Quest)` with `PassthroughCameraAccess` and `PcaFrameSource`
- Editor-only camera: `Webcam (Editor testing)` with `WebcamFrameSource`
- `HumanXRApp` uses the webcam only in the Unity Editor. On a device build it uses the Quest passthrough camera source

Earlier working headset images of that experience:

- `Docs/images/headset_overlay.jpg` — first-person Quest passthrough of the room, with the anatomy and skeleton overlay on the detected person
- `Docs/images/headset_detection_panel.jpg` — the same Quest camera view with the person box and keypoints
- `Docs/images/headset_selection.jpg` — a selected structure on that overlay

That first-person Quest camera view is what the user wants back.

## What the later build added around passthrough

These files were added or changed after the original AnatomyMR scene:

- `Assets/HumanXR/Scripts/Platforms/Quest/ExhibitXrRig.cs` now enables Insight Passthrough on the exhibit rig and adds an `OVRPassthroughLayer`. The exhibit cameras still clear to an opaque color so the hospital room stays visible.
- `Assets/HumanXR/Scripts/Platforms/Quest/PassthroughMode.cs` starts when `AnatomyMR` loads. It turns passthrough on, unhides the passthrough layer, and sets the eye cameras to a transparent clear.
- If Insight Passthrough is not initialized, `PassthroughMode` draws the active camera frame on a quad in front of the eye camera. In the editor that active frame is the webcam, because `HumanXRApp` selects `WebcamFrameSource` under `UNITY_EDITOR`.

`Assets/Oculus/OculusProjectConfig.asset` currently has `insightPassthroughEnabled: 0`, `_insightPassthroughSupport: 2`, and `isPassthroughCameraAccessEnabled: 1`.

## Current bug

Passthrough on the headset is not showing the Meta Quest passthrough camera.

The user's latest stereo capture of that mode shows the wearer and the room, with hands and status text. The user said that view should be the Quest camera. A view of the wearer is an external or substitute camera. It is not the first-person Quest passthrough camera that looks out at the room in front of the wearer.

Earlier, the headset capture of the same mode was a black screen: black background, tracked hands, and the BodyParts3D return button, with no passthrough camera and no skeleton overlay.

In the editor, after the black-screen fix, entering AnatomyMR showed the PC webcam behind the hands and the return button. That webcam fallback is not the Quest camera either. The editor capture is `anatomymr-passthrough-camera.png` in the project media store. The earlier black editor capture of AnatomyMR is no longer the current file at `anatomymr-after-mode-switch.png`; that filename was overwritten with the webcam capture.

What must be restored:

- The headset view in detection mode must be the Meta Quest passthrough camera, first person, looking at the room
- Detection must keep using the Quest passthrough camera frames on the device
- The skeleton and anatomy overlay must stay on the detected person in that Quest camera view
- Do not leave a webcam, a spectator view, or any external view of the wearer as the passthrough picture

Start from `Assets/HumanXR/Scenes/AnatomyMR.unity` and the Quest camera path already in that scene: `PcaFrameSource`, `PassthroughCameraAccess`, `OVRManager.isInsightPassthroughEnabled`, and `OVRPassthroughLayer`. The later `PassthroughMode` backdrop and the editor webcam path are not a substitute for that Quest camera.

## Verified in the editor

Checked in Unity Play Mode on this machine:

- BodyParts3D opened and bound 2,234 parts
- The info panel stayed readable as one block
- With the left anchor posed in front of the camera, the idle panel and the Right femur panel (`FJ3365`) were parented to `LeftControllerAnchor`
- The on-screen mode path entered AnatomyMR and the BodyParts3D button returned to the exhibit
- After that return, 2,234 parts were bound again and the panel reattached to the left anchor
- In the editor, AnatomyMR showed the webcam at 1280x720, the hand meshes, and the return button. The pose model reported ready. The status HUD said “Looking for people...”
- MSAA 4 and render scale 1 remained set

Those editor checks did not prove the Quest passthrough camera.

## Not verified on the headset

The later editor sessions often had no active OpenXR headset, so these were not confirmed from the editor:

- Live left-hand tracking with the panel following the real hand
- A physical left-controller X press
- Head look, stick walk, and snap turn on the worn headset
- Image stability on the worn headset

The user did wear the headset and reported the passthrough result above. That headset view is not the Meta Quest passthrough camera.

## Still wrong

- Detection mode on the headset is not showing the Meta Quest passthrough camera
- The latest headset capture shows the wearer and the room, plus hands and status text
- The earlier headset capture of that mode was black
- The editor fallback used the webcam when passthrough was not initialized
- The skeleton overlay on a person in the Quest camera view was not restored on the headset

Keep the BodyParts3D exhibit, the left-hand panel, left-controller X, and the two mode buttons. Restore the Quest passthrough camera in the existing AnatomyMR detection mode.

## Passthrough fix (2026-12-25)

- `PassthroughMode.cs` was removed. It re-enabled the `Webcam (Editor testing)` object after `HumanXRApp` had disabled it (device builds included), rewrote every camera's clear, and drew a camera frame on a quad as a fake passthrough whenever Insight Passthrough was not up. Do not bring back any backdrop of that kind.
- `ExhibitXrRig` no longer starts Insight Passthrough in the opaque hospital room. `AnatomyMR`'s own `OVRCameraRig` (passthrough on, `OVRPassthroughLayer` underlay, eye cameras clearing to alpha 0) starts it when detection mode loads, as it did when that scene was the only one.
- `HumanXRApp` uses the Quest camera (`PcaFrameSource`) whenever an XR headset is running, including Editor Play over Link. The PC webcam is used only in the Editor with no headset, for desk testing, and it is never drawn as the passthrough view.
- Editor over Link needs, in the Meta Horizon Link PC app > Settings > Developer: Developer Runtime Features, **Passthrough over Meta Horizon Link**, and **Passthrough Camera API permissions**. Restart Unity after turning them on. Without them, Link shows black where passthrough should be.
- Exiting Play mode while OpenXR is running can crash the Editor inside Meta's `ovrp_Shutdown2` (seen 2026-12-25). Stop Play mode from the Editor toolbar, not from a script.

## Body on the bed, baked for Quest (2026-12-25)

- The exhibit used to build the body at runtime from `Application.dataPath/HumanXR/Art/BodyParts3D/*.obj`. That folder does not exist in an APK, so the headset showed no body. The body is now baked into the scene.
- Pipeline: `Tools~/decimate_bodyparts3d_quest.py` simplifies each of the 2,234 parts on its own (2.29M -> 511k triangles) into `3d/bodyparts3d_quest/`. Then **HumanXR > Exhibit > Bake BodyParts3D Body For Quest** builds `Art/BodyParts3D/Baked/` (one mesh asset per system, materials, highlight material, `BodyParts3D_Body.prefab`) and puts the prefab under the exhibit's anatomy root. Parts are static-batched, shadows are off, and colliders are cooked at build time.
- The source OBJ has the body's right at -X. Unity (left-handed) needs it at +X, so the bake mirrors X and flips the winding. The runtime loader does the same now.
- **HumanXR > Exhibit > Lay Body On Bed** finds the object named `Bed`, finds the pillow end and the mattress height by raycasts, and lays the body on its back on the mattress with the head on the pillow. Run it again after moving the bed.
- Selection: the selected part glows (`BodyParts3D_Highlight.mat`; skin keeps a see-through tint), a name card (`PartLabel`) floats over it with name, system and FMA id, and a short description, and the hand panel shows the full entry. Selecting the same part again clears it.

## Scene switching and body views (2026-12-25)

- **X** (left controller) in the exhibit opens passthrough detection (AnatomyMR); **Y** there returns to the exhibit (Esc in the Editor). Next person in AnatomyMR moved from Y to the right-stick click.
- **Right grip** in the exhibit cycles the body: Full human -> Muscles (muscles, tendons and bones) -> Skeleton -> Organs (organs, vessels and nerves) -> Full human. With hand tracking, pinch the right thumb and middle finger; in the Editor press G. Hidden parts can't be selected, and a card over the body shows the view's name for 2.5 s. `BodyPartsExhibit.SetView` / `Shows`, tested in `ExhibitViewTests`.
- `HumanXR > Build > Current Target (Development APK)` now builds right away. It used to queue the build with `delayCall`, which never ran while Unity was in the background.

## Genital blur (2026-12-26)

- `ModestyBlur` (Scripts/Exhibit) covers the external genitals with a soft, skin-coloured feathered disc. It is made at runtime from the bounds of the penis, testis, epididymis and pubic hair parts, always faces the viewer, and sits on the viewer's side of them, so it hides them from every angle. It shows in Full human and Organs views.
- Not a lens blur: the skin is transparent and is drawn after the opaque copy a blur would sample, and the copy costs frame rate on Quest.
- Material: `Baked/BodyParts3D_ModestyBlur.mat` (URP Unlit, transparent, both sides, queue 3100), assigned by **HumanXR > Exhibit > Add Genital Blur** (also done by the bake).
