using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace HumanXR
{
    /// <summary>
    /// Optional CSV log of tracking results for evaluation (jitter, continuity, latency).
    /// Records numbers only - never camera images. Off by default; only enable with participant consent.
    /// Files go to Application.persistentDataPath (on Quest: /sdcard/Android/data/&lt;package&gt;/files).
    /// </summary>
    public class TrackingRecorder : IDisposable
    {
        StreamWriter _w;
        readonly StringBuilder _sb = new();
        public bool IsRecording => _w != null;
        public string FilePath { get; private set; }

        public void Start()
        {
            if (_w != null) return;
            FilePath = Path.Combine(Application.persistentDataPath, $"HumanXR_tracking_{DateTime.Now:yyyyMMdd_HHmmss}.csv");
            _w = new StreamWriter(FilePath, false, Encoding.UTF8);
            _sb.Clear().Append("capture_time,state,target_id,score,depth_m,inference_ms,latency_ms");
            for (int k = 0; k < Coco.Count; k++)
            {
                var n = ((Kp)k).ToString();
                _sb.Append($",{n}_u,{n}_v,{n}_conf,{n}_x,{n}_y,{n}_z,{n}_valid");
            }
            _w.WriteLine(_sb.ToString());
        }

        public void Stop() { _w?.Dispose(); _w = null; }
        public void Dispose() => Stop();

        public void Write(double captureTime, TrackingState state, int targetId, PersonDetection det, BodyPose3D pose, float inferenceMs, float latencyMs)
        {
            if (_w == null) return;
            var ci = CultureInfo.InvariantCulture;
            _sb.Clear();
            _sb.Append(captureTime.ToString("F4", ci)).Append(',').Append(state).Append(',').Append(targetId).Append(',')
               .Append(det.Score.ToString("F3", ci)).Append(',').Append(pose.Depth.ToString("F3", ci)).Append(',')
               .Append(inferenceMs.ToString("F1", ci)).Append(',').Append(latencyMs.ToString("F1", ci));
            for (int k = 0; k < Coco.Count; k++)
            {
                var p = pose.Joints[k];
                _sb.Append(',').Append(det.Keypoints[k].x.ToString("F4", ci)).Append(',').Append(det.Keypoints[k].y.ToString("F4", ci))
                   .Append(',').Append(det.Confidence[k].ToString("F3", ci))
                   .Append(',').Append(p.x.ToString("F4", ci)).Append(',').Append(p.y.ToString("F4", ci)).Append(',').Append(p.z.ToString("F4", ci))
                   .Append(',').Append(pose.Valid[k] ? 1 : 0);
            }
            _w.WriteLine(_sb.ToString());
        }
    }
}
