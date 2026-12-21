using System.Collections.Generic;
using UnityEngine;

namespace HumanXR
{
    public enum ViewMode { Skeleton, Muscles, Organs, Combined, Movement }

    /// <summary>
    /// Layer visibility per view mode, tracking-loss fading, selection/highlighting and joint-angle readouts.
    /// </summary>
    public class AnatomyViewController : MonoBehaviour, IAnatomyView
    {
        [SerializeField] ProceduralAnatomyBody body;
        [SerializeField] float fadeSpeed = 4f;
        [Tooltip("Degrees per second above which a joint counts as 'moving' in Movement mode.")]
        [SerializeField] float movingThreshold = 35f;

        public ViewMode Mode { get; private set; } = ViewMode.Combined;
        public AnatomyPart Selected { get; private set; }
        public float GlobalAlpha => _global;

        float _global, _globalTarget;
        readonly Dictionary<Kp, float> _angles = new(), _prevAngles = new(), _angularSpeed = new();
        readonly HashSet<Kp> _moving = new();
        double _prevAngleTime;
        TextMesh _infoLabel;
        readonly Dictionary<Kp, TextMesh> _angleLabels = new();

        static readonly (Kp joint, Kp a, Kp c)[] AngleJoints =
        {
            (Kp.LeftElbow, Kp.LeftShoulder, Kp.LeftWrist), (Kp.RightElbow, Kp.RightShoulder, Kp.RightWrist),
            (Kp.LeftKnee, Kp.LeftHip, Kp.LeftAnkle), (Kp.RightKnee, Kp.RightHip, Kp.RightAnkle),
        };

        void Awake()
        {
            _infoLabel = MakeLabel("SelectionLabel", 0.012f, TextAnchor.LowerCenter);
            foreach (var (j, _, _) in AngleJoints) _angleLabels[j] = MakeLabel("Angle_" + j, 0.008f, TextAnchor.MiddleLeft);
            _angleLabels[Kp.LeftShoulder] = MakeLabel("Angle_LShoulder", 0.008f, TextAnchor.MiddleLeft);
            _angleLabels[Kp.RightShoulder] = MakeLabel("Angle_RShoulder", 0.008f, TextAnchor.MiddleLeft);
        }

        TextMesh MakeLabel(string name, float size, TextAnchor anchor)
        {
            var tm = Labels.Create(name, transform, size, anchor);
            tm.gameObject.SetActive(false);
            return tm;
        }

        public void SetMode(ViewMode m) => Mode = m;
        public void CycleMode() => Mode = (ViewMode)(((int)Mode + 1) % System.Enum.GetValues(typeof(ViewMode)).Length);

        /// <summary>Show (1) or fade out (0) the whole overlay, e.g. when tracking is lost.</summary>
        public void SetVisible(bool visible) => _globalTarget = visible ? 1f : 0f;

        public void Select(AnatomyPart part) => Selected = part == Selected ? null : part;

        public bool Hover(Ray ray, out Vector3 point)
        {
            var hit = Raycast(ray);
            point = hit != null ? hit.transform.position : default;
            return hit != null;
        }

        public void SelectAlong(Ray ray) => Select(Raycast(ray));
        public void ClearSelection() => Selected = null;
        public string SelectedName => Selected != null ? Selected.DisplayName : null;

        public AnatomyPart Raycast(Ray ray, float maxDist = 10f)
        {
            var hits = Physics.RaycastAll(ray, maxDist, ~0, QueryTriggerInteraction.Collide);
            AnatomyPart best = null; float bestD = float.MaxValue;
            foreach (var h in hits)
            {
                var p = h.collider.GetComponent<AnatomyPart>();
                if (p == null || p.Alpha < 0.25f) continue;
                if (h.distance < bestD) { bestD = h.distance; best = p; }
            }
            return best;
        }

        float LayerAlpha(AnatomySystem s) => (Mode, s) switch
        {
            (ViewMode.Skeleton, AnatomySystem.Skeleton) => 0.9f,
            (ViewMode.Skeleton, AnatomySystem.Joint) => 0.9f,
            (ViewMode.Muscles, AnatomySystem.Muscle) => 0.75f,
            (ViewMode.Muscles, AnatomySystem.Skeleton) => 0.15f,
            (ViewMode.Organs, AnatomySystem.Organ) => 0.85f,
            (ViewMode.Organs, AnatomySystem.Skeleton) => 0.2f,
            (ViewMode.Combined, AnatomySystem.Skeleton) => 0.7f,
            (ViewMode.Combined, AnatomySystem.Muscle) => 0.35f,
            (ViewMode.Combined, AnatomySystem.Organ) => 0.6f,
            (ViewMode.Movement, AnatomySystem.Skeleton) => 0.6f,
            (ViewMode.Movement, AnatomySystem.Joint) => 0.9f,
            (ViewMode.Movement, AnatomySystem.Muscle) => 0.12f,
            _ => 0f
        };

