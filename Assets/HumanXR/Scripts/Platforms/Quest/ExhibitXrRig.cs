using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEngine.XR;

namespace HumanXR
{
    /// <summary>
    /// Headset rig for the BodyParts3D hospital exhibit: tracked look, stick locomotion,
    /// visible Meta controllers and hands, and a pointer for parts and the mode button.
    /// </summary>
    [DefaultExecutionOrder(-80)]
    public class ExhibitXrRig : MonoBehaviour
    {
        [SerializeField] GameObject cameraRigPrefab;
        [SerializeField] GameObject handPrefab;
        [SerializeField] GameObject controllerPrefab;
        [SerializeField] Vector3 startPosition = new Vector3(-3.55f, 0f, -0.45f);
        [SerializeField] float startYaw = 180f;
        [SerializeField] float moveSpeed = 1.35f;
        [SerializeField] float snapDegrees = 30f;
        [SerializeField] Vector2 roomMin = new Vector2(-7.55f, -5.55f);
        [SerializeField] Vector2 roomMax = new Vector2(0.35f, -0.15f);

        OVRCameraRig _rig;
        BodyPartsExhibit _exhibit;
        ExhibitOverlay _overlay;
        Canvas _canvas;
        Camera _view;
        LineRenderer _ray;
        OVRHand _leftHand;
        OVRHand _rightHand;
        bool _headset;
        bool _rightPinch;
        float _snapReady;
        readonly List<RaycastResult> _uiHits = new List<RaycastResult>();

        public bool HeadsetActive => _headset;
        public Camera ViewCamera => _view;

        void Awake()
        {
            ExhibitStability.Apply();
            _exhibit = FindFirstObjectByType<BodyPartsExhibit>();
            _overlay = FindFirstObjectByType<ExhibitOverlay>();
            _canvas = _overlay != null ? _overlay.GetComponent<Canvas>() : null;
            EnsureRig();
        }

        void Start()
        {
            _headset = _rig != null || HeadsetPresent();
            BindViewCamera();
            DisableStrayCameras();
            ConfigureCameras();
            AttachOverlay();
            if (_exhibit != null && _view != null) _exhibit.SetViewCamera(_view);
            if (_headset) HideDesktopCamera();
            Debug.Log("[HumanXR] Exhibit XR headset=" + _headset
                + " rig=" + (_rig != null)
                + " hands=" + (_leftHand != null && _rightHand != null)
                + " overlay=" + (_overlay != null));
        }

        void Update()
        {
            if (!_headset || _rig == null) return;
            HoldEyeHeightUntilTracked();
            MoveRig();
            SnapTurn();
            UpdatePointer();
            if (PassthroughPressed()) EnterPassthrough();
            if (ViewPressed() && _exhibit != null) _exhibit.CycleView();
        }

        bool _rightMiddlePinch;

        /// <summary>Right grip, or a right-hand thumb-to-middle-finger pinch with hand tracking.</summary>
        bool ViewPressed()
        {
            bool pinch = _rightHand != null && _rightHand.IsTracked
                && _rightHand.GetFingerIsPinching(OVRHand.HandFinger.Middle)
                && !_rightHand.GetFingerIsPinching(OVRHand.HandFinger.Index);
            bool pinchDown = pinch && !_rightMiddlePinch;
            _rightMiddlePinch = pinch;
            return pinchDown || OVRInput.GetDown(OVRInput.RawButton.RHandTrigger);
        }

        void LateUpdate()
        {
            if (_headset) FollowLeftHand();
        }

        void HoldEyeHeightUntilTracked()
        {
            if (_rig.trackingSpace == null) return;
            var pose = OVRPlugin.GetNodePose(OVRPlugin.Node.EyeCenter, OVRPlugin.Step.Render).ToOVRPose();
            bool tracked = pose.position.sqrMagnitude > 0.0001f || Mathf.Abs(pose.orientation.eulerAngles.y) > 0.5f;
            _rig.trackingSpace.localPosition = tracked ? Vector3.zero : new Vector3(0f, 1.60f, 0f);
        }

        static bool HeadsetPresent()
        {
            if (OVRManager.isHmdPresent) return true;
            return XRSettings.isDeviceActive;
        }

