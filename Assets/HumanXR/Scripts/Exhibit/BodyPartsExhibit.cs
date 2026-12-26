using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

namespace HumanXR
{
    /// <summary>Which body systems the exhibit shows (right grip cycles them).</summary>
    public enum BodyView { FullHuman, Muscles, Skeleton, Organs }

    /// <summary>Selects individual BodyParts3D meshes in the hospital exhibit and shows their catalog entry.</summary>
    public class BodyPartsExhibit : MonoBehaviour
    {
        [SerializeField] TextAsset catalogJson;
        [SerializeField] ExhibitOverlay overlay;
        [SerializeField] Camera viewCamera;
        [SerializeField] Transform anatomyRoot;
        [Tooltip("Glowing material for the selected structure (saved asset, so its emission variant ships in the build).")]
        [SerializeField] Material highlightMaterial;
        [Tooltip("Transparent unlit material for the blur over the genitals (saved asset so its variant ships).")]
        [SerializeField] Material modestyMaterial;

        BodyPartsCatalog _catalog;
        BodyPartMarker _selected;
        Material _selectedMaterial;
        Material _original;
        Renderer _selectedRenderer;
        PartLabel _label;
        PartLabel _viewLabel;
        BodyPartMarker[] _markers = new BodyPartMarker[0];
        Bounds _bodyBounds;
        ModestyBlur _modesty;

        static readonly string[] ViewNames = { "Full human", "Muscles", "Skeleton", "Organs" };
        static readonly string[] ViewInfo =
        {
            "Every structure, with the skin see-through.",
            "Muscles and tendons over the skeleton.",
            "The bones only.",
            "Heart, lungs, digestive and other organs, with the vessels and nerves.",
        };

        public BodyView View { get; private set; } = BodyView.FullHuman;

        public int BoundParts { get; private set; }
        public string SelectedId => _selected != null ? _selected.PartId : null;
        public Camera ViewCamera => viewCamera;

        public void SetViewCamera(Camera camera)
        {
            if (camera != null) viewCamera = camera;
            if (_modesty != null) _modesty.SetViewer(viewCamera);
        }

        void Start()
        {
            ExhibitStability.Apply();
            _catalog = BodyPartsCatalog.Load(catalogJson);
            if (viewCamera == null) viewCamera = Camera.main;
            if (anatomyRoot != null && anatomyRoot.childCount == 0)
                ObjAnatomyLoader.Load(anatomyRoot, _catalog);
            BoundParts = BindParts();
            CreateModestyBlur();
            if (overlay != null) overlay.ShowIdle();
            Debug.Log("[HumanXR] BodyParts3D exhibit bound " + BoundParts + " parts.");
        }

        int BindParts()
        {
            if (_catalog == null || anatomyRoot == null) return 0;
            int bound = 0;
            var markers = new System.Collections.Generic.List<BodyPartMarker>();
            bool haveBounds = false;
            foreach (var filter in anatomyRoot.GetComponentsInChildren<MeshFilter>(true))
            {
                var record = Match(filter.gameObject.name);
                if (record == null) continue;
                var marker = filter.GetComponent<BodyPartMarker>();
                if (marker == null) marker = filter.gameObject.AddComponent<BodyPartMarker>();
                marker.PartId = record.id;
                marker.PartName = record.name;
                marker.ConceptId = record.conceptId;
                marker.SystemId = record.system;
                if (filter.GetComponent<Collider>() == null)
                {
                    var col = filter.gameObject.AddComponent<MeshCollider>();
                    col.sharedMesh = filter.sharedMesh;
                }
                markers.Add(marker);
                var r = filter.GetComponent<Renderer>();
                if (r != null)
                {
                    if (!haveBounds) { _bodyBounds = r.bounds; haveBounds = true; }
                    else _bodyBounds.Encapsulate(r.bounds);
                }
                bound++;
            }
            _markers = markers.ToArray();
            return bound;
        }