        public void UpdateView(BodyPose3D pose, BodyProfile profile, bool poseFresh, Transform viewer)
        {
            _global = Mathf.MoveTowards(_global, _globalTarget, fadeSpeed * Time.deltaTime);
            if (poseFresh && pose.HasTorso)
            {
                body.UpdatePose(pose, profile);
                UpdateAngles(pose);
            }

            foreach (var part in body.Parts)
            {
                float a = 0f;
                bool highlight = part == Selected;
                if (body.IsPlaced(part))
                {
                    a = LayerAlpha(part.BodySystem);
                    if (Mode == ViewMode.Movement && part.BodySystem == AnatomySystem.Muscle && Moving(part)) { a = 0.85f; highlight = true; }
                    if (Mode == ViewMode.Movement && part.BodySystem == AnatomySystem.Joint && Moving(part)) highlight = true;
                    if (body.IsInferred(part)) a *= 0.35f;   // never present guessed anatomy as confidently as observed
                    if (part == Selected) a = Mathf.Max(a, 0.6f);
                }
                part.Apply(a * _global, highlight);
            }

            UpdateLabels(pose, viewer);
        }

        bool Moving(AnatomyPart p)
        {
            foreach (var j in p.RelatedJoints) if (_moving.Contains(j)) return true;
            return false;
        }

        void UpdateAngles(BodyPose3D pose)
        {
            double t = pose.Time;
            float dt = (float)(t - _prevAngleTime);
            _angles.Clear();
            foreach (var (j, a, c) in AngleJoints)
                if (pose.Valid[(int)j] && pose.Valid[(int)a] && pose.Valid[(int)c])
                    _angles[j] = RayMath.JointAngle(pose[a], pose[j], pose[c]);
            // Shoulder abduction/flexion: angle between upper arm and the trunk's downward axis.
            if (pose.Valid[(int)Kp.LeftElbow]) _angles[Kp.LeftShoulder] = Vector3.Angle(-pose.Up, pose[Kp.LeftElbow] - pose[Kp.LeftShoulder]);
            if (pose.Valid[(int)Kp.RightElbow]) _angles[Kp.RightShoulder] = Vector3.Angle(-pose.Up, pose[Kp.RightElbow] - pose[Kp.RightShoulder]);
            // Hip flexion (thigh vs trunk), relevant for squats.
            if (pose.Valid[(int)Kp.LeftKnee] && pose.Valid[(int)Kp.LeftHip]) _angles[Kp.LeftHip] = Vector3.Angle(-pose.Up, pose[Kp.LeftKnee] - pose[Kp.LeftHip]);
            if (pose.Valid[(int)Kp.RightKnee] && pose.Valid[(int)Kp.RightHip]) _angles[Kp.RightHip] = Vector3.Angle(-pose.Up, pose[Kp.RightKnee] - pose[Kp.RightHip]);

            _moving.Clear();
            if (dt > 1e-3f && dt < 0.5f)
                foreach (var kv in _angles)
                    if (_prevAngles.TryGetValue(kv.Key, out float prev))
                    {
                        float speed = Mathf.Abs(kv.Value - prev) / dt;
                        _angularSpeed[kv.Key] = Mathf.Lerp(_angularSpeed.TryGetValue(kv.Key, out var s) ? s : 0, speed, 0.3f);
                        if (_angularSpeed[kv.Key] > movingThreshold) _moving.Add(kv.Key);
                    }
            _prevAngles.Clear();
            foreach (var kv in _angles) _prevAngles[kv.Key] = kv.Value;
            _prevAngleTime = t;
        }

        void UpdateLabels(BodyPose3D pose, Transform viewer)
        {
            bool show = _global > 0.5f && pose.HasTorso;
            // Joint angle labels: Movement mode only, and only when all landmarks were confident.
            foreach (var kv in _angleLabels)
            {
                bool on = show && Mode == ViewMode.Movement && _angles.TryGetValue(kv.Key, out _);
                kv.Value.gameObject.SetActive(on);
                if (!on) continue;
                var name = kv.Key is Kp.LeftShoulder or Kp.RightShoulder ? "abd/flex" : "";
                kv.Value.text = $"{Coco.Name(kv.Key)} {_angles[kv.Key]:F0}° {name}";
                kv.Value.color = _moving.Contains(kv.Key) ? new Color(1f, 0.9f, 0.3f) : Color.white;
                Place(kv.Value.transform, pose[kv.Key] + pose.Right * (kv.Key.ToString().StartsWith("Left") ? -0.06f : 0.06f), viewer);
            }

            bool sel = show && Selected != null && Selected.Alpha > 0.05f;
            _infoLabel.gameObject.SetActive(sel);
            if (sel)
            {
                _infoLabel.text = $"<b>{Selected.DisplayName}</b>\n{Wrap(Selected.Description, 42)}";
                Place(_infoLabel.transform, Selected.transform.position + Vector3.up * 0.12f, viewer);
            }
        }

        static void Place(Transform t, Vector3 pos, Transform viewer)
        {
            t.position = pos;
            if (viewer != null) t.rotation = Quaternion.LookRotation(pos - viewer.position, Vector3.up);
        }

        static string Wrap(string s, int width)
        {
            var sb = new System.Text.StringBuilder();
            int line = 0;
            foreach (var w in s.Split(' '))
            {
                if (line + w.Length > width) { sb.Append('\n'); line = 0; }
                sb.Append(w).Append(' '); line += w.Length + 1;
            }
            return sb.ToString().TrimEnd();
        }
    }
}
