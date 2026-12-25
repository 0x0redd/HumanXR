"""
Builds the rigged, animated anatomy hands in Blender (step 2 of 2, after extract_hand_parts.py).

For each hand (L, R):
  - an armature with the 26 Unity XR Hands joints (Wrist, Palm, Thumb/Index/Middle/Ring/Little ...),
    bones from each joint to the next, rolled so local Z is the back of the finger;
  - four skinned meshes (Bones, Muscles, Vessels, Skin) with the structure colour as a colour attribute
    and the structure index in a second UV map ("PartIndex"), read by the HumanXR/AnatomySkinned shader;
  - test animations Open, Fist, Pinch, Point and Wave (used to check the weights here and as the Editor
    preview in Unity when no hand tracking is available);
  - check renders of the peak poses to <scratch>/hand_<side>_<pose>.png (only when --renders is given);
  - export to Assets/HumanXR/Art/Hands/AnatomyHand_<side>.fbx and save 3d/hands/anatomy_hand_<side>.blend.

Run from the project root (Blender 5.x):
  blender -b --factory-startup -P Assets/HumanXR/Tools~/blender_build_hands.py -- [--renders DIR]
"""
import json
import math
import sys
from pathlib import Path

import bpy
import numpy as np
from mathutils import Euler, Matrix, Vector

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[2]
SRC = ROOT / "3d" / "hands"
OUT = ROOT / "Assets" / "HumanXR" / "Art" / "Hands"

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
RENDERS = Path(argv[argv.index("--renders") + 1]) if "--renders" in argv else None

FPS = 30
desc = json.loads((SRC / "hand_parts.json").read_text(encoding="utf-8"))
data = np.load(SRC / "hand_parts.npz")
JOINTS = desc["joints"]
PARENT = dict(zip(JOINTS, desc["parent"]))
TAIL = dict(zip(JOINTS, desc["tail"]))
FINGERS = ["Index", "Middle", "Ring", "Little"]


def reset_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    sc = bpy.context.scene
    sc.render.fps = FPS
    sc.unit_settings.system = 'METRIC'
    sc.unit_settings.scale_length = 1.0


def build_armature(side):
    h = desc["hands"][side]
    head = {n: Vector(p) for n, p in zip(JOINTS, h["head"])}
    up = {n: Vector(u) for n, u in zip(JOINTS, h["up"])}
    arm = bpy.data.armatures.new(f"AnatomyHand_{side}")
    obj = bpy.data.objects.new(f"AnatomyHand_{side}", arm)
    bpy.context.scene.collection.objects.link(obj)
    bpy.context.view_layer.objects.active = obj
    obj.select_set(True)
    bpy.ops.object.mode_set(mode='EDIT')
    eb = {}
    for n in JOINTS:
        b = arm.edit_bones.new(n)
        b.head = head[n]
        if TAIL[n]:
            b.tail = head[TAIL[n]]
        else:                                     # fingertip: continue the last segment by 1 cm
            p = PARENT[n]
            d = (head[n] - head[p]).normalized()
            b.tail = head[n] + d * 0.01
        if (b.tail - b.head).length < 1e-4:
            b.tail = b.head + Vector((0, 0, -0.01))
        b.align_roll(up[n])                       # local Z -> back of the hand / thumb nail
        b.use_deform = True
        eb[n] = b
    for n in JOINTS:
        if PARENT[n]:
            eb[n].parent = eb[PARENT[n]]
            eb[n].use_connect = False
    bpy.ops.object.mode_set(mode='OBJECT')
    return obj


