using UnityEngine;
using UnityEngine.Serialization;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace HumanXR
{
    /// <summary>
    /// Orchestrates the pipeline and the user flow:
    /// camera -> pose estimation -> people tracking (a button over every person) -> the chosen person ->
    /// (calibration) -> 3D reconstruction -> rigged anatomy that moves with them.
    ///
    /// Headset controls come from the scene's <see cref="XRPlatform"/> (QuestPlatform, MagicLeapPlatform).
    /// Editor keyboard: left mouse select, C calibrate, R reset, V view mode, T next person, D debug,
    /// F9 tracking log, 1-5 view modes.
    /// </summary>
    public class HumanXRApp : MonoBehaviour
    {
        enum Phase { Intro, Uncalibrated, Calibrating, Anatomy }

        [Header("Pipeline")]
        [Tooltip("The headset's input mapping (Quest or Magic Leap 2).")]
        [SerializeField] XRPlatform platform;
        [Tooltip("The headset camera (PcaFrameSource on Quest, MagicLeapFrameSource on Magic Leap 2).")]
        [FormerlySerializedAs("quest3Source")]
        [SerializeField] FrameSource deviceSource;
        [SerializeField] FrameSource editorSource;
        [SerializeField] PoseEstimator poseEstimator;

        [Header("Presentation")]
        [SerializeField] StickFigureRenderer stickFigure;
        [Tooltip("Procedural fallback, used when the BodyParts3D anatomy is not available.")]
        [SerializeField] AnatomyViewController anatomy;
        [SerializeField] RiggedAnatomyView riggedAnatomy;
        [Tooltip("Anatomy on the user's own hands (hand tracking). Follows the same view mode.")]
        [SerializeField] AnatomyHands hands;
        [SerializeField] PersonButtons personButtons;
        [SerializeField] CameraDebugPanel debugPanel;
        [SerializeField] StatusHud hud;
        [SerializeField] Transform viewer;
        [SerializeField] Transform pointer;
        [SerializeField] LineRenderer pointerLine;

        [Header("Calibration")]
        [SerializeField] CalibrationMode calibrationMode = CalibrationMode.KnownDistance;
        [Tooltip("Horizontal distance from the wearer to the floor marker where the participant stands (m).")]
        [SerializeField, Range(1f, 4f)] float calibrationDistance = 2.0f;
        [SerializeField] BodyProfile profile = new();

        [Header("Tracking")]
        [SerializeField, Range(0.1f, 0.9f)] float keypointThreshold = 0.35f;
        [Tooltip("Hold the last pose this long after losing the person, then fade out.")]
        [SerializeField] float freezeSeconds = 0.5f;
        [SerializeField] float introSeconds = 6f;

        FrameSource _source;
        readonly TargetPersonTracker _tracker = new() { AutoAcquire = false };
        readonly PeopleTracker _people = new();
        IAnatomyView _view;
        int _selectedPersonId = -1;
        readonly BodyReconstructor _recon = new();
        readonly BodyCalibration _calibration = new();
        readonly PerformanceStats _stats = new();
        readonly TrackingRecorder _recorder = new();
        Phase _phase = Phase.Intro;
        bool _poseFresh, _debug;   // camera preview + stick figure: off by default, left-stick click (D in Editor) toggles
        int _lastTargetId;
        float _introTimer;
        string _lastMessage = "";

        static bool HeadsetRunning()
        {
            var displays = new System.Collections.Generic.List<UnityEngine.XR.XRDisplaySubsystem>();
            SubsystemManager.GetSubsystems(displays);
            foreach (var d in displays) if (d.running) return true;
            return false;
        }

        void Awake()
        {
#if UNITY_EDITOR
            // Editor with a headset over Link: use the Quest camera (needs "Passthrough over Meta
            // Horizon Link" and "Passthrough Camera API permissions" in the Link app's Developer settings).
            // Editor with no headset: the PC webcam, for desk testing only.
            bool useHeadsetCamera = deviceSource != null && (editorSource == null || HeadsetRunning());
            _source = useHeadsetCamera ? deviceSource : editorSource;
            var unused = useHeadsetCamera ? editorSource : deviceSource;
            if (unused != null) unused.gameObject.SetActive(false);
#else
            _source = deviceSource;
            if (editorSource != null) editorSource.gameObject.SetActive(false);
#endif
            if (platform == null) platform = GetComponentInChildren<XRPlatform>();
            if (platform == null) Debug.LogWarning("[HumanXR] No XRPlatform in the scene - headset buttons won't work (keyboard/mouse still do).");
            else Debug.Log($"[HumanXR] Platform: {platform.DeviceName}, camera: {(_source != null ? _source.GetType().Name : "none")}");
            if (riggedAnatomy != null && riggedAnatomy.IsAvailable)
            {
                _view = riggedAnatomy;
                if (anatomy != null) anatomy.gameObject.SetActive(false);
            }
            else
            {
                _view = anatomy;
                if (riggedAnatomy != null) riggedAnatomy.gameObject.SetActive(false);
                Debug.LogWarning("[HumanXR] BodyParts3D anatomy not available - using the procedural body. Run Tools~/build_anatomy_rig.py and HumanXR > 2. Create Anatomy MR Scene.");
            }
            _people.KeypointThreshold = keypointThreshold;
            if (poseEstimator != null) poseEstimator.SetSource(_source);
            if (debugPanel != null) debugPanel.SetSource(_source);
            _recon.Profile = profile;
            _recon.KeypointThreshold = keypointThreshold;
            if (viewer == null && Camera.main != null) viewer = Camera.main.transform;
            if (hud != null) hud.SetViewer(viewer);
        }

        void OnEnable() { if (poseEstimator != null) poseEstimator.OnPoseFrame += OnPoseFrame; }
        void OnDisable() { if (poseEstimator != null) poseEstimator.OnPoseFrame -= OnPoseFrame; _recorder.Stop(); }

        void OnPoseFrame(PoseFrame pf)
        {
            double captureTime = pf.Frame.CaptureTime;
            _people.Update(pf, _source);
            bool found = _tracker.Update(pf, captureTime);
            if (found)
            {
                var tp = _people.Overlapping(_tracker.Target.Box, 0.5f);
                if (tp != null) _selectedPersonId = tp.Id;
            }
            else if (!_tracker.HasTarget && _tracker.State != TrackingState.Lost) _selectedPersonId = -1;
            _stats.OnInference(pf.InferenceMs, found, Time.realtimeSinceStartupAsDouble);
            if (debugPanel != null && _debug) debugPanel.Show(_tracker.Target, found);
            if (!found) return;

            if (_tracker.TargetId != _lastTargetId) { _recon.ResetFilters(); _lastTargetId = _tracker.TargetId; }

            if (_phase == Phase.Calibrating)
            {
                var result = _calibration.AddSample(_tracker.Target, pf.Frame, _source, profile);
                if (result != null)
                {
                    profile = result; _recon.Profile = profile; _recon.ResetFilters();
                    _phase = Phase.Anatomy;
                    Debug.Log("[HumanXR] " + _calibration.Message);
                }
                else if (!_calibration.IsRunning) _phase = Phase.Uncalibrated; // failed; message explains why
            }

            if (_recon.Reconstruct(_tracker.Target, pf.Frame, _source))
            {
                _poseFresh = true;
                _recorder.Write(captureTime, _tracker.State, _tracker.TargetId, _tracker.Target, _recon.Pose, pf.InferenceMs, _stats.LatencyMs);
            }
        }

        void Update()
        {
            _stats.TickFrame(Time.unscaledDeltaTime);
            HandleInput();

            if (_phase == Phase.Intro)
            {
                _introTimer += Time.deltaTime;
                if (_introTimer > introSeconds || _people.People.Count > 0) _phase = profile.Calibrated ? Phase.Anatomy : Phase.Uncalibrated;
            }

            double now = Time.realtimeSinceStartupAsDouble;
            bool recent = _tracker.TimeSinceSeen(now) < freezeSeconds + 0.1f && _recon.Pose.HasTorso;
            var pose = _recon.Pose;

            // The anatomy appears as soon as a person is chosen; calibration only refines the fit.
            bool chosen = _tracker.State is TrackingState.Tracking or TrackingState.Holding;
            bool showAnatomy = recent && chosen && _phase is Phase.Anatomy or Phase.Uncalibrated;
            bool showStick = recent && chosen && (_phase == Phase.Calibrating || _debug);
            if (_view != null)
            {
                _view.SetVisible(showAnatomy);
                _view.UpdateView(pose, _recon.EffectiveProfile, _poseFresh, viewer);
            }
            if (personButtons != null)
            {
                personButtons.Visible = _phase is Phase.Anatomy or Phase.Uncalibrated;
                personButtons.Sync(_people.People, chosen ? _selectedPersonId : -1, viewer);
            }
            if (stickFigure != null)
            {
                stickFigure.SetVisible(showStick);
                if (showStick && _poseFresh) stickFigure.Render(pose);
            }
            if (_poseFresh) _stats.OnRender(pose.Time, now);
            _poseFresh = false;

            if (hands != null && _view != null) hands.Mode = _view.Mode;
            if (debugPanel != null) debugPanel.gameObject.SetActive(_debug);
            UpdatePointer();
            UpdateHud(now);
        }

        // ---------------------------------------------------------------- input
        void HandleInput()
        {
            var input = platform != null ? platform.ReadInput() : default;
            bool calibrate = input.Calibrate, reset = input.Reset, cycle = input.CycleMode, switchTarget = input.NextPerson;
            bool select = input.Select, debug = input.ToggleDebug, record = input.ToggleRecord, back = input.ReturnToExhibit;
            Ray? selectRay = null;
            if (select && pointer != null) selectRay = new Ray(pointer.position, pointer.forward);

#if ENABLE_INPUT_SYSTEM
            var kb = Keyboard.current;
            if (kb != null)
            {
                calibrate |= kb.cKey.wasPressedThisFrame; reset |= kb.rKey.wasPressedThisFrame;
                cycle |= kb.vKey.wasPressedThisFrame; switchTarget |= kb.tKey.wasPressedThisFrame;
                debug |= kb.dKey.wasPressedThisFrame; record |= kb.f9Key.wasPressedThisFrame;
                back |= kb.escapeKey.wasPressedThisFrame;
                for (int i = 0; i < 5; i++) if (kb[(Key)((int)Key.Digit1 + i)].wasPressedThisFrame) { if (_view != null) _view.SetMode((ViewMode)i); }
            }
            var mouse = Mouse.current;
            if (mouse != null && mouse.leftButton.wasPressedThisFrame)
            {
                var cam = Camera.main;
                Vector2 pos = mouse.position.ReadValue();
                // Position stays NaN until the cursor enters the Game view; ScreenPointToRay logs an error for that.
                if (cam != null && float.IsFinite(pos.x) && float.IsFinite(pos.y) && cam.pixelRect.Contains(pos))
                    selectRay = cam.ScreenPointToRay(pos);
            }
#endif
            if (back && Application.CanStreamedLevelBeLoaded(ModeSwitchButton.ExhibitScene))
            {
                UnityEngine.SceneManagement.SceneManager.LoadScene(ModeSwitchButton.ExhibitScene);
                return;
            }
            if (calibrate) StartCalibration();
            if (reset) ResetAll();
            if (cycle && _view != null) _view.CycleMode();
            if (switchTarget) SwitchToNextPerson();
            if (debug) _debug = !_debug;
            if (record)
            {
                if (_recorder.IsRecording) { _recorder.Stop(); _lastMessage = "Tracking log saved: " + _recorder.FilePath; }
                else { _recorder.Start(); _stats.ResetCounters(); _lastMessage = "Recording tracking log (numbers only)"; }
                Debug.Log("[HumanXR] " + _lastMessage);
            }
            if (selectRay.HasValue) Select(selectRay.Value);
        }

        void Select(Ray ray)
        {
            int id = personButtons != null ? personButtons.Pick(ray) : -1;
            if (id >= 0)
            {
                bool chosen = _tracker.State is TrackingState.Tracking or TrackingState.Holding;
                if (chosen && id == _selectedPersonId) { Deselect(); return; }
                ChoosePerson(_people.Find(id));
                return;
            }
            if (_view != null) _view.SelectAlong(ray);
        }

        void ChoosePerson(TrackedPerson p)
        {
            if (p == null) return;
            _tracker.ForceTarget(p.Detection, p.LastSeen);
            _selectedPersonId = p.Id;
            _recon.ResetFilters();
            _recon.ResetAutoScale();
            if (_view != null) _view.ClearSelection();
            _lastMessage = $"Showing anatomy on person {p.Id}" + (profile.Calibrated ? "" : $" - press {CalibrateKey} to calibrate for a better fit");
        }

        void Deselect()
        {
            _tracker.Release();
            _selectedPersonId = -1;
            if (_view != null) _view.ClearSelection();
            _lastMessage = "Anatomy hidden - choose a person";
        }

        void SwitchToNextPerson()
        {
            if (_people.People.Count == 0) { _lastMessage = "Nobody in view"; return; }
            TrackedPerson next = null;
            foreach (var p in _people.People) if (p.Id > _selectedPersonId && (next == null || p.Id < next.Id)) next = p;
            if (next == null) foreach (var p in _people.People) if (next == null || p.Id < next.Id) next = p;
            ChoosePerson(next);
        }

        void StartCalibration()
        {
            if (_tracker.State != TrackingState.Tracking) { _lastMessage = "Choose a person first (press the button above their head)"; return; }
            _calibration.Mode = calibrationMode;
            _calibration.KnownDistance = calibrationDistance;
            _calibration.KeypointThreshold = Mathf.Max(0.5f, keypointThreshold);
            _calibration.Begin();
            _phase = Phase.Calibrating;
        }

        void ResetAll()
        {
            _calibration.Cancel();
            profile = new BodyProfile();
            _recon.Profile = profile;
            _recon.ResetFilters();
            _recon.ResetAutoScale();
            _tracker.Reset();
            _people.Reset();
            _selectedPersonId = -1;
            if (_view != null) _view.ClearSelection();
            _phase = Phase.Uncalibrated;
            _lastMessage = "Reset: calibration cleared";
        }

        void UpdatePointer()
        {
            if (pointerLine == null || pointer == null) return;
            bool on = _phase is Phase.Anatomy or Phase.Uncalibrated;
            pointerLine.enabled = on;
            if (!on) return;
            var ray = new Ray(pointer.position, pointer.forward);
            float len = 3f;
            bool hit = false;
            int id = personButtons != null ? personButtons.Pick(ray) : -1;
            if (id >= 0 && personButtons.TryGetButtonPosition(id, out var bp)) { len = Vector3.Distance(ray.origin, bp); hit = true; }
            else if (_view != null && _view.GlobalAlpha > 0.5f && _view.Hover(ray, out var p)) { len = Vector3.Distance(ray.origin, p); hit = true; }
            pointerLine.SetPosition(0, ray.origin);
            pointerLine.SetPosition(1, ray.origin + ray.direction * len);
            pointerLine.startColor = pointerLine.endColor = hit ? new Color(1f, 0.9f, 0.3f) : new Color(1, 1, 1, 0.4f);
        }

        // ---------------------------------------------------------------- HUD
        void UpdateHud(double now)
        {
            if (hud == null) return;
            string title; Color color = Color.white; string body;
            string camStatus = _source != null ? _source.Status : "no camera source";
            string modelStatus = poseEstimator != null ? poseEstimator.Status : "no pose estimator";

            if (_source == null || !_source.IsReady)
            {
                title = "Starting camera"; color = new Color(1f, 0.8f, 0.3f);
                body = camStatus + "\nThis app uses the headset camera to estimate a person's pose.\nImages are processed on-device and never stored or sent.";
            }
            else if (poseEstimator == null || !poseEstimator.IsRunning)
            {
                title = "Pose model missing"; color = new Color(1f, 0.4f, 0.3f);
                body = modelStatus;
            }
            else if (_phase == Phase.Intro)
            {
                title = "Mixed-Reality Anatomy";
                body = "Ask people to stand 1.5-3 m in front of you. A button appears above each person:\n" + SelectHint + " to show their anatomy. Keep the room around you clear.\nEducational visualisation - it cannot see real internal anatomy.\n<size=40>Anatomy models: BodyParts3D, (c) DBCLS, CC BY 4.0</size>";
            }
            else if (_phase == Phase.Calibrating)
            {
                title = "Calibrating"; color = new Color(0.4f, 0.8f, 1f);
                body = _calibration.Message + (calibrationMode == CalibrationMode.KnownDistance ? $"\n(participant on the {calibrationDistance:F1} m marker)" : "");
            }
            else
            {
                switch (_tracker.State)
                {
                    case TrackingState.Tracking:
                        title = $"Person {_selectedPersonId} - {(_view != null ? _view.Mode.ToString() : "")}" + (_phase == Phase.Anatomy ? "" : $"  ({CalibrateKey}: calibrate)");
                        color = new Color(0.4f, 1f, 0.5f); break;
                    case TrackingState.Holding:
                        title = "Tracking weak - hold still"; color = new Color(1f, 0.8f, 0.3f); break;
                    case TrackingState.Lost:
                        title = "Person lost - please step back into view"; color = new Color(1f, 0.4f, 0.3f); break;
                    default:
                        title = _people.People.Count > 0 ? "Choose a person: " + SelectHint.Replace(" it ", " their button ") : "Looking for people..."; break;
                }
                var sb = new System.Text.StringBuilder();
                if (_tracker.PartlyOutOfView && _tracker.State == TrackingState.Tracking) sb.AppendLine("<color=#ffcc55>Person partly outside the camera view</color>");
                if (_people.People.Count > 1) sb.AppendLine($"{_people.People.Count} people in view - press another button (or {NextKey}) to switch");
                if (_view != null && _view.SelectedName != null) sb.AppendLine("Selected: " + _view.SelectedName);
                if (!string.IsNullOrEmpty(_calibration.Message) && _phase != Phase.Anatomy) sb.AppendLine(_calibration.Message);
                if (!string.IsNullOrEmpty(_lastMessage)) sb.AppendLine(_lastMessage);
                body = sb.ToString().TrimEnd();
            }

            string controls = platform != null ? platform.ControlsHint : "click: person button / structure   C calibrate  R reset  V mode  T next person  D debug  Esc exhibit";
            // Performance and tracking numbers are for debugging only: shown with the camera debug view.
            string footer = _debug
                ? $"{_stats.Fps:F0} fps | pose {_stats.InferenceHz:F0} Hz, {_stats.InferenceMs:F0} ms | latency {_stats.LatencyMs:F0} ms | " +
                  $"depth {_recon.Pose.Depth:F2} m{(_recon.DepthFromFloor ? " (feet)" : "")} size x{_recon.AutoScale:F2} | det {_stats.DetectionRate:P0}{(_recorder.IsRecording ? " | REC" : "")}\n" +
                  $"{camStatus} | {modelStatus}{(hands != null ? " | " + hands.Status : "")}\n" + controls
                : (_recorder.IsRecording ? "REC\n" : "") + controls;
            hud.Set(title, body, footer, color);
        }

        string CalibrateKey => platform != null ? platform.CalibrateButton : "C";
        string NextKey => platform != null ? platform.NextPersonButton : "T";
        string SelectHint => platform != null ? platform.SelectHint : "click it";
    }
}
