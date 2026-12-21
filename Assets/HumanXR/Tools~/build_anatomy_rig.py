"""
Builds the rigged anatomy used by SkinnedAnatomyBody from the BodyParts3D models in ./3d/human3d.

What it does
  1. Reads the per-system OBJ files (metres, Y-up, adult male standing with arms at the sides) and converts
     them to Unity's left-handed frame (x -> -x, triangle winding flipped). The model faces +Z.
  2. Welds and decimates every named part (fast-simplification) to a Quest-friendly triangle budget.
  3. Finds rest joint centres from the real bones (humeral/femoral heads, elbow, wrist, knee, talus, C7,
     temporal bones ...) and defines a 17-bone rig that matches the 17 COCO keypoints the app tracks.
  4. Skins every vertex:
       - bones are rigid (one rig bone each, from their name or nearest limb segment),
       - muscles, organs, nerves and skin are weighted by the nearest *bone surface* (soft tissue sits on
         the skeleton, which is much more reliable than distance to a bone axis), restricted to the
         dominant bone and its neighbours, then smoothed over the mesh.
  5. Writes one binary file per display layer plus anatomy_rig.json into Assets/HumanXR/Art/Anatomy.

Run from the project root:
  uv run --python 3.12 --with numpy --with scipy --with fast-simplification \
      python Assets/HumanXR/Tools~/build_anatomy_rig.py [--quality 1.0]

Source data: BodyParts3D, (c) The Database Center for Life Science, CC BY 4.0 (see ATTRIBUTION.md).
"""
import argparse
import json
import re
import shutil
import struct
import zlib
from pathlib import Path

import numpy as np
import fast_simplification
from scipy.spatial import cKDTree
import scipy.sparse as sp

ROOT = Path(__file__).resolve().parents[3]
SRC = ROOT / "3d" / "human3d"
OUT = ROOT / "Assets" / "HumanXR" / "Art" / "Anatomy"

# layer -> (systems, keep ratio). Ratios are scaled by --quality.
LAYERS = {
    "skeleton": (["skeletal"], 0.16),
    "muscles": (["muscular"], 0.14),
    "organs": (["cardiac", "respiratory", "digestive", "urinary", "endocrine"], 0.22),
    "nervous": (["nervous"], 0.10),
    "skin": (["integumentary"], 0.18),
}
ORGAN_LAYERS = {"organs"}

BONES = ["Pelvis", "Spine", "Chest", "Neck", "Head",
         "LeftClavicle", "LeftUpperArm", "LeftForearm", "LeftHand",
         "RightClavicle", "RightUpperArm", "RightForearm", "RightHand",
         "LeftThigh", "LeftShin", "LeftFoot", "RightThigh", "RightShin", "RightFoot"]
PARENT = [-1, 0, 1, 2, 3, 2, 5, 6, 7, 2, 9, 10, 11, 0, 13, 14, 0, 16, 17]
B = {n: i for i, n in enumerate(BONES)}
TORSO = [B["Pelvis"], B["Spine"], B["Chest"], B["Neck"], B["Head"]]
LEFT = [i for i, n in enumerate(BONES) if n.startswith("Left")]
RIGHT = [i for i, n in enumerate(BONES) if n.startswith("Right")]

ADJ = np.eye(len(BONES), dtype=bool)
for c, p in enumerate(PARENT):
    if p >= 0:
        ADJ[c, p] = ADJ[p, c] = True
# muscles such as pectoralis major / latissimus run straight from the trunk to the humerus
for side in ("Left", "Right"):
    ADJ[B["Chest"], B[side + "UpperArm"]] = ADJ[B[side + "UpperArm"], B["Chest"]] = True


