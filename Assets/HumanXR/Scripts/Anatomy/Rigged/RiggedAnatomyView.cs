using System.Collections.Generic;
using UnityEngine;

namespace HumanXR
{
    /// <summary>
    /// View modes, fading, hover/selection and the "muscles at work" visualisation for the
    /// <see cref="SkinnedAnatomyBody"/>. Every structure keeps its BodyParts3D name and FMA concept ID.
    /// </summary>
    public class RiggedAnatomyView : MonoBehaviour, IAnatomyView
    {
        [SerializeField] SkinnedAnatomyBody body;
        [SerializeField] float fadeSpeed = 3f;
        [Tooltip("Joint speed (deg/s) at which muscles spanning that joint glow fully in Movement mode.")]
        [SerializeField] float fullActivitySpeed = 120f;
        [SerializeField] float activityStartSpeed = 25f;

        public ViewMode Mode { get; private set; } = ViewMode.Combined;
        public float GlobalAlpha => _global;
        public bool IsAvailable
        {
            get
            {
                if (body == null) return false;
                body.Load();
                return body.IsLoaded;
            }
        }
        public string SelectedName => _selected != null ? _selected.Name : null;

        float _global, _globalTarget;
        AnatomyPartInfo _selected, _hovered;
        SkinnedAnatomyBody.LayerRuntime _selectedLayer;
        readonly Dictionary<SkinnedAnatomyBody.LayerRuntime, float[]> _activity = new();
        readonly Dictionary<SkinnedAnatomyBody.LayerRuntime, float[]> _visibility = new();
        TextMesh _infoLabel;
        readonly List<TextMesh> _angleLabels = new();

        static readonly (Kp joint, Kp a, Kp c, string name)[] Angles =
        {
            (Kp.LeftElbow, Kp.LeftShoulder, Kp.LeftWrist, "L elbow"), (Kp.RightElbow, Kp.RightShoulder, Kp.RightWrist, "R elbow"),
            (Kp.LeftKnee, Kp.LeftHip, Kp.LeftAnkle, "L knee"), (Kp.RightKnee, Kp.RightHip, Kp.RightAnkle, "R knee"),
        };

        void Awake()
        {
            if (body != null) body.Load();
            _infoLabel = Labels.Create("SelectionLabel", transform, 0.011f, TextAnchor.LowerCenter);
            _infoLabel.gameObject.SetActive(false);
            for (int i = 0; i < Angles.Length; i++)
            {
                var tm = Labels.Create("Angle_" + Angles[i].name, transform, 0.008f, TextAnchor.MiddleLeft);
                tm.gameObject.SetActive(false);
                _angleLabels.Add(tm);
            }
        }

        public void SetMode(ViewMode m) => Mode = m;
        public void CycleMode() => Mode = (ViewMode)(((int)Mode + 1) % System.Enum.GetValues(typeof(ViewMode)).Length);
        public void SetVisible(bool visible) => _globalTarget = visible ? 1f : 0f;
        public void ClearSelection() { _selected = null; _selectedLayer = null; }

        float LayerAlpha(AnatomyLayer layer) => (Mode, layer) switch
        {
            (ViewMode.Skeleton, AnatomyLayer.Skeleton) => 0.95f,
            (ViewMode.Muscles, AnatomyLayer.Muscles) => 0.85f,
            (ViewMode.Muscles, AnatomyLayer.Skeleton) => 0.2f,
            (ViewMode.Organs, AnatomyLayer.Organs) => 0.9f,
            (ViewMode.Organs, AnatomyLayer.Nervous) => 0.55f,
            (ViewMode.Organs, AnatomyLayer.Skeleton) => 0.22f,
            (ViewMode.Combined, AnatomyLayer.Skeleton) => 0.75f,
            (ViewMode.Combined, AnatomyLayer.Muscles) => 0.3f,
            (ViewMode.Combined, AnatomyLayer.Organs) => 0.65f,
            (ViewMode.Movement, AnatomyLayer.Skeleton) => 0.55f,
            (ViewMode.Movement, AnatomyLayer.Muscles) => 0.35f,
            _ => 0f
        };

