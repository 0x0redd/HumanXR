using UnityEngine;

namespace HumanXR
{
    /// <summary>What the app needs from an anatomy overlay (the rigged BodyParts3D body or the procedural fallback).</summary>
    public interface IAnatomyView
    {
        ViewMode Mode { get; }
        void SetMode(ViewMode mode);
        void CycleMode();
        /// <summary>Fade the whole overlay in (true) or out (false).</summary>
        void SetVisible(bool visible);
        float GlobalAlpha { get; }
        void UpdateView(BodyPose3D pose, BodyProfile profile, bool poseFresh, Transform viewer);
        /// <summary>Structure under the pointer, if any (also drives hover highlighting).</summary>
        bool Hover(Ray ray, out Vector3 point);
        /// <summary>Select the structure under the ray, or clear the selection when nothing / the same is hit.</summary>
        void SelectAlong(Ray ray);
        void ClearSelection();
        string SelectedName { get; }
    }
}
