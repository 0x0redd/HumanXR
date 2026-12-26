using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace HumanXR
{
    /// <summary>Top mode control. BodyParts3D is the main scene; detection stays one click away.</summary>
    public class ModeSwitchButton : MonoBehaviour
    {
        public const string ExhibitScene = "BodyParts3D";
        public const string DetectionScene = "AnatomyMR";

        [SerializeField] string targetScene;
        [SerializeField] Text label;

        void Awake()
        {
            Bind(GetComponent<Button>());
        }

        public void Configure(string scene, string text)
        {
            targetScene = scene;
            if (label != null) label.text = text;
        }

        public void Go()
        {
            if (string.IsNullOrEmpty(targetScene)) return;
            SceneManager.LoadScene(targetScene);
        }

        public void Bind(Button button)
        {
            if (button == null) return;
            button.onClick.RemoveListener(Go);
            button.onClick.AddListener(Go);
        }
    }
}