        void EnsureRig()
        {
            _rig = FindFirstObjectByType<OVRCameraRig>();
            if (_rig == null && cameraRigPrefab != null)
            {
                var go = Instantiate(cameraRigPrefab);
                go.name = "OVRCameraRig";
                _rig = go.GetComponent<OVRCameraRig>();
            }
            if (_rig == null) return;

            _rig.transform.SetPositionAndRotation(startPosition, Quaternion.Euler(0f, startYaw, 0f));
            var manager = _rig.GetComponent<OVRManager>();
            if (manager == null) manager = _rig.gameObject.AddComponent<OVRManager>();
            manager.trackingOriginType = OVRManager.TrackingOrigin.FloorLevel;
            // The hospital room is fully opaque: no passthrough here. AnatomyMR's own
            // OVRCameraRig turns Insight Passthrough on when detection mode loads.
            manager.isInsightPassthroughEnabled = false;
            var passthrough = _rig.GetComponent<OVRPassthroughLayer>();
            if (passthrough != null) passthrough.enabled = false;
            manager.enableDynamicResolution = false;
            manager.LateLatching = true;
            manager.launchSimultaneousHandsControllersOnStartup = true;

            foreach (var camera in _rig.GetComponentsInChildren<Camera>(true))
            {
                camera.allowMSAA = true;
                camera.nearClipPlane = 0.05f;
                camera.farClipPlane = 80f;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(0.62f, 0.70f, 0.72f, 1f);
                var data = camera.GetComponent<UniversalAdditionalCameraData>();
                if (data == null) data = camera.gameObject.AddComponent<UniversalAdditionalCameraData>();
                data.antialiasing = AntialiasingMode.None;
                data.renderPostProcessing = false;
            }

            EnsureHandsAndControllers();
            BindViewCamera();
            DisableStrayCameras();
        }

        void BindViewCamera()
        {
            if (_rig != null && _rig.centerEyeAnchor != null)
                _view = _rig.centerEyeAnchor.GetComponent<Camera>();
            if (_view == null && _rig != null)
            {
                foreach (var camera in _rig.GetComponentsInChildren<Camera>(true))
                {
                    if (camera.name == "CenterEyeAnchor") { _view = camera; break; }
                }
            }
            if (_view != null)
            {
                _view.enabled = true;
                _view.tag = "MainCamera";
                _view.stereoTargetEye = StereoTargetEyeMask.Both;
            }
        }

        void DisableStrayCameras()
        {
            foreach (var camera in FindObjectsByType<Camera>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (camera == null || camera == _view) continue;
                if (_rig != null && camera.transform.IsChildOf(_rig.transform)) continue;
                if (camera.name == "Exhibit Camera") continue;
                camera.enabled = false;
            }
        }

        void EnsureHandsAndControllers()
        {
            if (_rig.leftHandAnchor != null)
            {
                _leftHand = EnsureHand(_rig.leftHandAnchor, "Left Hand", OVRHand.Hand.HandLeft);
                EnsureController(_rig.leftControllerAnchor != null ? _rig.leftControllerAnchor : _rig.leftHandAnchor,
                    "Left Controller", OVRInput.Controller.LTouch);
            }
            if (_rig.rightHandAnchor != null)
            {
                _rightHand = EnsureHand(_rig.rightHandAnchor, "Right Hand", OVRHand.Hand.HandRight);
                EnsureController(_rig.rightControllerAnchor != null ? _rig.rightControllerAnchor : _rig.rightHandAnchor,
                    "Right Controller", OVRInput.Controller.RTouch);
            }
        }

