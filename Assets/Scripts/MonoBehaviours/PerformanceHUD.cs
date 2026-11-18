using UnityEngine;
using Unity.Entities;

namespace HordeSimulator
{
    /// <summary>
    /// Runtime stats display — shows unit count, FPS, and ECS entity count.
    /// Attach to any GameObject (not SubScene).
    /// </summary>
    public class PerformanceHUD : MonoBehaviour
    {
        private float _deltaTime;
        private GUIStyle _style;

        void Update()
        {
            _deltaTime += (Time.unscaledDeltaTime - _deltaTime) * 0.1f;
        }

        void OnGUI()
        {
            if (_style == null)
            {
                _style = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 18,
                    fontStyle = FontStyle.Bold,
                    normal = { textColor = Color.white }
                };
            }

            float fps = 1.0f / _deltaTime;
            float ms = _deltaTime * 1000f;

            int entityCount = 0;
            if (World.DefaultGameObjectInjectionWorld != null)
            {
                entityCount = World.DefaultGameObjectInjectionWorld.EntityManager
                    .UniversalQuery.CalculateEntityCount();
            }

            string text = $"FPS: {fps:F0} ({ms:F1}ms)\nEntities: {entityCount:N0}";

            // Shadow
            GUI.Label(new Rect(12, 12, 300, 60), text,
                new GUIStyle(_style) { normal = { textColor = Color.black } });

            // Text
            GUI.Label(new Rect(10, 10, 300, 60), text, _style);
        }
    }
}
