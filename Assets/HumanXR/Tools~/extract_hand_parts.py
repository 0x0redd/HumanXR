"""
Extracts the anatomy of the hands from BodyParts3D for the hand-tracking overlay (AnatomyHands).

Step 1 of 2. This script does the geometry (it needs scipy, which Blender does not ship):
  1. Reads the left hand's structures from ./3d/human3d/obj: 27 bones plus the distal radius / ulna, the
     intrinsic hand muscles, the forearm muscles whose tendons run into the hand, arteries, veins, the
     flexor retinaculum and the skin. Anything that crosses the wrist is cut a little above it, and only
     triangles close to the hand skeleton are kept (so the thigh next to the hanging hand is left out).
  2. Measures the 26 OpenXR / Unity XR Hands joint centres from the real bones: each metacarpal and
     phalanx's long axis gives its base and head (CMC, MCP, PIP, DIP, tip).
  3. Skins every vertex to those joints: bones are rigid, soft tissue follows the nearest bone surface,
     blended only across one joint and smoothed over the mesh (same approach as build_anatomy_rig.py).
  4. Builds the right hand as the mirror image and writes 3d/hands/hand_parts.npz + hand_parts.json in
     Blender coordinates, plus Assets/HumanXR/Art/Hands/AnatomyHands.json (part names for Unity).

Step 2: blender -b -P Assets/HumanXR/Tools~/blender_build_hands.py  (armature, weights, animations, FBX)

Run from the project root:
  uv run --python 3.12 --with numpy --with scipy --with fast-simplification \
      python Assets/HumanXR/Tools~/extract_hand_parts.py

Source data: BodyParts3D, (c) The Database Center for Life Science, CC BY 4.0 (see ATTRIBUTION.md).
"""
import importlib.util
import json
import re
import zlib
from pathlib import Path

import numpy as np
from scipy.spatial import cKDTree

HERE = Path(__file__).resolve().parent
spec = importlib.util.spec_from_file_location("bar", HERE / "build_anatomy_rig.py")
bar = importlib.util.module_from_spec(spec)
spec.loader.exec_module(bar)

ROOT = bar.ROOT
SRC = bar.SRC
OUT_SRC = ROOT / "3d" / "hands"
OUT_UNITY = ROOT / "Assets" / "HumanXR" / "Art" / "Hands"

# Unity XR Hands joint order (XRHandJointID Wrist .. LittleTip) and the parent of each in the armature.
JOINTS = ["Wrist", "Palm",
          "ThumbMetacarpal", "ThumbProximal", "ThumbDistal", "ThumbTip",
          "IndexMetacarpal", "IndexProximal", "IndexIntermediate", "IndexDistal", "IndexTip",
          "MiddleMetacarpal", "MiddleProximal", "MiddleIntermediate", "MiddleDistal", "MiddleTip",
          "RingMetacarpal", "RingProximal", "RingIntermediate", "RingDistal", "RingTip",
          "LittleMetacarpal", "LittleProximal", "LittleIntermediate", "LittleDistal", "LittleTip"]
J = {n: i for i, n in enumerate(JOINTS)}
FINGERS = ["Index", "Middle", "Ring", "Little"]
CHAIN = {"Thumb": ["ThumbMetacarpal", "ThumbProximal", "ThumbDistal", "ThumbTip"]}
for f in FINGERS:
    CHAIN[f] = [f + s for s in ("Metacarpal", "Proximal", "Intermediate", "Distal", "Tip")]
PARENT = {"Wrist": None, "Palm": "Wrist"}
for chain in CHAIN.values():
    PARENT[chain[0]] = "Wrist"
    for a, b in zip(chain, chain[1:]):
        PARENT[b] = a
# bone tail = the next joint (what the bone segment spans)
TAIL = {"Wrist": "Palm", "Palm": "MiddleProximal"}
for chain in CHAIN.values():
    for a, b in zip(chain, chain[1:]):
        TAIL[a] = b

# Soft tissue may blend between a joint, its parent, its children and the neighbouring finger's same joint.
ADJ = np.eye(len(JOINTS), dtype=bool)
for c, p in PARENT.items():
    if p:
        ADJ[J[c], J[p]] = ADJ[J[p], J[c]] = True