def build_layer(side, layer, arm_obj):
    k = f"{side}_{layer}"
    v = data[k + "_v"].astype(np.float64)
    f = data[k + "_f"].astype(np.int64)
    col = data[k + "_c"]
    part = data[k + "_part"]
    bi = data[k + "_bi"]
    bw = data[k + "_bw"]
    me = bpy.data.meshes.new(f"{layer}_{side}")
    me.from_pydata(v.tolist(), [], f.tolist())
    me.validate(clean_customdata=False)
    if len(me.vertices) != len(v):
        raise RuntimeError(f"{k}: vertex count changed during validate ({len(v)} -> {len(me.vertices)})")
    me.shade_smooth()

    ca = me.color_attributes.new("Col", 'BYTE_COLOR', 'POINT')
    ca.data.foreach_set("color_srgb", (col.astype(np.float32) / 255.0).ravel())   # keep the sRGB bytes as they are

    loops_v = np.empty(len(me.loops), dtype=np.int64)
    me.loops.foreach_get("vertex_index", loops_v)
    uv0 = me.uv_layers.new(name="UVMap")
    uv0.data.foreach_set("uv", np.zeros(len(loops_v) * 2, dtype=np.float32))
    uv1 = me.uv_layers.new(name="PartIndex")
    uvp = np.zeros((len(loops_v), 2), dtype=np.float32)
    uvp[:, 0] = part[loops_v]
    uv1.data.foreach_set("uv", uvp.ravel())

    obj = bpy.data.objects.new(f"{layer}_{side}", me)
    bpy.context.scene.collection.objects.link(obj)
    groups = [obj.vertex_groups.new(name=n) for n in JOINTS]
    # one add() call per (joint, weight) bucket keeps this fast
    for slot in range(4):
        w = bw[:, slot]
        for j in np.unique(bi[w > 0, slot]):
            sel = np.where((bi[:, slot] == j) & (w > 0))[0]
            ws = np.round(w[sel], 3)
            for val in np.unique(ws):
                idx = sel[ws == val].tolist()
                groups[int(j)].add(idx, float(val), 'ADD')
    obj.parent = arm_obj
    mod = obj.modifiers.new("Armature", 'ARMATURE')
    mod.object = arm_obj
    return obj


# ------------------------------------------------------------------------------------------ poses
def curl(finger, mcp, pip, dip):
    if finger == "Thumb":
        return {}
    return {f"{finger}Proximal": (mcp, 0, 0), f"{finger}Intermediate": (pip, 0, 0), f"{finger}Distal": (dip, 0, 0)}


def thumb(cmc, mcp, ip):
    # The thumb bones are rolled 45 deg (nail between the back of the hand and the index side), so flexing
    # the CMC joint swings the thumb across the palm: that is opposition.
    return {"ThumbMetacarpal": (cmc, 0, 0), "ThumbProximal": (mcp, 0, 0), "ThumbDistal": (ip, 0, 0)}


def spread(deg):
    return {"IndexProximal": (0, 0, deg), "RingProximal": (0, 0, -deg * 0.7), "LittleProximal": (0, 0, -deg * 1.3)}


def pose_dict(name):
    """Degrees per bone (local X = flexion, positive flexes towards the palm after FLEX_SIGN)."""
    p = {}
    if name == "Open":
        p.update(spread(6))
    elif name == "Fist":
        for fi in FINGERS:
            p.update(curl(fi, 85, 100, 65))
        p.update(thumb(35, 40, 55))
    elif name == "Pinch":
        p.update(curl("Index", 40, 50, 30))
        for fi in ("Middle", "Ring", "Little"):
            p.update(curl(fi, 20, 25, 15))
        p.update(thumb(35, 20, 25))
    elif name == "Point":
        for fi in ("Middle", "Ring", "Little"):
            p.update(curl(fi, 85, 100, 65))
        p.update(thumb(35, 35, 45))
    return p


FLEX_SIGN = None   # resolved from geometry: the sign that moves the fingertip towards the palm
SPREAD_SIGN = None # resolved from geometry: the sign that moves the index away from the middle finger


def apply_pose(arm_obj, pose):
    for pb in arm_obj.pose.bones:
        pb.rotation_mode = 'XYZ'
        x, y, z = pose.get(pb.name, (0, 0, 0))
        pb.rotation_euler = Euler((math.radians(x) * FLEX_SIGN, math.radians(y), math.radians(z) * SPREAD_SIGN), 'XYZ')