# ------------------------------------------------------------------------------------------- OBJ
def read_obj(path):
    """Returns list of (object_name, vertices[N,3] in Unity coords, faces[M,3])."""
    verts, parts = [], []
    name, faces = None, []
    with open(path, "r", encoding="utf-8") as f:
        for line in f:
            if line.startswith("v "):
                _, x, y, z = line.split()[:4]
                verts.append((-float(x), float(y), float(z)))       # right-handed -> Unity left-handed
            elif line.startswith("f "):
                idx = [int(t.split("/")[0]) - 1 for t in line.split()[1:]]
                for k in range(1, len(idx) - 1):
                    faces.append((idx[0], idx[k + 1], idx[k]))     # winding flipped with the mirror
            elif line.startswith("o "):
                if name is not None:
                    parts.append((name, faces))
                name, faces = line[2:].strip(), []
    if name is not None:
        parts.append((name, faces))
    V = np.asarray(verts, dtype=np.float64)
    out = []
    for n, fc in parts:
        F = np.asarray(fc, dtype=np.int64)
        if len(F) == 0:
            continue
        used = np.unique(F)
        remap = np.full(len(V), -1, dtype=np.int64)
        remap[used] = np.arange(len(used))
        out.append((n, V[used], remap[F]))
    return out


def weld(v, f, eps=1e-6):
    key = np.round(v / eps).astype(np.int64)
    _, first, inv = np.unique(key, axis=0, return_index=True, return_inverse=True)
    f2 = inv.reshape(-1)[f]
    keep = (f2[:, 0] != f2[:, 1]) & (f2[:, 1] != f2[:, 2]) & (f2[:, 0] != f2[:, 2])
    return v[first], f2[keep]


def decimate(v, f, ratio, min_faces=48):
    if len(f) <= min_faces:
        return v, f
    target = max(min_faces, int(len(f) * ratio))
    if target >= len(f):
        return v, f
    try:
        v2, f2 = fast_simplification.simplify(v.astype(np.float32), f.astype(np.int32), 1.0 - target / len(f))
        if len(f2) >= 8:
            return v2.astype(np.float64), f2.astype(np.int64)
    except Exception as e:  # keep the original rather than lose a structure
        print("   simplify failed:", e)
    return v, f


def vertex_normals(v, f):
    n = np.zeros_like(v)
    fn = np.cross(v[f[:, 1]] - v[f[:, 0]], v[f[:, 2]] - v[f[:, 0]])
    for k in range(3):
        np.add.at(n, f[:, k], fn)
    # Unity is left-handed and we flipped winding, so the cross product above points inward: negate.
    n = -n
    l = np.linalg.norm(n, axis=1, keepdims=True)
    return n / np.maximum(l, 1e-12)


# ------------------------------------------------------------------------------------- landmarks
def seg_dist(p, a, b):
    ab = b - a
    t = np.clip(((p - a) @ ab) / max(ab @ ab, 1e-12), 0, 1)
    return np.linalg.norm(p - (a + np.outer(t, ab) if p.ndim > 1 else a + t * ab), axis=-1)


