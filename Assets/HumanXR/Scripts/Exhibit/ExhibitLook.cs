using UnityEngine;
using UnityEngine.InputSystem;

namespace HumanXR
{
    /// <summary>Editor and desktop look controls for the hospital exhibit.</summary>
    public class ExhibitLook : MonoBehaviour
    {
        [SerializeField] float sensitivity = 0.12f;
        [SerializeField] float moveSpeed = 1.4f;
        float _yaw;
        float _pitch;

        void Start()
        {
            var e = transform.eulerAngles;
            _yaw = e.y;
            _pitch = e.x;
        }

        void Update()
        {
            Look();
            Move();
        }

        void Look()
        {
            var mouse = Mouse.current;
            if (mouse == null || !mouse.rightButton.isPressed) return;
            Vector2 delta = mouse.delta.ReadValue();
            _yaw += delta.x * sensitivity;
            _pitch = Mathf.Clamp(_pitch - delta.y * sensitivity, -70f, 70f);
            transform.rotation = Quaternion.Euler(_pitch, _yaw, 0f);
        }

        void Move()
        {
            var keyboard = Keyboard.current;
            if (keyboard == null) return;
            Vector3 move = Vector3.zero;
            if (keyboard.wKey.isPressed || keyboard.upArrowKey.isPressed) move += Vector3.forward;
            if (keyboard.sKey.isPressed || keyboard.downArrowKey.isPressed) move += Vector3.back;
            if (keyboard.aKey.isPressed || keyboard.leftArrowKey.isPressed) move += Vector3.left;
            if (keyboard.dKey.isPressed || keyboard.rightArrowKey.isPressed) move += Vector3.right;
            if (move.sqrMagnitude < 0.01f) return;
            move = Quaternion.Euler(0f, _yaw, 0f) * move.normalized;
            Vector3 next = transform.position + move * moveSpeed * Time.deltaTime;
            next.x = Mathf.Clamp(next.x, -7.55f, 0.35f);
            next.z = Mathf.Clamp(next.z, -5.55f, -0.15f);
            transform.position = next;
        }
    }
}