        BodyPartRecord Match(string objectName)
        {
            var direct = _catalog.FindByObjectName(objectName);
            if (direct != null) return direct;
            // Unity may suffix imported object names.
            int cut = objectName.IndexOf(" (");
            if (cut > 0) return _catalog.FindByObjectName(objectName.Substring(0, cut));
            return null;
        }

        void CreateModestyBlur()
        {
            if (modestyMaterial == null || !ModestyBlur.TryGetArea(_markers, out var area)) return;
            var skinSystem = _catalog != null ? _catalog.FindSystem("integumentary") : null;
            Color skin = skinSystem != null && ColorUtility.TryParseHtmlString(skinSystem.colorHex, out var c) ? c : new Color(0.86f, 0.68f, 0.58f);
            skin.a = 1f;
            _modesty = ModestyBlur.Create(anatomyRoot, modestyMaterial, area, skin, viewCamera);
            _modesty.SetVisible(ModestyVisible(View));
        }

        static bool ModestyVisible(BodyView view) => Shows(view, "integumentary") || Shows(view, "reproductive");

        /// <summary>Full human, muscles, skeleton, organs, then back to full human.</summary>
        public void CycleView() => SetView((BodyView)(((int)View + 1) % ViewNames.Length));

        public void SetView(BodyView view, bool announce = true)
        {
            View = view;
            foreach (var marker in _markers)
            {
                if (marker == null) continue;
                bool show = Shows(view, marker.SystemId);
                var r = marker.GetComponent<Renderer>();
                if (r != null) r.enabled = show;
                var c = marker.GetComponent<Collider>();
                if (c != null) c.enabled = show;   // hidden parts can't be selected
            }
            if (_selected != null && !Shows(view, _selected.SystemId)) Deselect();
            if (_modesty != null) _modesty.SetVisible(ModestyVisible(view));
            if (!announce) return;
            if (_viewLabel == null) _viewLabel = PartLabel.Create(transform.parent != null ? transform.parent : null);
            int i = (int)view;
            string next = ViewNames[(i + 1) % ViewNames.Length];
            _viewLabel.ShowOver(_bodyBounds, viewCamera, ViewNames[i], "Right grip: " + next, ViewInfo[i],
                new Color(0.45f, 0.82f, 0.76f), 2.5f);
        }

        public static bool Shows(BodyView view, string system)
        {
            switch (view)
            {
                case BodyView.Muscles: return system is "muscular" or "connective" or "skeletal";
                case BodyView.Skeleton: return system == "skeletal";
                case BodyView.Organs: return system is not ("skeletal" or "muscular" or "connective" or "integumentary");
                default: return true;
            }
        }

        void Update()
        {
            var kb = Keyboard.current;
            if (kb != null && kb.gKey.wasPressedThisFrame) CycleView();   // Editor: G = grip
            if (!TryPointer(out var ray)) return;
            if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()) return;
            var hits = Physics.RaycastAll(ray, 20f);
            if (hits == null || hits.Length == 0) return;
            System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
            BodyPartMarker chosen = null;
            foreach (var hit in hits)
            {
                var marker = hit.collider.GetComponent<BodyPartMarker>();
                if (marker == null) continue;
                if (marker.SystemId == "integumentary")
                {
                    if (chosen == null) chosen = marker;
                    continue;
                }
                chosen = marker;
                break;
            }
            if (chosen != null) Select(chosen);
        }