def landmarks(skel):
    """skel: dict name -> vertices (Unity coords, undecimated). Person's left side is -x."""
    def get(n):
        if n not in skel:
            raise KeyError("missing bone in skeletal.obj: " + n)
        return skel[n]

    def cap(v, top=True, band=0.03, medial=False):
        y = v[:, 1]
        sel = v[y > y.max() - band] if top else v[y < y.min() + band]
        if medial:
            ax = np.abs(sel[:, 0])
            sel = sel[ax <= np.median(ax)]
        return sel.mean(axis=0)

    L = {}
    for side, s in (("Left", -1), ("Right", 1)):
        hum = get(f"{side}_humerus")
        L[f"{side}Shoulder"] = cap(hum, True, 0.035, medial=True) - [0, 0.012, 0]
        L[f"{side}Elbow"] = cap(hum, False, 0.02) + [0, 0.008, 0]
        fore = np.vstack([get(f"{side}_radius"), get(f"{side}_ulna")])
        L[f"{side}Wrist"] = cap(fore, False, 0.015) + [0, 0.004, 0]
        fem = get(f"{side}_femur")
        L[f"{side}Hip"] = cap(fem, True, 0.04, medial=True) - [0, 0.018, 0]
        knee_f = cap(fem, False, 0.02)
        knee_t = cap(get(f"{side}_tibia"), True, 0.02)
        L[f"{side}Knee"] = (knee_f + knee_t) / 2
        L[f"{side}Ankle"] = get(f"{side}_talus").mean(axis=0)
        # hand / foot ends from the bones beyond the wrist / ankle on this side
        hand = [v for n, v in skel.items() if side_of(n) == side and v.mean(axis=0)[1] < L[f"{side}Wrist"][1] - 0.01
                and abs(v.mean(axis=0)[0]) > 0.17 and v.mean(axis=0)[1] > 0.5]
        hv = np.vstack(hand)
        L[f"{side}HandEnd"] = hv[hv[:, 1] < hv[:, 1].min() + 0.02].mean(axis=0)
        foot = [v for n, v in skel.items() if side_of(n) == side and v.mean(axis=0)[1] < 0.09]
        fv = np.vstack(foot)
        toe = fv[fv[:, 2] > fv[:, 2].max() - 0.03].mean(axis=0)
        L[f"{side}Toe"] = np.array([toe[0], L[f"{side}Ankle"][1] * 0.35, toe[2]])
        clav = get(f"{side}_clavicle")
        ax = np.abs(clav[:, 0])
        L[f"{side}Sternoclavicular"] = clav[ax < ax.min() + 0.012].mean(axis=0)

    L["ShoulderMid"] = (L["LeftShoulder"] + L["RightShoulder"]) / 2
    L["HipMid"] = (L["LeftHip"] + L["RightHip"]) / 2
    L["NeckBase"] = get("Seventh_cervical_vertebra").mean(axis=0)
    L["HeadCenter"] = (get("Left_temporal_bone").mean(axis=0) + get("Right_temporal_bone").mean(axis=0)) / 2
    top = get("Frontal_bone")
    L["HeadTop"] = np.array([L["HeadCenter"][0], top[:, 1].max(), L["HeadCenter"][2]])
    return L


def bone_segments(L):
    hm, sm = L["HipMid"], L["ShoulderMid"]
    seg = {
        "Pelvis": (hm, hm + (sm - hm) * 0.3),
        "Spine": (hm + (sm - hm) * 0.3, hm + (sm - hm) * 0.6),
        "Chest": (sm, L["NeckBase"]),
        "Neck": (L["NeckBase"], L["HeadCenter"]),
        "Head": (L["HeadCenter"], L["HeadTop"]),
    }
    for s in ("Left", "Right"):
        seg[s + "Clavicle"] = (L[s + "Sternoclavicular"], L[s + "Shoulder"])
        seg[s + "UpperArm"] = (L[s + "Shoulder"], L[s + "Elbow"])
        seg[s + "Forearm"] = (L[s + "Elbow"], L[s + "Wrist"])
        seg[s + "Hand"] = (L[s + "Wrist"], L[s + "HandEnd"])
        seg[s + "Thigh"] = (L[s + "Hip"], L[s + "Knee"])
        seg[s + "Shin"] = (L[s + "Knee"], L[s + "Ankle"])
        seg[s + "Foot"] = (L[s + "Ankle"], L[s + "Toe"])
    return seg


# ------------------------------------------------------------------------- skeleton bone -> rig bone
CHEST_WORDS = re.compile(r"rib|stern|manubrium|xiphoid|thoracic|costal", re.I)
GIRDLE_WORDS = re.compile(r"clavicle|scapula", re.I)
NECK_WORDS = re.compile(r"atlas|axis|cervical|hyoid|thyroid|cricoid|arytenoid|epiglott", re.I)
HEAD_WORDS = re.compile(r"mandible|gingiva|tooth|teeth|incisor|canine|molar|skull|cran|ossicle|malleus|incus|stapes", re.I)
PELVIS_WORDS = re.compile(r"sacrum|coccy|hip bone|pubi|ilium|ischium", re.I)