ORDER = ["Thumb", "Index", "Middle", "Ring", "Little"]
for a, b in zip(ORDER, ORDER[1:]):
    for k in range(min(len(CHAIN[a]), len(CHAIN[b])) - 1):
        if a == "Thumb" and k > 0:
            break                                  # only the thumb's metacarpal sits beside the index (web space)
        ADJ[J[CHAIN[a][k]], J[CHAIN[b][k]]] = ADJ[J[CHAIN[b][k]], J[CHAIN[a][k]]] = True

ORDINAL = {"first": "Thumb", "second": "Index", "third": "Middle", "fourth": "Ring", "fifth": "Little"}
CARPALS = re.compile(r"capitate|hamate|lunate|pisiform|scaphoid|trapezium|trapezoid|triquetr|sesamoid", re.I)

# display layer -> source systems, triangle keep ratio
LAYERS = {
    "Bones": (["skeletal"], 0.55),
    "Muscles": (["muscular", "sensory", "connective"], 0.5),
    "Vessels": (["arterial", "venous"], 0.55),
    "Skin": (["integumentary"], 1.0),
}
SMOOTH = {"Bones": 0, "Muscles": 6, "Vessels": 8, "Skin": 4}             # weight smoothing passes over the mesh
KEEP_DIST = {"Bones": 1.0, "Muscles": 0.03, "Vessels": 0.03, "Skin": 0.03}   # metres from the hand skeleton


def hex_rgb(h):
    h = h.lstrip("#")
    return [int(h[i:i + 2], 16) for i in (0, 2, 4)]


def is_left(name, center):
    s = bar.side_of(name)
    return s == "Left" or (s is None and center[0] < -0.12)


def bone_joint(oname):
    """Rigid joint for a left-hand skeletal part, or None if it is not part of the hand."""
    n = oname.replace("_", " ").lower()
    if "left" not in n:
        return None
    if re.search(r"\bradius\b|\bulna\b", n) or (CARPALS.search(n) and "foot" not in n and "toe" not in n
                                                    and "hallux" not in n):
        return "Wrist"
    m = re.search(r"left (first|second|third|fourth|fifth) metacarpal", n)
    if m:
        return ORDINAL[m.group(1)] + "Metacarpal"
    m = re.search(r"(proximal|middle|distal) phalanx of left (thumb|index finger|middle finger|ring finger|little finger)", n)
    if m:
        seg, finger = m.group(1), m.group(2).split()[0].capitalize()
        if finger == "Thumb":
            return "ThumbProximal" if seg == "proximal" else "ThumbDistal"
        return finger + {"proximal": "Proximal", "middle": "Intermediate", "distal": "Distal"}[seg]
    return None


def long_axis_ends(v, toward):
    """Base and head of a long bone: centres of the two articular caps along its principal axis.
    Returns (proximal, distal) where proximal is the end nearer `toward`."""
    c = v.mean(axis=0)
    _, _, vt = np.linalg.svd(v - c, full_matrices=False)
    ax = vt[0]
    t = (v - c) @ ax
    span = t.max() - t.min()
    lo = v[t < t.min() + 0.12 * span].mean(axis=0)
    hi = v[t > t.max() - 0.12 * span].mean(axis=0)
    # push the cap centres out to the bone ends (the joint centre sits just beyond the cap mean)
    lo = lo - ax * 0.04 * span
    hi = hi + ax * 0.04 * span
    if np.linalg.norm(lo - toward) < np.linalg.norm(hi - toward):
        return lo, hi
    return hi, lo


def crop(v, f, keep_mask_v):
    keep = keep_mask_v[f].all(axis=1)
    f = f[keep]
    if len(f) == 0:
        return v[:0], f
    used = np.unique(f)
    remap = np.full(len(v), -1, dtype=np.int64)
    remap[used] = np.arange(len(used))
    return v[used], remap[f]


def to_blender(p):
    """Unity (left-handed, Y up) -> Blender (right-handed, Z up), matching Blender's FBX export with
    forward -Z / up Y and Unity's import (which negates X)."""
    p = np.asarray(p, dtype=np.float64)
    return np.stack([p[..., 0], p[..., 2], p[..., 1]], axis=-1)


