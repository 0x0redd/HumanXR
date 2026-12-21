using UnityEngine;

namespace HumanXR
{
    /// <summary>
    /// Meta Quest 3 / 3S controls (OVRInput): Touch controllers or hand tracking.
    ///   R-trigger / pinch   select        A calibrate     B reset
    ///   X view mode         Y next person L-stick click debug   L-trigger + Menu record
    /// </summary>
    public class QuestPlatform : XRPlatform
    {
        public override string DeviceName => "Meta Quest";
        public override string ControlsHint => "trigger: person button / structure   A calibrate  B reset  X mode  Y next person  L-stick debug";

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
            var active = OVRInput.GetActiveController();
            if (active is OVRInput.Controller.Hands or OVRInput.Controller.RHand or OVRInput.Controller.LHand)
            {
                // Hand tracking: index pinch selects; the A/B/X/Y mappings are not used.
                input.Select |= OVRInput.GetDown(OVRInput.Button.One);
                input.Calibrate = input.Reset = input.CycleMode = input.NextPerson = false;
            }
            return input;
        }
    }
}
