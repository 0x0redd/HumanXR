using UnityEngine;

namespace HumanXR
{
    public enum AnatomySystem { Skeleton, Joint, Muscle, Organ }

    /// <summary>One selectable anatomical structure (a bone, muscle group or organ) with a stable ID.</summary>
    [DisallowMultipleComponent]
    public class AnatomyPart : MonoBehaviour
    {
        public string Id;
        public string DisplayName;
        public AnatomySystem BodySystem;
        [TextArea] public string Description;
        public Color BaseColor = Color.white;
        [Tooltip("Joints whose movement this structure produces or follows (used by Movement mode).")]
        public Kp[] RelatedJoints = System.Array.Empty<Kp>();

        Renderer _renderer;
        Collider _collider;
        MaterialPropertyBlock _mpb;
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int EmissionId = Shader.PropertyToID("_EmissionColor");

        public bool Highlighted { get; private set; }
        public float Alpha { get; private set; } = 1f;

        void Awake()
        {
            _renderer = GetComponent<Renderer>();
            _collider = GetComponent<Collider>();
            _mpb = new MaterialPropertyBlock();
        }

        /// <param name="alpha">0 hides the part (and disables its collider so it cannot be selected).</param>
        public void Apply(float alpha, bool highlighted)
        {
            if (_renderer == null) Awake();
            Alpha = alpha; Highlighted = highlighted;
            bool visible = alpha > 0.01f;
            _renderer.enabled = visible;
            if (_collider != null) _collider.enabled = alpha > 0.25f;
            if (!visible) return;
            var c = highlighted ? Color.Lerp(BaseColor, new Color(1f, 0.95f, 0.3f), 0.65f) : BaseColor;
            c.a = highlighted ? Mathf.Max(alpha, 0.9f) : alpha;
            _renderer.GetPropertyBlock(_mpb);
            _mpb.SetColor(BaseColorId, c);
            _mpb.SetColor(EmissionId, highlighted ? new Color(0.6f, 0.5f, 0.1f) : Color.black);
            _renderer.SetPropertyBlock(_mpb);
        }
    }
}
