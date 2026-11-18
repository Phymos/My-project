using UnityEngine;

namespace HordeSimulator
{
    /// <summary>
    /// Sets up the camera for the horde game prototype.
    /// Provides a slight angle (~30°) top-down view of the battlefield.
    /// Attach to the Main Camera.
    /// </summary>
    public class CameraSetup : MonoBehaviour
    {
        [Header("Camera Settings")]
        [Tooltip("Grid width and cell size to compute camera position")]
        public float gridWorldWidth = 100f;
        public float gridWorldHeight = 100f;

        [Tooltip("Camera pitch angle in degrees (0 = straight down, 90 = horizontal)")]
        [Range(15f, 60f)]
        public float pitchAngle = 30f;

        [Tooltip("Height above the grid center")]
        public float cameraHeight = 80f;

        void Start()
        {
            SetupCamera();
        }

        void SetupCamera()
        {
            float centerX = gridWorldWidth * 0.5f;
            float centerZ = gridWorldHeight * 0.5f;

            // Position camera behind and above the center
            float offsetZ = cameraHeight / Mathf.Tan(pitchAngle * Mathf.Deg2Rad);

            transform.position = new Vector3(centerX, cameraHeight, centerZ - offsetZ * 0.5f);
            transform.rotation = Quaternion.Euler(pitchAngle + 20f, 0f, 0f);
        }

#if UNITY_EDITOR
        void OnValidate()
        {
            SetupCamera();
        }
#endif
    }
}
