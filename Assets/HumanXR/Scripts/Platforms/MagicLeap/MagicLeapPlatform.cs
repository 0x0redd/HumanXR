using UnityEngine;
using UnityEngine.InputSystem;

namespace HumanXR
{
    /// <summary>
    /// Magic Leap 2 controller (OpenXR "Magic Leap 2 Controller Interaction Profile", Input System):
    ///   Trigger                 select (person button / structure)
    ///   Bumper                  cycle view mode
    ///   Menu (tap)              calibrate
    ///   Menu (hold 1.5 s)       reset calibration and tracking
    ///   Touchpad click, right   next person
    ///   Touchpad click, left    toggle debug (camera panel + stick figure)
    ///   Trigger held + Menu     start/stop the CSV tracking log
    /// </summary>
    public class MagicLeapPlatform : XRPlatform
    {
        [SerializeField, Range(0.5f, 3f)] float resetHoldSeconds = 1.5f;

        InputAction _trigger, _bumper, _menu, _padClick, _pad;
        float _menuDownTime;
        bool _menuUsed;

        public override string DeviceName => "Magic Leap 2";
        public override string SelectHint => "point the controller at it and pull the trigger";
        public override string CalibrateButton => "Menu";
        public override string NextPersonButton => "touchpad right";
        public override string ControlsHint => "trigger: person button / structure   Menu calibrate (hold: reset)  Bumper mode  pad right: next person  pad left: debug";

        void OnEnable()
        {
            _trigger = Button("<MagicLeapController>/triggerPressed");
            _bumper = Button("<MagicLeapController>/gripPressed");
            _menu = Button("<MagicLeapController>/menu");
            _padClick = Button("<MagicLeapController>/trackpadClicked");
            _pad = new InputAction("HumanXR pad", InputActionType.Value, "<MagicLeapController>/trackpad", expectedControlType: "Vector2");
            _pad.Enable();
        }

        void OnDisable()
        {
            foreach (var a in new[] { _trigger, _bumper, _menu, _padClick, _pad }) a?.Dispose();
            _trigger = _bumper = _menu = _padClick = _pad = null;
        }

        static InputAction Button(string path)
        {
            var a = new InputAction("HumanXR " + path, InputActionType.Button, path);
            a.Enable();
            return a;
        }

        public override AppInput ReadInput()
        {
            var input = new AppInput();
            if (_trigger == null) return input;

            input.Select = _trigger.WasPressedThisFrame();
            input.CycleMode = _bumper.WasPressedThisFrame();

            float now = Time.unscaledTime;
            if (_menu.WasPressedThisFrame())
            {
                _menuDownTime = now;
                _menuUsed = _trigger.IsPressed();
                input.ToggleRecord = _menuUsed;
            }
            if (_menu.IsPressed() && !_menuUsed && now - _menuDownTime >= resetHoldSeconds)
            {
                input.Reset = true;
                _menuUsed = true;
            }
            if (_menu.WasReleasedThisFrame() && !_menuUsed) input.Calibrate = true;

            if (_padClick.WasPressedThisFrame())
            {
                if (_pad.ReadValue<Vector2>().x >= 0f) input.NextPerson = true;
                else input.ToggleDebug = true;
            }
            return input;
        }
    }
}
