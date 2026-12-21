using UnityEngine;

namespace HumanXR
{
    /// <summary>
    /// The MVP visual: joints + bones of the reconstructed 3D pose, coloured by keypoint confidence
    /// (green = confident, red = weak, grey = inferred). Low-confidence joints are hidden, not guessed.
    /// </summary>
    public class StickFigureRenderer : MonoBehaviour
    {
        [SerializeField] Material material;
        [SerializeField] float jointSize = 0.05f;
        [SerializeField] float boneWidth = 0.015f;

        Transform[] _joints;
        Renderer[] _jointRenderers;
        LineRenderer[] _bones;
        MaterialPropertyBlock _mpb;
        static readonly int ColorId = Shader.PropertyToID("_BaseColor");

        void Awake()
        {
            _mpb = new MaterialPropertyBlock();
            _joints = new Transform[Coco.Count];
            _jointRenderers = new Renderer[Coco.Count];
            for (int k = 0; k < Coco.Count; k++)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                Destroy(go.GetComponent<Collider>());
                go.name = "kp_" + (Kp)k;
                go.transform.SetParent(transform, false);
                go.transform.localScale = Vector3.one * (k <= (int)Kp.RightEar ? jointSize * 0.5f : jointSize);
                _jointRenderers[k] = go.GetComponent<Renderer>();
                _jointRenderers[k].sharedMaterial = material;
                _joints[k] = go.transform;
            }
            _bones = new LineRenderer[Coco.Bones.Length + 1];
            for (int i = 0; i < _bones.Length; i++)
            {
                var go = new GameObject("bone_" + i);
                go.transform.SetParent(transform, false);
                var lr = go.AddComponent<LineRenderer>();
                lr.sharedMaterial = material;
                lr.positionCount = 2;
                lr.widthMultiplier = boneWidth;
                lr.useWorldSpace = true;
                lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                _bones[i] = lr;
            }
            SetVisible(false);
        }

        public void SetVisible(bool v) => gameObject.SetActive(v);

        static Color ConfColor(float c, bool inferred) =>
            inferred ? new Color(0.6f, 0.6f, 0.6f, 0.5f) : Color.Lerp(new Color(1f, 0.25f, 0.2f), new Color(0.2f, 1f, 0.4f), Mathf.InverseLerp(0.35f, 0.9f, c));

        public void Render(BodyPose3D pose)
        {
            for (int k = 0; k < Coco.Count; k++)
            {
                bool on = pose.Usable((Kp)k);
                _joints[k].gameObject.SetActive(on);
                if (!on) continue;
                _joints[k].position = pose.Joints[k];
                _mpb.SetColor(ColorId, ConfColor(pose.Confidence[k], pose.Inferred[k]));
                _jointRenderers[k].SetPropertyBlock(_mpb);
            }
            for (int i = 0; i < Coco.Bones.Length; i++)
            {
                var (a, b) = Coco.Bones[i];
                SetBone(_bones[i], pose.Usable(a) && pose.Usable(b), pose[a], pose[b],
                    ConfColor(Mathf.Min(pose.Confidence[(int)a], pose.Confidence[(int)b]), pose.Inferred[(int)a] || pose.Inferred[(int)b]));
            }
            // Neck -> head
            SetBone(_bones[^1], pose.HasTorso, pose.ShoulderMid, pose.HeadCenter, Color.cyan);
        }

        static void SetBone(LineRenderer lr, bool on, Vector3 a, Vector3 b, Color c)
        {
            lr.enabled = on;
            if (!on) return;
            lr.SetPosition(0, a); lr.SetPosition(1, b);
            lr.startColor = lr.endColor = c;
        }
    }
}
