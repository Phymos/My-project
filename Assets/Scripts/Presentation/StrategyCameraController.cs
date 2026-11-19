using HordeSimulator.ECS;
using UnityEngine;
using UnityEngine.InputSystem;

namespace HordeSimulator.Presentation
{
    /// <summary>
    /// Watch-the-siege camera: WASD / arrows pan, mouse wheel zoom, right mouse drag pan,
    /// Q/E rotate, F to frame the castle. Uses unscaled time so it works while paused.
    /// Frames the castle by itself when a wave's preparation begins and when a map is loaded
    /// (the castle moves to the city's defense site; grid == world coordinates).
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

        [Tooltip("Framing: focus sits this far south of the citadel so the pitched camera shows the approach.")]
        public float frameOffsetZ = 18f;

        private Vector3 _homeFocus;
        private float _homeDistance;
        private int _seenMapVersion = -1;
        private GamePhase _seenPhase = GamePhase.Boot;
        private int _seenWave = -1;

        private void Start()
        {
            _homeFocus = focus;
            _homeDistance = distance;
            Apply();
        }

        private void LateUpdate()
        {
            AutoFrame();
            float dt = Time.unscaledDeltaTime;
            var kb = HotkeysBlocked() ? null : Keyboard.current;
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

        /// <summary>
        /// Keyboard hotkeys (camera WASD/Q/E/F, heatmap H) are off while an IMGUI text field has focus
        /// and on the map selection screen, where the player types city names and coordinates.
        /// </summary>
        public static bool HotkeysBlocked()
        {
            if (GUIUtility.keyboardControl != 0) return true;
            return HordeBridge.IsReady && HordeBridge.Game.Phase == GamePhase.MapSelect;
        }

        /// <summary>Re-frames the castle at the start of each wave and whenever the map / window changes.</summary>
        private void AutoFrame()
        {
            if (!HordeBridge.IsReady) return;
            HordeBridge.Sync();
            var game = HordeBridge.Game;
            var map = HordeBridge.MapState;
            bool waveStart = game.Phase == GamePhase.Preparation &&
                             (_seenPhase != GamePhase.Preparation || game.Wave != _seenWave);
            bool mapChanged = map.Version != _seenMapVersion;
            _seenPhase = game.Phase;
            _seenWave = game.Wave;
            _seenMapVersion = map.Version;
            if (waveStart || mapChanged) FrameCastle();
        }

        /// <summary>Points the camera at the citadel and fits the pan bounds / zoom range to the map.</summary>
        public void FrameCastle()
        {
            if (!HordeBridge.IsReady) return;
            var map = HordeBridge.MapState;
            var grid = HordeBridge.Grid;
            Vector2 citadel = new Vector2(CastleLayout.CenterX + 0.5f + map.CastleOffset.x,
                                          CastleLayout.CenterZ + 0.5f + map.CastleOffset.y);

            float window = Mathf.Max(grid.GridWidth, grid.GridHeight);
            var city = HordeBridge.CurrentCity;
            if (map.HasCity == 1 && city != null)
            {
                // the whole city is drawn (outside the window darkened): allow looking at all of it
                boundsMin = new Vector2(-map.WindowMin.x - 10f, -map.WindowMin.y - 10f);
                boundsMax = new Vector2(city.Size - map.WindowMin.x + 10f, city.Size - map.WindowMin.y + 10f);
            }
            else
            {
                boundsMin = new Vector2(-10f, -10f);
                boundsMax = new Vector2(window + 10f, window + 10f);
            }
            maxDistance = Mathf.Max(140f, window * 1.2f);

            _homeFocus = new Vector3(citadel.x, 0f, citadel.y - frameOffsetZ);
            _homeDistance = 80f;
            focus = _homeFocus;
            distance = _homeDistance;
            yaw = 0f;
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
