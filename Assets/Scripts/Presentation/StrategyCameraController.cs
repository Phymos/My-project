using UnityEngine;
using UnityEngine.InputSystem;

namespace HordeSimulator.Presentation
{
    /// <summary>
    /// Watch-the-siege camera: WASD / arrows pan, mouse wheel zoom, right mouse drag pan,
    /// Q/E rotate, F to frame the castle. Uses unscaled time so it works while paused.
    /// </summary>
    public class StrategyCameraController : MonoBehaviour
    {
        public Vector3 focus = new Vector3(50f, 0f, 52f);
        public float distance = 80f;
        public float minDistance = 18f;
        public float maxDistance = 140f;
        public float pitch = 52f;
        public float yaw;
        public float panSpeed = 40f;
        public float zoomSpeed = 0.12f;
        public Vector2 boundsMin = new Vector2(-10f, -10f);
        public Vector2 boundsMax = new Vector2(110f, 110f);

        private Vector3 _homeFocus;
        private float _homeDistance;

        private void Start()
        {
            _homeFocus = focus;
            _homeDistance = distance;
            Apply();
        }

        private void LateUpdate()
        {
            float dt = Time.unscaledDeltaTime;
            var kb = Keyboard.current;
            var mouse = Mouse.current;

            Vector2 move = Vector2.zero;
            if (kb != null)
            {
                if (kb.wKey.isPressed || kb.upArrowKey.isPressed) move.y += 1f;
                if (kb.sKey.isPressed || kb.downArrowKey.isPressed) move.y -= 1f;
                if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) move.x += 1f;
                if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) move.x -= 1f;
                if (kb.qKey.isPressed) yaw -= 70f * dt;
                if (kb.eKey.isPressed) yaw += 70f * dt;
                if (kb.fKey.wasPressedThisFrame) { focus = _homeFocus; distance = _homeDistance; yaw = 0f; }
            }

            float speed = panSpeed * (distance / 80f);
            var rot = Quaternion.Euler(0f, yaw, 0f);
            focus += rot * new Vector3(move.x, 0f, move.y) * speed * dt;

            if (mouse != null)
            {
                float scroll = mouse.scroll.ReadValue().y;
                if (Mathf.Abs(scroll) > 0.01f)
                    distance *= 1f - Mathf.Sign(scroll) * zoomSpeed;

                if (mouse.rightButton.isPressed)
                {
                    Vector2 delta = mouse.delta.ReadValue();
                    focus -= rot * new Vector3(delta.x, 0f, delta.y) * (distance / 900f);
                }
            }

            distance = Mathf.Clamp(distance, minDistance, maxDistance);
            focus.x = Mathf.Clamp(focus.x, boundsMin.x, boundsMax.x);
            focus.z = Mathf.Clamp(focus.z, boundsMin.y, boundsMax.y);
            Apply();
        }

        private void Apply()
        {
            var rotation = Quaternion.Euler(pitch, yaw, 0f);
            transform.rotation = rotation;
            transform.position = focus - rotation * Vector3.forward * distance;
        }

        /// <summary>Ground point under the mouse (y = 0 plane), for ability targeting.</summary>
        public static bool MouseGroundPoint(Camera cam, out Vector3 point)
        {
            point = default;
            if (cam == null || Mouse.current == null) return false;
            var ray = cam.ScreenPointToRay(Mouse.current.position.ReadValue());
            var plane = new Plane(Vector3.up, Vector3.zero);
            if (!plane.Raycast(ray, out float enter)) return false;
            point = ray.GetPoint(enter);
            return true;
        }
    }
}