def resolve_flex_sign(arm_obj, side):
    """Flexion must bring the index tip towards the palm (opposite to the back of the hand)."""
    global FLEX_SIGN, SPREAD_SIGN
    h = desc["hands"][side]
    head = {n: Vector(p) for n, p in zip(JOINTS, h["head"])}
    dorsal = Vector(h["up"][JOINTS.index("IndexProximal")])
    radial = (head["IndexProximal"] - head["LittleProximal"]).normalized()
    rest = arm_obj.pose.bones["IndexTip"].head.copy()
    FLEX_SIGN = SPREAD_SIGN = 1.0
    apply_pose(arm_obj, curl("Index", 45, 0, 0))
    bpy.context.view_layer.update()
    FLEX_SIGN = 1.0 if (arm_obj.pose.bones["IndexTip"].head - rest).dot(dorsal) < 0 else -1.0
    apply_pose(arm_obj, {"IndexProximal": (0, 0, 20)})
    bpy.context.view_layer.update()
    SPREAD_SIGN = 1.0 if (arm_obj.pose.bones["IndexTip"].head - rest).dot(radial) > 0 else -1.0
    apply_pose(arm_obj, {})
    bpy.context.view_layer.update()
    return FLEX_SIGN, SPREAD_SIGN


def key_pose(arm_obj, frame, pose):
    apply_pose(arm_obj, pose)
    for pb in arm_obj.pose.bones:
        pb.keyframe_insert("rotation_euler", frame=frame, group=pb.name)
        pb.keyframe_insert("location", frame=frame, group=pb.name)


def make_actions(arm_obj):
    arm_obj.animation_data_create()
    actions = {}
    # pose clips: open -> pose -> hold -> open (loops cleanly)
    for name in ("Open", "Fist", "Pinch", "Point"):
        act = bpy.data.actions.new(name)
        arm_obj.animation_data.action = act
        key_pose(arm_obj, 0, pose_dict("Open"))
        if name != "Open":
            key_pose(arm_obj, 15, pose_dict(name))
            key_pose(arm_obj, 35, pose_dict(name))
            key_pose(arm_obj, 50, pose_dict("Open"))
        else:
            key_pose(arm_obj, 30, pose_dict("Open"))
        act.use_fake_user = True
        actions[name] = act
    # wave: each finger flexes in turn (thumb last)
    act = bpy.data.actions.new("Wave")
    arm_obj.animation_data.action = act
    key_pose(arm_obj, 0, pose_dict("Open"))
    order = FINGERS[::-1] + ["Thumb"]
    for i, fi in enumerate(order):
        p = pose_dict("Open")
        p.update(thumb(35, 40, 50) if fi == "Thumb" else curl(fi, 70, 85, 55))
        key_pose(arm_obj, 8 + i * 10, p)
        key_pose(arm_obj, 14 + i * 10, pose_dict("Open"))
    key_pose(arm_obj, 14 + len(order) * 10, pose_dict("Open"))
    act.use_fake_user = True
    actions["Wave"] = act
    arm_obj.animation_data.action = actions["Open"]
    apply_pose(arm_obj, {})
    return actions


# ------------------------------------------------------------------------------------- checks
def deformed_stats(objs):
    """Bounding box and edge stretch of the deformed meshes, to catch tearing."""
    dg = bpy.context.evaluated_depsgraph_get()
    worst = 0.0
    for o in objs:
        eo = o.evaluated_get(dg)
        me = eo.to_mesh()
        n = len(me.vertices)
        co = np.empty(n * 3); me.vertices.foreach_get("co", co); co = co.reshape(-1, 3)
        ed = np.empty(len(me.edges) * 2, dtype=np.int64); me.edges.foreach_get("vertices", ed); ed = ed.reshape(-1, 2)
        rest = np.empty(n * 3); o.data.vertices.foreach_get("co", rest); rest = rest.reshape(-1, 3)
        l0 = np.linalg.norm(rest[ed[:, 0]] - rest[ed[:, 1]], axis=1)
        l1 = np.linalg.norm(co[ed[:, 0]] - co[ed[:, 1]], axis=1)
        ok = l0 > 1e-5
        worst = max(worst, float(np.percentile(l1[ok] / l0[ok], 99.9)))
        eo.to_mesh_clear()
    return worst