        public void UpdateView(BodyPose3D pose, BodyProfile profile, bool poseFresh, Transform viewer)
        {
            if (!IsAvailable) return;
            _global = Mathf.MoveTowards(_global, _globalTarget, fadeSpeed * Time.deltaTime);
            if (poseFresh && pose.HasTorso) body.UpdatePose(pose, profile);

            float dt = Time.deltaTime;
            foreach (var l in body.Layers)
            {
                body.SetLayerAlpha(l, LayerAlpha(l.Data.Layer) * _global);
                if (!_activity.TryGetValue(l, out var act)) { act = new float[l.Data.Parts.Length]; _activity[l] = act; }
                if (!_visibility.TryGetValue(l, out var vis)) { vis = new float[l.Data.Parts.Length]; _visibility[l] = vis; }
                bool movement = Mode == ViewMode.Movement && l.Data.Layer == AnatomyLayer.Muscles;
                foreach (var p in l.Data.Parts)
                {
                    // Structures carried by unobserved (inferred) limbs are drawn faintly, never as fact.
                    float targetVis = Mathf.Lerp(0.3f, 1f, body.BoneConfidence[p.Bone]);
                    vis[p.Index] = Mathf.MoveTowards(vis[p.Index], targetVis, dt * 2f);
                    float a = movement ? Activity(p) : 0f;
                    act[p.Index] = a > act[p.Index] ? Mathf.Lerp(act[p.Index], a, 0.5f) : Mathf.MoveTowards(act[p.Index], a, dt * 1.5f);
                    byte hl = (byte)(p == _selected && l == _selectedLayer ? 255 : p == _hovered ? 110 : 0);
                    l.State[p.Index] = new Color32(hl, (byte)(act[p.Index] * 255), (byte)(vis[p.Index] * 255), 255);
                }
                body.PushState(l);
            }
            _hovered = null;
            UpdateLabels(pose, viewer);
        }

        /// <summary>0..1: how fast the joints this muscle spans are moving.</summary>
        float Activity(AnatomyPartInfo p)
        {
            float speed = 0f;
            for (int b = 0; b < body.BoneCount; b++)
            {
                if ((p.BoneMask & (1u << b)) == 0) continue;
                int parent = body.BoneParent[b];
                // Muscle spans the joint between b and its parent, or b is the part's own bone (moves its proximal joint).
                if (parent >= 0 && ((p.BoneMask & (1u << parent)) != 0 || b == p.Bone)) speed = Mathf.Max(speed, body.BoneAngularSpeed[b]);
            }
            // Muscles on a single segment act on the joint below it too (e.g. biceps -> elbow).
            for (int b = 0; b < body.BoneCount; b++)
                if (body.BoneParent[b] == p.Bone) speed = Mathf.Max(speed, body.BoneAngularSpeed[b] * 0.8f);
            return Mathf.Clamp01((speed - activityStartSpeed) / Mathf.Max(1f, fullActivitySpeed - activityStartSpeed));
        }

        public bool Hover(Ray ray, out Vector3 point)
        {
            point = default;
            if (!IsAvailable || _global < 0.3f) return false;
            if (!body.Pick(ray, 0.25f, out _, out var part, out point)) return false;
            _hovered = part;
            return true;
        }

        public void SelectAlong(Ray ray)
        {
            if (!IsAvailable || _global < 0.3f) return;
            if (!body.Pick(ray, 0.25f, out var layer, out var part, out _) || (part == _selected && layer == _selectedLayer)) { ClearSelection(); return; }
            _selected = part; _selectedLayer = layer;
            Debug.Log($"[HumanXR] Selected {part.Name} ({part.Id}, {part.ConceptId}, {part.System})");
        }

        void UpdateLabels(BodyPose3D pose, Transform viewer)
        {
            bool show = _global > 0.5f && pose.HasTorso;
            bool sel = show && _selected != null;
            _infoLabel.gameObject.SetActive(sel);
            if (sel)
            {
                string sys = System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(_selected.System);
                _infoLabel.text = $"<b>{_selected.Name}</b>\n<size=48>{sys} system  ·  {_selected.ConceptId}</size>";
                Place(_infoLabel.transform, body.PartCenter(_selected) + Vector3.up * 0.1f, viewer);
            }
            for (int i = 0; i < Angles.Length; i++)
            {
                var (j, a, c, name) = Angles[i];
                bool on = show && Mode == ViewMode.Movement && pose.Valid[(int)j] && pose.Valid[(int)a] && pose.Valid[(int)c];
                _angleLabels[i].gameObject.SetActive(on);
                if (!on) continue;
                _angleLabels[i].text = $"{name} {RayMath.JointAngle(pose[a], pose[j], pose[c]):F0}°";
                Place(_angleLabels[i].transform, pose[j] + pose.Right * (name[0] == 'L' ? -0.07f : 0.07f), viewer);
            }
        }

        static void Place(Transform t, Vector3 pos, Transform viewer)
        {
            t.position = pos;
            if (viewer != null) t.rotation = Quaternion.LookRotation(pos - viewer.position, Vector3.up);
        }
    }
}