def side_of(name):
    n = name.lower()
    return "Left" if n.startswith("left") or " left " in n or "_left_" in n else \
        "Right" if n.startswith("right") or " right " in n or "_right_" in n else None


def rigid_bone(name, center, seg):
    nm = name.replace("_", " ")
    if NECK_WORDS.search(nm) and "intervertebral" not in nm.lower():
        return B["Neck"]
    if HEAD_WORDS.search(nm):
        return B["Head"]
    if GIRDLE_WORDS.search(nm) and side_of(name) is not None:
        return B[side_of(name) + "Clavicle"]
    if CHEST_WORDS.search(nm) and "intervertebral" not in nm.lower():
        return B["Chest"]
    if "lumbar" in nm.lower() and "intervertebral" not in nm.lower():
        return B["Spine"]
    if PELVIS_WORDS.search(nm):
        return B["Pelvis"]
    if re.search(r"patella", nm, re.I):
        return B[side_of(name) + "Shin"]
    if re.search(r"talus", nm, re.I):
        return B[side_of(name) + "Foot"]
    s = side_of(name)
    if s is not None:
        limbs = [s + n for n in ("UpperArm", "Forearm", "Hand", "Thigh", "Shin", "Foot")]
        d = [seg_dist(center, *seg[l]) for l in limbs]
        if min(d) < 0.09:
            return B[limbs[int(np.argmin(d))]]
    # midline: by height (intervertebral discs, skull bones ...)
    y = center[1]
    if y >= 1.536:
        return B["Head"]
    if y >= 1.448:
        return B["Neck"]
    if y >= 1.15:
        return B["Chest"]
    if y >= 0.98:
        return B["Spine"]
    return B["Pelvis"]


# ------------------------------------------------------------------------------------------ skinning
def smooth_weights(W, f, iters=4):
    n = len(W)
    if n < 3 or iters == 0:
        return W
    i = np.concatenate([f[:, 0], f[:, 1], f[:, 2], f[:, 1], f[:, 2], f[:, 0]])
    j = np.concatenate([f[:, 1], f[:, 2], f[:, 0], f[:, 0], f[:, 1], f[:, 2]])
    A = sp.coo_matrix((np.ones(len(i)), (i, j)), shape=(n, n)).tocsr()
    A.data[:] = 1.0
    deg = np.asarray(A.sum(axis=1)).ravel()
    deg[deg == 0] = 1
    for _ in range(iters):
        W = 0.5 * W + 0.5 * (A @ W) / deg[:, None]
    return W


def soft_weights(v, f, name, layer, tree, labels):
    k = min(16, len(labels))
    d, idx = tree.query(v, k=k)
    lab = labels[idx]
    w = 1.0 / (d + 0.004) ** 3
    acc = np.zeros((len(v), len(BONES)))
    np.add.at(acc, (np.repeat(np.arange(len(v)), k), lab.ravel()), w.ravel())
    allowed = np.ones(len(BONES), dtype=bool)
    s = side_of(name)
    if s == "Left":
        allowed[RIGHT] = False
    elif s == "Right":
        allowed[LEFT] = False
    if layer in ORGAN_LAYERS:
        allowed[:] = False
        allowed[TORSO] = True
    raw = acc.copy()
    acc *= allowed
    empty = acc.sum(axis=1) == 0
    if empty.any():
        # Name and geometry disagree (a few BodyParts3D parts sit on the opposite side to their name):
        # trust the geometry, but keep organs on the trunk.
        if layer in ORGAN_LAYERS:
            acc[empty, B["Chest"]] = 1.0
        else:
            acc[empty] = raw[empty]
        print(f"   note: {name}: {int(empty.sum())} vertices weighted by geometry (side/name mismatch)")
    top = acc.argmax(axis=1)
    acc *= ADJ[top]                     # blend only across one joint
    acc /= acc.sum(axis=1, keepdims=True)
    acc = smooth_weights(acc, f)
    return acc


