"""
Simplifies the BodyParts3D exhibit meshes to a Meta Quest budget, part by part.

Every structure (one `o` object in Art/BodyParts3D/<system>.obj) is simplified on its own, so all
2,234 parts stay separate and selectable. Output: 3d/bodyparts3d_quest/<system>.obj (outside Assets/,
read by the Unity menu HumanXR > Exhibit > Bake BodyParts3D Body For Quest).

Run from the project root:
  uv run --python 3.12 --with numpy --with fast-simplification python Assets/HumanXR/Tools~/decimate_bodyparts3d_quest.py

Coordinates are left exactly as in the source (metres, Y-up, feet at Y=0, body facing +Z, body's right
at -X). The Unity bake mirrors X so the body's right side ends up on its right in Unity.
"""
import os
import sys
import time

import numpy as np
import fast_simplification

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..", ".."))
SRC = os.path.join(ROOT, "Assets", "HumanXR", "Art", "BodyParts3D")
DST = os.path.join(ROOT, "3d", "bodyparts3d_quest")

# Fraction of triangles kept per system. About 480k triangles in total (source: 2.29M).
KEEP = {
    "skeletal": 0.25, "muscular": 0.20, "arterial": 0.15, "venous": 0.15, "nervous": 0.15,
    "cardiac": 0.30, "connective": 0.30, "digestive": 0.30, "endocrine": 0.40, "integumentary": 0.30,
    "lymphatic": 0.40, "reproductive": 0.40, "respiratory": 0.30, "sensory": 0.30, "urinary": 0.40,
}
MIN_TRIS = 80  # small parts keep at least this many triangles (or all of them)


def read_obj(path):
    verts = []
    objects = []  # (name, [triangles as global vertex indices])
    cur = None
    with open(path, encoding="utf-8") as f:
        for line in f:
            if line.startswith("v "):
                p = line.split()
                verts.append((float(p[1]), float(p[2]), float(p[3])))
            elif line.startswith("o "):
                cur = (line[2:].strip(), [])
                objects.append(cur)
            elif line.startswith("f ") and cur is not None:
                idx = [int(b.split("/")[0]) - 1 for b in line.split()[1:]]
                for i in range(1, len(idx) - 1):
                    cur[1].append((idx[0], idx[i], idx[i + 1]))
    return np.asarray(verts, dtype=np.float64), objects


def simplify(points, tris, keep):
    n = len(tris)
    ratio = max(keep, min(1.0, MIN_TRIS / max(n, 1)))
    if ratio >= 0.999 or n < 8:
        return points, tris
    try:
        p, t = fast_simplification.simplify(points.astype(np.float32), tris.astype(np.int32), 1.0 - ratio)
    except Exception as e:  # keep the original part rather than lose it
        print(f"    keep original ({e})")
        return points, tris
    if len(t) == 0:
        return points, tris
    return p, t


def main():
    os.makedirs(DST, exist_ok=True)
    total_in = total_out = parts = 0
    t0 = time.time()
    for system, keep in KEEP.items():
        src = os.path.join(SRC, system + ".obj")
        if not os.path.exists(src):
            print("missing", src)
            continue
        verts, objects = read_obj(src)
        out_lines = [f"# BodyParts3D 4.0 - {system}, simplified for Meta Quest (keep {keep:.2f})\n",
                     "# Units: meters, Y-up, origin at feet (Y=0). License: CC BY 4.0\n"]
        base = 1
        s_in = s_out = 0
        for name, tri_list in objects:
            if not tri_list:
                continue
            tri = np.asarray(tri_list, dtype=np.int64)
            used, inv = np.unique(tri, return_inverse=True)
            pts = verts[used]
            local = inv.reshape(-1, 3)
            p, t = simplify(pts, local, keep)
            out_lines.append(f"o {name}\n")
            out_lines.extend(f"v {x:.5f} {y:.5f} {z:.5f}\n" for x, y, z in p)
            out_lines.extend(f"f {a + base} {b + base} {c + base}\n" for a, b, c in t)
            base += len(p)
            s_in += len(local)
            s_out += len(t)
            parts += 1
        with open(os.path.join(DST, system + ".obj"), "w", encoding="utf-8") as f:
            f.writelines(out_lines)
        total_in += s_in
        total_out += s_out
        print(f"{system:14s} parts {len(objects):4d}  tris {s_in:8,d} -> {s_out:8,d}")
    print(f"TOTAL parts {parts}  tris {total_in:,d} -> {total_out:,d}  ({time.time() - t0:.0f} s)")


if __name__ == "__main__":
    sys.exit(main())
