using UnityEngine;

namespace HumanXR
{
    /// <summary>Lazy-follow text panel in the lower field of view: instructions, tracking state, metrics, controls.</summary>
    public class StatusHud : MonoBehaviour
    {
        [SerializeField] Transform viewer;
        [SerializeField] float distance = 0.9f;
        [SerializeField] float below = 0.32f;
        [SerializeField] float followSpeed = 3f;

        TextMesh _title, _body, _footer;

        public void SetViewer(Transform v) => viewer = v;

        void Awake()
        {
            _title = Labels.Create("Title", transform, 0.0016f, TextAnchor.UpperCenter);
            _body = Labels.Create("Body", transform, 0.0011f, TextAnchor.UpperCenter);
            _body.transform.localPosition = new Vector3(0, -0.045f, 0);
            _footer = Labels.Create("Footer", transform, 0.0009f, TextAnchor.UpperCenter);
            _footer.transform.localPosition = new Vector3(0, -0.2f, 0);
            _footer.color = new Color(1, 1, 1, 0.6f);
        }

        public void Set(string title, string body, string footer, Color titleColor)
        {
            _title.text = title; _title.color = titleColor;
            _body.text = body;
            _footer.text = footer;
        }

        void LateUpdate()
        {
            if (viewer == null) { if (Camera.main != null) viewer = Camera.main.transform; else return; }
            Vector3 flat = Vector3.ProjectOnPlane(viewer.forward, Vector3.up);
            if (flat.sqrMagnitude < 1e-4f) flat = viewer.up;
            flat.Normalize();
            Vector3 target = viewer.position + flat * distance + Vector3.down * below;
            float k = 1f - Mathf.Exp(-followSpeed * Time.deltaTime);
            transform.position = Vector3.Lerp(transform.position, target, k);
            transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(transform.position - viewer.position, Vector3.up), k);
        }
    }
}
