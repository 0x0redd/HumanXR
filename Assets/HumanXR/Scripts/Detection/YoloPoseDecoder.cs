using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;

namespace HumanXR
{
    /// <summary>
    /// Decodes Ultralytics YOLO-pose ONNX outputs (COCO-17 keypoints).
    /// Supported layouts:
    ///  - raw  [1, 56, N] or [1, N, 56] : cx, cy, w, h, score, 17 x (x, y, conf)     (YOLOv8/11-pose)
    ///  - e2e  [1, K, 57]               : x1, y1, x2, y2, score, class, 17 x (x, y, conf) (NMS-free exports, e.g. YOLO26)
    /// Coordinates are model-input pixels; keypoint confidences are already sigmoid-ed by the export.
    /// </summary>
    public class YoloPoseDecoder
    {
        public float ScoreThreshold = 0.4f;
        public float NmsIou = 0.5f;
        public int MaxPeople = 4;

        readonly List<int> _candidates = new();
        readonly List<PersonDetection> _pool = new();

        public enum Layout { Unknown, RawChannelsFirst, RawChannelsLast, EndToEnd }

        public static Layout DetectLayout(int d1, int d2)
        {
            if (d2 == 57) return Layout.EndToEnd;
            if (d1 == 56) return Layout.RawChannelsFirst;
            if (d2 == 56) return Layout.RawChannelsLast;
            return Layout.Unknown;
        }

        /// <param name="data">Flattened output tensor.</param>
        /// <param name="d1">Shape[1].</param> <param name="d2">Shape[2].</param>
        public void Decode(NativeArray<float>.ReadOnly data, int d1, int d2, in Letterbox lb, List<PersonDetection> output)
        {
            output.Clear();
            var layout = DetectLayout(d1, d2);
            if (layout == Layout.Unknown)
            {
                Debug.LogError($"[HumanXR] Unsupported pose model output shape [1,{d1},{d2}]. Expected a COCO-17 YOLO-pose export.");
                return;
            }

            int n = layout == Layout.RawChannelsFirst ? d2 : d1;   // number of candidates
            int f = layout == Layout.RawChannelsFirst ? d1 : d2;   // features per candidate
            bool cf = layout == Layout.RawChannelsFirst;
            float At(int i, int c) => cf ? data[c * n + i] : data[i * f + c];

            _candidates.Clear();
            for (int i = 0; i < n; i++)
                if (At(i, 4) >= ScoreThreshold) _candidates.Add(i);
            _candidates.Sort((a, b) => At(b, 4).CompareTo(At(a, 4)));

            int kpBase = layout == Layout.EndToEnd ? 6 : 5;
            var boxes = new List<Rect>(MaxPeople); // model-space boxes for NMS (small, MaxPeople)
            foreach (int i in _candidates)
            {
                if (output.Count >= MaxPeople) break;
                float cx, cy, w, h;
                if (layout == Layout.EndToEnd)
                {
                    float x1 = At(i, 0), y1 = At(i, 1), x2 = At(i, 2), y2 = At(i, 3);
                    cx = (x1 + x2) * 0.5f; cy = (y1 + y2) * 0.5f; w = x2 - x1; h = y2 - y1;
                }
                else { cx = At(i, 0); cy = At(i, 1); w = At(i, 2); h = At(i, 3); }

                var box = new Rect(cx - w * 0.5f, cy - h * 0.5f, w, h);
                bool suppressed = false;
                if (layout != Layout.EndToEnd)
                    foreach (var kept in boxes)
                        if (IoU(box, kept) > NmsIou) { suppressed = true; break; }
                if (suppressed) continue;
                boxes.Add(box);

                var p = Rent(output.Count);
                p.Score = At(i, 4);
                p.Box = lb.ModelBoxToViewport(cx, cy, w, h);
                for (int k = 0; k < Coco.Count; k++)
                {
                    int c = kpBase + k * 3;
                    p.Keypoints[k] = lb.ModelToViewport(At(i, c), At(i, c + 1));
                    p.Confidence[k] = At(i, c + 2);
                }
                output.Add(p);
            }
        }

        PersonDetection Rent(int index)
        {
            while (_pool.Count <= index) _pool.Add(new PersonDetection());
            return _pool[index];
        }

        public static float IoU(Rect a, Rect b)
        {
            float ix = Mathf.Max(0, Mathf.Min(a.xMax, b.xMax) - Mathf.Max(a.xMin, b.xMin));
            float iy = Mathf.Max(0, Mathf.Min(a.yMax, b.yMax) - Mathf.Max(a.yMin, b.yMin));
            float inter = ix * iy;
            float union = a.width * a.height + b.width * b.height - inter;
            return union <= 0 ? 0 : inter / union;
        }
    }
}
