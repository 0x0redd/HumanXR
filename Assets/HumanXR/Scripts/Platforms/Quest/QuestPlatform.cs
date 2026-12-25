using UnityEngine;

namespace HumanXR
{
    /// <summary>
    /// Meta Quest 3 / 3S controls (OVRInput): Touch controllers or hand tracking.
    ///   R-trigger / R-pinch select       A calibrate     B reset
    ///   X / L-pinch view mode  Y next person L-stick click debug   L-trigger + Menu record
    /// </summary>
    public class QuestPlatform : XRPlatform
    {
        public override string DeviceName => "Meta Quest";

        public override AppInput ReadInput()
        {
            var input = new AppInput
            {
                Calibrate = OVRInput.GetDown(OVRInput.Button.One),
                Reset = OVRInput.GetDown(OVRInput.Button.Two),
                CycleMode = OVRInput.GetDown(OVRInput.Button.Three),
                NextPerson = OVRInput.GetDown(OVRInput.Button.Four),
                Select = OVRInput.GetDown(OVRInput.Button.SecondaryIndexTrigger),
                ToggleDebug = OVRInput.GetDown(OVRInput.Button.PrimaryThumbstick),
                ToggleRecord = OVRInput.Get(OVRInput.Button.PrimaryIndexTrigger) && OVRInput.GetDown(OVRInput.Button.Start),
            };
            if (HandsActive)
            {
                // Hand tracking: right-hand pinch selects, left-hand pinch changes the view mode
                // (also the layers shown on your own hands). The A/B/Y mappings are not used.
                input.Calibrate = input.Reset = input.NextPerson = false;
                input.Select = OVRInput.GetDown(OVRInput.Button.One, OVRInput.Controller.RHand);
                input.CycleMode = OVRInput.GetDown(OVRInput.Button.One, OVRInput.Controller.LHand);
            }
            return input;
        }

        static bool HandsActive => OVRInput.GetActiveController() is OVRInput.Controller.Hands or OVRInput.Controller.RHand or OVRInput.Controller.LHand;

        public override string ControlsHint => HandsActive
            ? "right pinch: person button / structure   left pinch: view mode (body and hands)"
            : "trigger: person button / structure   A calibrate  B reset  X mode  Y next person  L-stick debug";
    }
}