def main():
    meta = json.loads((SRC / "metadata" / "anatomy-metadata.json").read_text(encoding="utf-8"))
    by_obj = {p["objObjectName"]: p for p in meta["parts"]}
    sys_color = {s["id"]: s["colorHex"] for s in meta["systems"]}

    print("reading skeletal.obj ...")
    skel_raw = bar.read_obj(SRC / "obj" / "skeletal.obj")
    skel = {}
    for n, v, f in skel_raw:
        skel.setdefault(re.sub(r"_FJ\d+$", "", n), v)
    wrist_y = None
    fore = np.vstack([skel["Left_radius"], skel["Left_ulna"]])
    cap = fore[fore[:, 1] < fore[:, 1].min() + 0.015]
    wrist = cap.mean(axis=0) + [0, 0.004, 0]
    wrist_y = wrist[1]
    cut_y = wrist_y + 0.03
    print("wrist", np.round(wrist, 4), "cut at y =", round(cut_y, 4))

    # ---- hand bones, joint centres
    hand_bones = []          # (oname, joint, v, f)
    for oname, v, f in skel_raw:
        j = bone_joint(oname)
        if j is None:
            continue
        if j == "Wrist" and re.search(r"radius|ulna", oname, re.I):
            v, f = crop(v, f, v[:, 1] < cut_y)
            if len(f) == 0:
                continue
        hand_bones.append((oname, j, v, f))
    print("hand bones:", len(hand_bones))
    vb = {j: v for _, j, v, _ in hand_bones if j != "Wrist"}
    missing = [n for n in JOINTS if n not in vb and not n.endswith("Tip") and n not in ("Wrist", "Palm")]
    if missing:
        raise SystemExit("missing hand bones for " + ", ".join(missing))

    P = {"Wrist": wrist}
    for finger, chain in CHAIN.items():
        segs = chain[:-1]                         # bones with geometry
        ends = []
        toward = wrist
        for s in segs:
            prox, dist = long_axis_ends(vb[s], toward)
            ends.append((prox, dist))
            toward = dist
        P[segs[0]] = ends[0][0]                   # CMC: base of the metacarpal
        for k in range(1, len(segs)):
            P[segs[k]] = (ends[k - 1][1] + ends[k][0]) / 2     # MCP / PIP / DIP: between the two caps
        d_prox, d_dist = ends[-1]
        ax = (d_dist - d_prox) / np.linalg.norm(d_dist - d_prox)
        P[chain[-1]] = d_dist + ax * 0.004        # fingertip: a few mm of pulp beyond the bone
    P["Palm"] = (P["MiddleMetacarpal"] + P["MiddleProximal"]) / 2
    joints = np.array([P[n] for n in JOINTS])

    # bone-surface tree for soft tissue weights
    bpts = np.vstack([v for _, _, v, _ in hand_bones])
    blab = np.concatenate([np.full(len(v), J[j]) for _, j, v, _ in hand_bones])
    tree = cKDTree(bpts)

    def near_hand(v, dist):
        d, _ = tree.query(v, k=1)
        return (d < dist) & (v[:, 1] < cut_y)

    def soft_weights(v, f, iters):
        k = 12
        d, idx = tree.query(v, k=k)
        lab = blab[idx]
        w = 1.0 / (d + 0.002) ** 3
        acc = np.zeros((len(v), len(JOINTS)))
        np.add.at(acc, (np.repeat(np.arange(len(v)), k), lab.ravel()), w.ravel())
        top = acc.argmax(axis=1)
        acc *= ADJ[top]
        acc /= acc.sum(axis=1, keepdims=True)
        return bar.smooth_weights(acc, f, iters=iters)

    layers = {}
    for layer, (systems, ratio) in LAYERS.items():
        parts = []
        for system in systems:
            raw = skel_raw if system == "skeletal" else bar.read_obj(SRC / "obj" / f"{system}.obj")
            rgb = hex_rgb(sys_color.get(system, "#cccccc"))
            for oname, v, f in raw:
                p = by_obj.get(oname)
                name = p["name"] if p else re.sub(r"_FJ\d+$", "", oname).replace("_", " ")
                pid = p["id"] if p else oname
                if system == "skeletal":
                    j = bone_joint(oname)
                    if j is None:
                        continue
                elif system == "integumentary":
                    if not oname.startswith("Skin"):
                        continue
                else:
                    if not is_left(name, v.mean(axis=0)) or v[:, 1].min() > cut_y:
                        continue
                v, f = bar.weld(v, f)
                v, f = crop(v, f, near_hand(v, KEEP_DIST[layer]) if system != "skeletal" else
                            (v[:, 1] < cut_y))
                if len(f) < 8:
                    continue
                v, f = bar.decimate(v, f, ratio, min_faces=24)
                if system == "skeletal":
                    W = np.zeros((len(v), len(JOINTS)))
                    W[:, J[j]] = 1
                else:
                    W = soft_weights(v, f, SMOOTH[layer])
                bi, bw = bar.top4(W)
                mass = W.sum(axis=0) / len(v)
                shade = 0.86 + 0.28 * ((zlib.crc32(pid.encode()) % 1000) / 1000.0)
                c = np.clip(np.array(rgb) * shade, 0, 255)
                parts.append(dict(name=name, id=pid, concept=(p or {}).get("conceptId", ""), system=system,
                                  joint=JOINTS[int(np.argmax(mass))], v=v, f=f, bi=bi, bw=bw,
                                  c=np.tile(np.append(c, 255), (len(v), 1)).astype(np.uint8)))
        layers[layer] = parts
        print(f"{layer}: {len(parts)} parts, {sum(len(p['f']) for p in parts)} triangles")

    # ---- write: left as extracted, right = mirror image (x -> -x, winding flipped, names swapped)
    OUT_SRC.mkdir(parents=True, exist_ok=True)
    OUT_UNITY.mkdir(parents=True, exist_ok=True)
    arrays, desc = {}, {"joints": JOINTS, "parent": [PARENT[n] for n in JOINTS],
                        "tail": [TAIL.get(n) for n in JOINTS], "hands": {}, "layers": list(LAYERS)}
    unity = {"source": "BodyParts3D 4.0, (c) DBCLS, CC BY 4.0", "joints": JOINTS, "layers": []}
    for side, mx in (("L", 1.0), ("R", -1.0)):
        mirror = np.array([mx, 1.0, 1.0])
        jn = joints * mirror
        # roll references for the Blender bones: dorsal side of the hand / of the thumb
        fwd = jn[J["MiddleProximal"]] - jn[J["Wrist"]]
        radial = jn[J["IndexProximal"]] - jn[J["LittleProximal"]]
        dorsal = np.cross(fwd, radial) * (1 if side == "L" else -1)   # Unity cross; checked below
        # rest pose faces +Z (palm forward), so the back of the hand points to -Z
        if dorsal[2] > 0:
            dorsal = -dorsal
        dorsal /= np.linalg.norm(dorsal)
        radial /= np.linalg.norm(radial)
        thumb_up = dorsal + radial
        thumb_up /= np.linalg.norm(thumb_up)
        desc["hands"][side] = {
            "head": to_blender(jn).round(6).tolist(),
            "up": [to_blender(thumb_up if n.startswith("Thumb") else dorsal).round(6).tolist() for n in JOINTS],
        }
        for layer, parts in layers.items():
            V, F, C, PI, BI, BW = [], [], [], [], [], []
            base = 0
            for k, p in enumerate(parts):
                v = p["v"] * mirror
                f = p["f"] if mx > 0 else p["f"][:, ::-1]
                V.append(v); F.append(f + base); C.append(p["c"]); PI.append(np.full(len(v), k, np.float32))
                BI.append(p["bi"]); BW.append(p["bw"])
                base += len(v)
            V = np.vstack(V); F = np.vstack(F)
            arrays[f"{side}_{layer}_v"] = to_blender(V).astype(np.float32)
            arrays[f"{side}_{layer}_f"] = F[:, ::-1].astype(np.int32)       # back to right-handed winding
            arrays[f"{side}_{layer}_c"] = np.vstack(C)
            arrays[f"{side}_{layer}_part"] = np.concatenate(PI)
            arrays[f"{side}_{layer}_bi"] = np.vstack(BI)
            arrays[f"{side}_{layer}_bw"] = np.vstack(BW)
    for layer, parts in layers.items():
        unity["layers"].append({"name": layer, "parts": [
            {"name": p["name"], "id": p["id"], "concept": p["concept"], "system": p["system"], "joint": p["joint"]}
            for p in parts]})
    np.savez_compressed(OUT_SRC / "hand_parts.npz", **arrays)
    (OUT_SRC / "hand_parts.json").write_text(json.dumps(desc, indent=1), encoding="utf-8")
    (OUT_UNITY / "AnatomyHands.json").write_text(json.dumps(unity, indent=1), encoding="utf-8")
    print("joints (Unity coords, left):")
    for n in JOINTS:
        print(f"  {n:20s} {np.round(P[n], 4)}")
    print("written", OUT_SRC / "hand_parts.npz")


if __name__ == "__main__":
    main()