def top4(W):
    order = np.argsort(-W, axis=1)[:, :4]
    w = np.take_along_axis(W, order, axis=1)
    w[w < 0.02] = 0
    w /= np.maximum(w.sum(axis=1, keepdims=True), 1e-9)
    return order.astype(np.uint8), w.astype(np.float32)


def fps(points, n):
    """Farthest-point sampling: n representative points of a part (used for picking at runtime)."""
    if len(points) <= n:
        return np.arange(len(points))
    chosen = [int(np.argmin(np.linalg.norm(points - points.mean(axis=0), axis=1)))]
    d = np.linalg.norm(points - points[chosen[0]], axis=1)
    for _ in range(n - 1):
        i = int(np.argmax(d))
        chosen.append(i)
        d = np.minimum(d, np.linalg.norm(points - points[i], axis=1))
    return np.array(chosen)


# -------------------------------------------------------------------------------------------- output
def hex_rgb(h):
    h = h.lstrip("#")
    return [int(h[i:i + 2], 16) for i in (0, 2, 4)]


def write_layer(path, parts):
    """parts: list of dicts (see main). Little-endian binary consumed by AnatomyLayerData.cs."""
    V = sum(len(p["v"]) for p in parts)
    I = sum(len(p["f"]) * 3 for p in parts)
    with open(path, "wb") as fh:
        fh.write(b"HXA1")
        fh.write(struct.pack("<iiii", len(parts), V, I, len(BONES)))

        def s(txt):
            b = txt.encode("utf-8")
            fh.write(struct.pack("<H", len(b)))
            fh.write(b)

        for p in parts:
            s(p["name"]); s(p["id"]); s(p["concept"]); s(p["system"])
            fh.write(struct.pack("<i", p["bone"]))
            fh.write(struct.pack("<I", p["bonemask"]))
            fh.write(struct.pack("<3f", *p["center"]))
            fh.write(struct.pack("<ii", p["vstart"], len(p["v"])))
            fh.write(struct.pack("<B", len(p["samples"])))
            for pt, bn in p["samples"]:
                fh.write(struct.pack("<3fB", *pt, bn))
        pos = np.vstack([p["v"] for p in parts]).astype("<f4")
        nrm = np.vstack([p["n"] for p in parts]).astype("<f4")
        col = np.vstack([p["c"] for p in parts]).astype(np.uint8)
        pid = np.concatenate([np.full(len(p["v"]), i, dtype="<f4") for i, p in enumerate(parts)])
        bi = np.vstack([p["bi"] for p in parts]).astype(np.uint8)
        bw = np.vstack([p["bw"] for p in parts]).astype("<f4")
        idx = np.concatenate([(p["f"] + p["vstart"]).ravel() for p in parts]).astype("<u4")
        for arr in (pos, nrm, col, pid, bi, bw, idx):
            fh.write(np.ascontiguousarray(arr).tobytes())
    return V, I // 3


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--quality", type=float, default=1.0, help="multiplies every layer's triangle keep ratio")
    args = ap.parse_args()

    meta = json.loads((SRC / "metadata" / "anatomy-metadata.json").read_text(encoding="utf-8"))
    by_obj = {p["objObjectName"]: p for p in meta["parts"]}
    sys_color = {s["id"]: s["colorHex"] for s in meta["systems"]}
    sys_desc = {s["id"]: s["description"] for s in meta["systems"]}
    OUT.mkdir(parents=True, exist_ok=True)

    def info(obj_name):
        p = by_obj.get(obj_name)
        if p is None:
            base = re.sub(r"_FJ\d+$", "", obj_name).replace("_", " ")
            return base, obj_name, "", None
        return p["name"], p["id"], p.get("conceptId", ""), p

    # ---- skeleton first: landmarks, rigid assignment and the bone-surface KD tree
    print("reading skeletal.obj ...")
    skel_raw = read_obj(SRC / "obj" / "skeletal.obj")
    lm_src = {}
    for n, v, f in skel_raw:
        key = re.sub(r"_FJ\d+$", "", n)
        lm_src.setdefault(key, v)
    L = landmarks(lm_src)
    seg = bone_segments(L)

    rig = {"bones": [], "landmarks": {k: [round(float(x), 5) for x in v] for k, v in L.items()},
           "source": "BodyParts3D 4.0, (c) DBCLS, CC BY 4.0", "facing": "+Z", "leftSide": "-X"}
    for i, n in enumerate(BONES):
        h, t = seg[n]
        rig["bones"].append({"name": n, "parent": PARENT[i],
                             "head": [round(float(x), 5) for x in h], "tail": [round(float(x), 5) for x in t]})

    stats = {}
    tree = labels = None
    for layer, (systems, ratio) in LAYERS.items():
        ratio = min(1.0, ratio * args.quality)
        parts = []
        vstart = 0
        for system in systems:
            raw = skel_raw if system == "skeletal" else read_obj(SRC / "obj" / f"{system}.obj")
            print(f"{layer}: {system} ({len(raw)} parts)")
            rgb = hex_rgb(sys_color.get(system, "#cccccc"))
            for oname, v, f in raw:
                name, pid, concept, _ = info(oname)
                v, f = weld(v, f)
                v, f = decimate(v, f, ratio)
                if len(f) == 0:
                    continue
                center = v.mean(axis=0)
                if system == "skeletal":
                    b = rigid_bone(oname, center, seg)
                    W = np.zeros((len(v), len(BONES)))
                    W[:, b] = 1
                else:
                    W = soft_weights(v, f, oname, layer, tree, labels)
                bi, bw = top4(W)
                mass = W.sum(axis=0) / len(v)
                bone = int(np.argmax(mass))
                mask = int(sum(1 << i for i in range(len(BONES)) if mass[i] >= 0.1))
                # subtle per-part shade so neighbouring structures can be told apart
                shade = 0.86 + 0.28 * ((zlib.crc32(pid.encode()) % 1000) / 1000.0)
                c = np.clip(np.array(rgb) * shade, 0, 255)
                col = np.tile(np.append(c, 255), (len(v), 1))
                si = fps(v, 10 if len(v) > 150 else 6 if len(v) > 40 else 3)
                samples = [(v[k].tolist(), int(bi[k, 0])) for k in si]
                parts.append(dict(name=name, id=pid, concept=concept or "", system=system, bone=bone, bonemask=mask,
                                  center=center.tolist(), vstart=vstart, v=v, f=f, n=vertex_normals(v, f), c=col,
                                  bi=bi, bw=bw, samples=samples))
                vstart += len(v)
        if layer == "skeleton":
            pts = np.vstack([p["v"] for p in parts])
            labels = np.concatenate([np.full(len(p["v"]), p["bone"]) for p in parts])
            tree = cKDTree(pts)
            counts = {}
            for p in parts:
                counts.setdefault(BONES[p["bone"]], []).append(p["name"])
            rig["skeletonAssignment"] = {k: len(v) for k, v in counts.items()}
        V, T = write_layer(OUT / f"anatomy_{layer}.bytes", parts)
        stats[layer] = {"parts": len(parts), "vertices": V, "triangles": T}
        print(f"  -> {len(parts)} parts, {V} verts, {T} tris")

    rig["layers"] = stats
    rig["systemDescriptions"] = sys_desc
    (OUT / "anatomy_rig.json").write_text(json.dumps(rig, indent=1), encoding="utf-8")
    shutil.copy(SRC / "ATTRIBUTION.md", OUT / "ATTRIBUTION_BodyParts3D.md")
    print("landmarks:", {k: np.round(v, 3).tolist() for k, v in L.items()})
    print("skeleton bones per rig bone:", rig["skeletonAssignment"])
    print("written to", OUT)


if __name__ == "__main__":
    main()