        OVRHand EnsureHand(Transform anchor, string name, OVRHand.Hand side)
        {
            var existing = anchor.GetComponentInChildren<OVRHand>(true);
            if (existing == null && handPrefab != null)
            {
                var go = Instantiate(handPrefab, anchor);
                go.name = name;
                go.transform.localPosition = Vector3.zero;
                go.transform.localRotation = Quaternion.identity;
                existing = go.GetComponent<OVRHand>();
            }
            if (existing == null) return null;
            SetField(existing, "HandType", side);
            var mesh = existing.GetComponent<OVRMesh>();
            if (mesh != null)
            {
                var meshType = side == OVRHand.Hand.HandLeft ? OVRMesh.MeshType.HandLeft : OVRMesh.MeshType.HandRight;
                var setter = typeof(OVRMesh).GetMethod("SetMeshType", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                if (setter != null) setter.Invoke(mesh, new object[] { meshType });
            }
            var skeleton = existing.GetComponent<OVRSkeleton>();
            if (skeleton != null)
            {
                var skeletonType = side == OVRHand.Hand.HandLeft ? OVRSkeleton.SkeletonType.HandLeft : OVRSkeleton.SkeletonType.HandRight;
                var setter = typeof(OVRSkeleton).GetMethod("SetSkeletonType", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                if (setter != null) setter.Invoke(skeleton, new object[] { skeletonType });
            }
            existing.gameObject.SetActive(true);
            return existing;
        }

        void EnsureController(Transform anchor, string name, OVRInput.Controller controller)
        {
            if (anchor == null) return;
            var existing = anchor.GetComponentInChildren<OVRControllerHelper>(true);
            if (existing == null && controllerPrefab != null)
            {
                var go = Instantiate(controllerPrefab, anchor);
                go.name = name;
                go.transform.localPosition = Vector3.zero;
                go.transform.localRotation = Quaternion.identity;
                existing = go.GetComponent<OVRControllerHelper>();
            }
            if (existing == null) return;
            existing.m_controller = controller;
            existing.m_showState = OVRInput.InputDeviceShowState.ControllerInHandOrNoHand;
            existing.gameObject.SetActive(true);
        }

        static void SetField(object target, string field, object value)
        {
            var info = target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (info != null) info.SetValue(target, value);
        }

        void ConfigureCameras()
        {
            ExhibitStability.Apply();
            XRSettings.eyeTextureResolutionScale = 1f;
            if (_rig != null)
            {
                var manager = _rig.GetComponent<OVRManager>();
                if (manager != null) manager.enableDynamicResolution = false;
            }
        }

        void HideDesktopCamera()
        {
            var desktop = GameObject.Find("Exhibit Camera");
            if (desktop == null) return;
            foreach (var camera in desktop.GetComponentsInChildren<Camera>(true))
                camera.enabled = false;
            var listener = desktop.GetComponent<AudioListener>();
            if (listener != null) listener.enabled = false;
            var look = desktop.GetComponent<ExhibitLook>();
            if (look != null) look.enabled = false;
        }

        void AttachOverlay()
        {
            if (_overlay == null) return;
            var active = _headset && _view != null ? _view : Camera.main;
            if (_canvas != null && active != null) _canvas.worldCamera = active;
            PlaceOverlay();
        }

        void PlaceOverlay()
        {
            if (_overlay == null) return;
            if (_headset)
            {
                FollowLeftHand();
                return;
            }
            var overlay = _overlay.transform;
            overlay.SetParent(null, true);
            var rect = overlay as RectTransform;
            if (rect != null) rect.anchoredPosition = Vector2.zero;
            overlay.localScale = Vector3.one * 0.00145f;
            overlay.SetPositionAndRotation(new Vector3(-3.35f, 1.38f, -1.58f), Quaternion.Euler(2f, 180f, 0f));
        }

        void FollowLeftHand()
        {
            if (_overlay == null || _rig == null) return;
            Transform anchor = LeftHandAnchor();
            if (anchor == null) return;
            var overlay = _overlay.transform;
            if (overlay.parent != anchor) overlay.SetParent(anchor, false);
            var rect = overlay as RectTransform;
            if (rect != null)
            {
                rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
                rect.pivot = new Vector2(0.5f, 0.5f);
                rect.anchoredPosition = Vector2.zero;
                rect.localScale = Vector3.one * 0.00046f;
            }
            else overlay.localScale = Vector3.one * 0.00046f;

            var eye = _view != null ? _view.transform : anchor;
            Vector3 hand = anchor.position;
            Vector3 toEye = eye.position - hand;
            float dist = toEye.magnitude;
            Vector3 pos = hand + Vector3.up * 0.09f;
            if (dist > 0.08f) pos += toEye.normalized * Mathf.Min(0.10f, dist * 0.22f);
            overlay.position = pos;
            Vector3 face = pos - eye.position;
            if (face.sqrMagnitude > 0.0001f)
                overlay.rotation = Quaternion.LookRotation(face.normalized, Vector3.up);
        }

        Transform LeftHandAnchor()
        {
            if (_leftHand != null && _leftHand.IsTracked) return _leftHand.transform;
            if (_rig.leftControllerAnchor != null) return _rig.leftControllerAnchor;
            if (_rig.leftHandAnchor != null) return _rig.leftHandAnchor;
            return _leftHand != null ? _leftHand.transform : null;
        }

        public void EnterPassthrough()
        {
            SceneManager.LoadScene(ModeSwitchButton.DetectionScene);
        }

        static bool PassthroughPressed()
        {
            return OVRInput.GetDown(OVRInput.Button.Three, OVRInput.Controller.LTouch)
                || OVRInput.GetDown(OVRInput.RawButton.X)
                || OVRInput.GetDown(OVRInput.Button.Three);
        }

        void MoveRig()
        {
            Vector2 stick = OVRInput.Get(OVRInput.Axis2D.PrimaryThumbstick);
            if (stick.sqrMagnitude < 0.04f) return;
            var head = _view != null ? _view.transform : _rig.centerEyeAnchor;
            Vector3 forward = head.forward;
            Vector3 right = head.right;
            forward.y = 0f;
            right.y = 0f;
            forward.Normalize();
            right.Normalize();
            Vector3 delta = (forward * stick.y + right * stick.x) * moveSpeed * Time.deltaTime;
            Vector3 next = _rig.transform.position + delta;
            next.x = Mathf.Clamp(next.x, roomMin.x, roomMax.x);
            next.z = Mathf.Clamp(next.z, roomMin.y, roomMax.y);
            next.y = 0f;
            _rig.transform.position = next;
        }

        void SnapTurn()
        {
            if (Time.unscaledTime < _snapReady) return;
            float x = OVRInput.Get(OVRInput.Axis2D.SecondaryThumbstick).x;
            if (Mathf.Abs(x) < 0.7f) return;
            float yaw = x > 0f ? snapDegrees : -snapDegrees;
            var head = _view != null ? _view.transform : _rig.transform;
            _rig.transform.RotateAround(head.position, Vector3.up, yaw);
            _snapReady = Time.unscaledTime + 0.28f;
        }

        void UpdatePointer()
        {
            if (!TryPointerRay(out var ray, out bool pressed))
            {
                if (_ray != null) _ray.enabled = false;
                return;
            }
            DrawRay(ray);
            if (!pressed) return;
            if (TryClickUi(ray)) return;
            if (_exhibit != null) _exhibit.SelectFromRay(ray);
        }

        bool TryPointerRay(out Ray ray, out bool pressed)
        {
            ray = default;
            pressed = false;
            if (_rightHand != null && _rightHand.IsTracked && _rightHand.IsPointerPoseValid)
            {
                var pose = _rightHand.PointerPose;
                ray = new Ray(pose.position, pose.forward);
                bool pinch = _rightHand.GetFingerIsPinching(OVRHand.HandFinger.Index);
                pressed = pinch && !_rightPinch;
                _rightPinch = pinch;
                return true;
            }
            _rightPinch = false;
            var anchor = _rig.rightControllerAnchor != null ? _rig.rightControllerAnchor : _rig.rightHandAnchor;
            if (anchor == null) return false;
            ray = new Ray(anchor.position, anchor.forward);
            pressed = OVRInput.GetDown(OVRInput.Button.PrimaryIndexTrigger, OVRInput.Controller.RTouch)
                || OVRInput.GetDown(OVRInput.Button.PrimaryIndexTrigger);
            return OVRInput.IsControllerConnected(OVRInput.Controller.RTouch)
                || OVRInput.IsControllerConnected(OVRInput.Controller.Touch)
                || HeadsetPresent();
        }

        void DrawRay(Ray ray)
        {
            if (_ray == null)
            {
                var go = new GameObject("Exhibit Pointer");
                go.transform.SetParent(transform, false);
                _ray = go.AddComponent<LineRenderer>();
                _ray.positionCount = 2;
                _ray.startWidth = 0.006f;
                _ray.endWidth = 0.002f;
                _ray.useWorldSpace = true;
                var shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default");
                _ray.material = new Material(shader);
                _ray.startColor = new Color(0.45f, 0.82f, 0.76f, 0.95f);
                _ray.endColor = new Color(0.45f, 0.82f, 0.76f, 0.15f);
            }
            _ray.enabled = true;
            float length = 4.5f;
            if (Physics.Raycast(ray, out var hit, length)) length = hit.distance;
            _ray.SetPosition(0, ray.origin);
            _ray.SetPosition(1, ray.origin + ray.direction * length);
        }

        bool TryClickUi(Ray ray)
        {
            if (_canvas == null || _view == null || EventSystem.current == null) return false;
            var plane = new Plane(_canvas.transform.forward, _canvas.transform.position);
            if (!plane.Raycast(ray, out float dist) || dist > 8f) return false;
            Vector3 world = ray.GetPoint(dist);
            Vector3 screen = _view.WorldToScreenPoint(world);
            if (screen.z < 0f) return false;
            var data = new PointerEventData(EventSystem.current) { position = screen };
            _uiHits.Clear();
            EventSystem.current.RaycastAll(data, _uiHits);
            foreach (var hit in _uiHits)
            {
                var button = hit.gameObject.GetComponentInParent<Button>();
                if (button == null) continue;
                button.onClick.Invoke();
                return true;
            }
            return _uiHits.Count > 0;
        }
    }
}