def render_checks(side, arm_obj, objs, actions):
    sc = bpy.context.scene
    sc.render.engine = 'BLENDER_WORKBENCH'
    sh = sc.display.shading
    sh.light = 'STUDIO'
    sh.color_type = 'VERTEX'
    sh.show_xray = False
    sc.render.resolution_x = 720
    sc.render.resolution_y = 720
    sc.render.film_transparent = False
    sc.world = sc.world or bpy.data.worlds.new("World")
    cam_data = bpy.data.cameras.new("CheckCam")
    cam_data.lens = 60
    cam = bpy.data.objects.new("CheckCam", cam_data)
    sc.collection.objects.link(cam)
    sc.camera = cam
    wrist = Vector(desc["hands"][side]["head"][0])
    tip = Vector(desc["hands"][side]["head"][JOINTS.index("MiddleTip")])
    centre = (wrist + tip) / 2
    out = []
    for view, offset in (("palm", Vector((0, 0.45, 0))), ("side", Vector((0.45 if side == "L" else -0.45, 0, 0)))):
        cam.location = centre + offset * 1.0
        cam.rotation_euler = (centre - cam.location).to_track_quat('-Z', 'Z').to_euler()
        for name, frame in (("Open", 0), ("Fist", 25), ("Pinch", 25), ("Point", 25)):
            arm_obj.animation_data.action = actions[name]
            sc.frame_set(frame)
            for layer_obj in objs:
                layer_obj.hide_render = layer_obj.name.startswith("Skin")
            path = RENDERS / f"hand_{side}_{name}_{view}.png"
            sc.render.filepath = str(path)
            bpy.ops.render.render(write_still=True)
            out.append(str(path))
    bpy.data.objects.remove(cam)
    arm_obj.animation_data.action = actions["Open"]
    sc.frame_set(0)
    return out


def export(side, arm_obj, objs):
    bpy.ops.object.select_all(action='DESELECT')
    arm_obj.select_set(True)
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = arm_obj
    OUT.mkdir(parents=True, exist_ok=True)
    path = OUT / f"AnatomyHand_{side}.fbx"
    bpy.ops.export_scene.fbx(
        filepath=str(path), use_selection=True, object_types={'ARMATURE', 'MESH'},
        apply_unit_scale=True, apply_scale_options='FBX_SCALE_ALL', axis_forward='-Z', axis_up='Y',
        use_mesh_modifiers=False, mesh_smooth_type='FACE', colors_type='SRGB', use_tspace=False,
        add_leaf_bones=False, primary_bone_axis='Y', secondary_bone_axis='X', armature_nodetype='NULL',
        bake_anim=True, bake_anim_use_all_bones=True, bake_anim_use_nla_strips=False,
        bake_anim_use_all_actions=True, bake_anim_force_startend_keying=True, bake_anim_step=1.0,
        bake_anim_simplify_factor=0.0, path_mode='STRIP')
    return str(path)


def main():
    report = {}
    for side in ("L", "R"):
        reset_scene()
        arm = build_armature(side)
        objs = [build_layer(side, layer, arm) for layer in desc["layers"]]
        sign = resolve_flex_sign(arm, side)
        actions = make_actions(arm)
        stretch = {}
        for name, frame in (("Fist", 25), ("Pinch", 25), ("Wave", 18)):
            arm.animation_data.action = actions[name]
            bpy.context.scene.frame_set(frame)
            stretch[name] = round(deformed_stats(objs), 3)
        arm.animation_data.action = actions["Open"]
        bpy.context.scene.frame_set(0)
        renders = render_checks(side, arm, objs, actions) if RENDERS else []
        bpy.ops.wm.save_as_mainfile(filepath=str(SRC / f"anatomy_hand_{side}.blend"))
        fbx = export(side, arm, objs)
        report[side] = {
            "bones": len(arm.data.bones), "flex_sign": sign,
            "meshes": {o.name: {"verts": len(o.data.vertices), "tris": sum(len(p.vertices) - 2 for p in o.data.polygons),
                                "unweighted": sum(1 for v in o.data.vertices if not v.groups)} for o in objs},
            "worst_edge_stretch_p99.9": stretch, "actions": list(actions), "fbx": fbx, "renders": renders,
        }
    (SRC / "build_report.json").write_text(json.dumps(report, indent=1), encoding="utf-8")
    print("HANDS_REPORT", json.dumps(report))


main()