        public void Select(BodyPartMarker marker)
        {
            // Selecting the highlighted structure again clears the selection.
            if (marker != null && marker == _selected) { Deselect(); return; }
            ClearHighlight();
            _selected = marker;
            _selectedRenderer = marker != null ? marker.GetComponent<Renderer>() : null;
            var record = marker != null && _catalog != null ? _catalog.FindByObjectName(marker.gameObject.name) : null;
            if (record == null && marker != null && _catalog != null)
            {
                foreach (var part in _catalog.parts)
                    if (part.id == marker.PartId) { record = part; break; }
            }
            var system = record != null && _catalog != null ? _catalog.FindSystem(record.system) : null;
            Color accent = system != null && ColorUtility.TryParseHtmlString(system.colorHex, out var c) ? c : new Color(0.35f, 0.85f, 0.78f);

            if (_selectedRenderer != null)
            {
                _original = _selectedRenderer.sharedMaterial;
                // Skin stays see-through (an opaque glow would hide everything under it).
                bool seeThrough = marker.SystemId == "integumentary";
                _selectedMaterial = highlightMaterial != null && !seeThrough
                    ? new Material(highlightMaterial)
                    : new Material(_original != null ? _original : new Material(Shader.Find("Universal Render Pipeline/Lit")));
                // Bright, glowing version of the structure's own colour.
                var glow = Color.Lerp(accent, new Color(0.30f, 0.95f, 0.85f), 0.55f);
                glow.a = seeThrough ? 0.45f : 1f;
                if (_selectedMaterial.HasProperty("_BaseColor")) _selectedMaterial.SetColor("_BaseColor", glow);
                else _selectedMaterial.color = glow;
                if (_selectedMaterial.HasProperty("_EmissionColor")) _selectedMaterial.SetColor("_EmissionColor", glow * 0.9f);
                _selectedRenderer.material = _selectedMaterial;
            }

            int triangles = -1;
            var filter = marker != null ? marker.GetComponent<MeshFilter>() : null;
            if (filter != null && filter.sharedMesh != null) triangles = (int)(filter.sharedMesh.GetIndexCount(0) / 3);
            if (overlay != null) overlay.Show(record, system, triangles);

            if (_selectedRenderer != null)
            {
                if (_label == null) _label = PartLabel.Create(transform.parent != null ? transform.parent : null);
                string title = record != null ? record.name : (marker != null ? marker.PartName : "");
                string meta = record != null
                    ? $"{(system != null ? system.name : record.system)}  ·  {record.conceptId}"
                    : (marker != null ? marker.SystemId : "");
                _label.Show(_selectedRenderer, viewCamera, title, meta, FirstSentence(record != null ? record.description : ""), accent);
            }
            else if (_label != null) _label.Hide();
        }

        public void Deselect()
        {
            ClearHighlight();
            _selected = null;
            if (_label != null) _label.Hide();
            if (overlay != null) overlay.ShowIdle();
        }

        static string FirstSentence(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            int dot = text.IndexOf(". ");
            return dot > 0 ? text.Substring(0, dot + 1) : text;
        }

        public bool SelectFromRay(Ray ray)
        {
            var hits = Physics.RaycastAll(ray, 20f);
            if (hits == null || hits.Length == 0) return false;
            System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
            BodyPartMarker chosen = null;
            foreach (var hit in hits)
            {
                var marker = hit.collider.GetComponent<BodyPartMarker>();
                if (marker == null) continue;
                if (marker.SystemId == "integumentary")
                {
                    if (chosen == null) chosen = marker;
                    continue;
                }
                chosen = marker;
                break;
            }
            if (chosen == null) return false;
            Select(chosen);
            return true;
        }

        public bool SelectById(string id)
        {
            if (anatomyRoot == null) return false;
            foreach (var marker in anatomyRoot.GetComponentsInChildren<BodyPartMarker>(true))
            {
                if (marker.PartId == id) { Select(marker); return true; }
            }
            return false;
        }

        void ClearHighlight()
        {
            if (_selectedRenderer != null && _original != null) _selectedRenderer.sharedMaterial = _original;
            if (_selectedMaterial != null) Destroy(_selectedMaterial);
            _selectedRenderer = null;
            _original = null;
            _selectedMaterial = null;
        }

        bool TryPointer(out Ray ray)
        {
            ray = default;
            if (viewCamera == null) return false;
            var mouse = Mouse.current;
            if (mouse == null || !mouse.leftButton.wasPressedThisFrame) return false;
            Vector2 pos = mouse.position.ReadValue();
            if (float.IsNaN(pos.x) || float.IsNaN(pos.y)) return false;
            ray = viewCamera.ScreenPointToRay(pos);
            return true;
        }
    }
}
