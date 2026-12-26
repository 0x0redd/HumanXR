using UnityEngine;
using UnityEngine.UI;

namespace HumanXR
{
    /// <summary>Information panel for the BodyParts3D exhibit. One text block holds the visible copy.</summary>
    public class ExhibitOverlay : MonoBehaviour
    {
        public Text Title;
        public Text Meta;
        public Text Body;
        public Text Hint;
        public Image Accent;
        public GameObject Card;

        Text _block;

        void Awake()
        {
            ApplyLayout();
        }

        public void ShowIdle()
        {
            if (Card != null) Card.SetActive(true);
            SetBlock(
                "BodyParts3D\n" +
                "Adult male reference\n" +
                "2,234 structures\n\n" +
                "Look at your left hand for this panel. Walk with the left stick and snap-turn with the right stick. Point with a controller or your right hand, then pull the trigger or pinch to select a structure: it lights up and its name appears over it. Select it again to clear. Squeeze the right grip (or pinch thumb and middle finger) to switch the body between full human, muscles, skeleton and organs. Press X on the left controller for passthrough detection, and Y there to come back.\n\n" +
                "BodyParts3D, © The Database Center for Life Science, CC BY 4.0");
            if (Accent != null) Accent.color = new Color(0.45f, 0.72f, 0.68f);
        }

        public void Show(BodyPartRecord part, BodyPartSystem system, int triangles = -1)
        {
            if (part == null) { ShowIdle(); return; }
            if (Card != null) Card.SetActive(true);
            string systemName = system != null ? system.name : part.system;
            string detail = string.IsNullOrEmpty(part.description)
                ? (system != null ? system.description : "")
                : part.description;
            SetBlock(
                part.name + "\n" +
                systemName + "\n" +
                part.conceptId + "\n" +
                part.id + "\n\n" +
                detail + "\n\n" +
                (triangles >= 0 ? triangles : part.triangleCount).ToString("N0") + " triangles in this exhibit mesh.\n\n" +
                "BodyParts3D 4.0  ·  CC BY 4.0");
            if (Accent != null) Accent.color = Parse(system != null ? system.colorHex : "#73b8ae");
        }

        void ApplyLayout()
        {
            var canvas = GetComponent<RectTransform>();
            if (canvas != null) canvas.sizeDelta = new Vector2(1400f, 860f);

            var card = Card != null ? Card.GetComponent<RectTransform>() : null;
            if (card != null)
            {
                card.anchorMin = new Vector2(0.5f, 0.5f);
                card.anchorMax = new Vector2(0.5f, 0.5f);
                card.pivot = new Vector2(0.5f, 0.5f);
                card.anchoredPosition = Vector2.zero;
                card.sizeDelta = new Vector2(620f, 680f);
            }

            var cardImage = Card != null ? Card.GetComponent<Image>() : null;
            if (cardImage != null) cardImage.color = new Color(0.05f, 0.08f, 0.10f, 0.96f);

            if (Card != null && Card.GetComponent<RectMask2D>() == null)
                Card.AddComponent<RectMask2D>();

            if (Accent != null)
            {
                var accent = Accent.rectTransform;
                accent.anchorMin = new Vector2(0f, 1f);
                accent.anchorMax = new Vector2(0f, 1f);
                accent.pivot = new Vector2(0f, 1f);
                accent.anchoredPosition = new Vector2(0f, 0f);
                accent.sizeDelta = new Vector2(10f, 680f);
            }

            Hide(Meta);
            Hide(Body);
            Hide(Hint);

            _block = Title;
            if (_block == null) return;
            var rect = _block.rectTransform;
            rect.anchorMin = new Vector2(0f, 0f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.offsetMin = new Vector2(36f, 28f);
            rect.offsetMax = new Vector2(-28f, -28f);
            _block.fontSize = 28;
            _block.fontStyle = FontStyle.Normal;
            _block.alignment = TextAnchor.UpperLeft;
            _block.horizontalOverflow = HorizontalWrapMode.Wrap;
            _block.verticalOverflow = VerticalWrapMode.Truncate;
            _block.lineSpacing = 1.15f;
            _block.color = new Color(0.96f, 0.97f, 0.95f, 1f);
            _block.supportRichText = false;
            _block.raycastTarget = false;
        }

        void SetBlock(string value)
        {
            if (_block == null) ApplyLayout();
            if (_block != null) _block.text = value;
            Hide(Meta);
            Hide(Body);
            Hide(Hint);
        }

        static void Hide(Text text)
        {
            if (text == null) return;
            text.text = "";
            text.enabled = false;
        }

        static Color Parse(string hex)
        {
            return ColorUtility.TryParseHtmlString(hex, out var c) ? c : new Color(0.45f, 0.72f, 0.68f);
        }
    }
}
