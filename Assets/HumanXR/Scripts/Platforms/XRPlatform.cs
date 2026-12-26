using UnityEngine;

namespace HumanXR
{
    /// <summary>The app's actions for one frame, independent of the headset's buttons.</summary>
    public struct AppInput
    {
        /// <summary>Press the person button / anatomy structure under the pointer.</summary>
        public bool Select;
        public bool Calibrate;
        public bool Reset;
        public bool CycleMode;
        public bool NextPerson;
        public bool ToggleDebug;
        public bool ToggleRecord;
        /// <summary>Leave passthrough detection and go back to the hospital-room exhibit.</summary>
        public bool ReturnToExhibit;
    }

    /// <summary>
    /// The headset-specific part of the app: how its buttons map to <see cref="AppInput"/> and how to
    /// describe them on the HUD. One implementation per device (Meta Quest, Magic Leap 2), each in its
    /// own assembly that only compiles when that vendor's SDK is installed.
    /// </summary>
    public abstract class XRPlatform : MonoBehaviour
    {
        public abstract string DeviceName { get; }

        /// <summary>Called once per frame by <see cref="HumanXRApp"/>.</summary>
        public abstract AppInput ReadInput();

        /// <summary>How to press a person's button, e.g. "point at it and pull the trigger".</summary>
        public virtual string SelectHint => "point at it and pull the trigger";

        /// <summary>Name of the calibrate control, used in messages like "press A to calibrate".</summary>
        public virtual string CalibrateButton => "A";

        /// <summary>Name of the next-person control.</summary>
        public virtual string NextPersonButton => "Y";

        /// <summary>One-line summary of every control, shown at the bottom of the HUD.</summary>
        public abstract string ControlsHint { get; }
    }
}
