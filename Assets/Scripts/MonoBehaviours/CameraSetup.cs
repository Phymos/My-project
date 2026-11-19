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

        [Tooltip("Camera pitch angle in degrees")]
        [Range(20f, 75f)]
        public float pitchAngle = 48f;

        [Tooltip("Height above the ground")]
        public float cameraHeight = 65f;

        [Tooltip("Z position of the camera behind the horde")]
        public float cameraZ = 5f;

        void Start()
        {
            SetupCamera();
        }

        void SetupCamera()
        {
            float centerX = gridWorldWidth * 0.5f;
            transform.position = new Vector3(centerX, cameraHeight, cameraZ);
            transform.rotation = Quaternion.Euler(pitchAngle, 0f, 0f);
        }

#if UNITY_EDITOR
        void OnValidate()
        {
            SetupCamera();
        }
#endif
    }
}
