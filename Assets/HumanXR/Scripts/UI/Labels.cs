using UnityEngine;

namespace HumanXR
{
    /// <summary>Creates world-space TextMesh labels that render in both eyes and stay readable on top of the overlay.</summary>
    public static class Labels
    {
        static Font _font;
        static Material _material;

        public static Font Font => _font != null ? _font : (_font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"));

        static Material Material
        {
            get
            {
                if (_material != null) return _material;
                _material = new Material(Shader.Find("HumanXR/TextStereo")) { name = "HumanXR Label" };
                _material.mainTexture = Font.material.mainTexture;
                Font.textureRebuilt += f => { if (f == _font && _material != null) _material.mainTexture = f.material.mainTexture; };
                return _material;
            }
        }

        public static TextMesh Create(string name, Transform parent, float characterSize, TextAnchor anchor, TextAlignment align = TextAlignment.Center)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var tm = go.AddComponent<TextMesh>();
            tm.font = Font;
            tm.fontSize = 64;
            tm.characterSize = characterSize;
            tm.anchor = anchor;
            tm.alignment = align;
            tm.richText = true;
            go.GetComponent<MeshRenderer>().sharedMaterial = Material;
            return tm;
        }
    }
}
