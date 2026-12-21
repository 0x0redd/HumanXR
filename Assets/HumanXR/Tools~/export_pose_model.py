"""
Export a YOLO-pose model (COCO-17 keypoints) to ONNX for Unity Inference Engine.

Run from the Unity project root (PyTorch needs Python 3.10-3.12; the uv command picks one for you):

    uv run --python 3.12 --with ultralytics --with onnx --with onnxslim Assets/HumanXR/Tools~/export_pose_model.py
    # or:  py -3.12 -m pip install ultralytics onnx onnxslim  &&  py -3.12 Assets/HumanXR/Tools~/export_pose_model.py

Options:  --model yolo11s-pose.pt   (more accurate, slower)   --imgsz 256|320|416|640

Licence note: Ultralytics models/weights are AGPL-3.0 (fine for academic work; check before any commercial use).
"""
import argparse
import shutil
from pathlib import Path

from ultralytics import YOLO

parser = argparse.ArgumentParser()
parser.add_argument("--model", default="yolo11n-pose.pt", help="Ultralytics pose checkpoint (downloaded automatically)")
parser.add_argument("--imgsz", type=int, default=320, help="square input size; 320 is a good Quest 3S starting point")
parser.add_argument("--opset", type=int, default=15)
args = parser.parse_args()

out_dir = Path(__file__).resolve().parents[1] / "ML" / "Models"
out_dir.mkdir(parents=True, exist_ok=True)

model = YOLO(args.model)
# Static shape, no embedded NMS: HumanXR's YoloPoseDecoder does the (cheap) single-target NMS in C#.
onnx_path = Path(model.export(format="onnx", imgsz=args.imgsz, opset=args.opset, simplify=True, dynamic=False, nms=False))

target = out_dir / f"{Path(args.model).stem}-{args.imgsz}.onnx"
shutil.copy(onnx_path, target)
print(f"\nSaved {target}\nIn Unity: HumanXR > Assign Pose Model To Scene (or drag it onto 'Pose Estimator > Model Asset').")
