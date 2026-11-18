using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace HordeSimulator
{
    /// <summary>
    /// Debug visualization for the flow field and wall layout.
    /// Draws gizmos in the Scene view showing flow directions and wall cells.
    /// Attach to any GameObject in the scene (not SubScene).
    /// </summary>
    public class FlowFieldDebugView : MonoBehaviour
    {
        [Header("Visualization")]
        public bool showFlowDirections = true;
        public bool showWalls = true;
        public bool showGrid = false;

        [Range(1, 10)]
        [Tooltip("Only show every Nth cell's direction arrow (for performance)")]
        public int directionSkip = 2;

        public Color walkableColor = new Color(0.2f, 0.8f, 0.2f, 0.3f);
        public Color wallColor = new Color(0.8f, 0.2f, 0.2f, 0.8f);
        public Color directionColor = Color.cyan;

#if UNITY_EDITOR
        void OnDrawGizmos()
        {
            if (!Application.isPlaying)
                return;

            var world = World.DefaultGameObjectInjectionWorld;
            if (world == null)
                return;

            var em = world.EntityManager;

            // Get grid settings
            var gridQuery = em.CreateEntityQuery(typeof(HordeSimulator.ECS.GridSettingsComponent));
            if (gridQuery.IsEmpty)
                return;

            var gridSettings = gridQuery.GetSingleton<HordeSimulator.ECS.GridSettingsComponent>();
            int width = gridSettings.GridWidth;
            int height = gridSettings.GridHeight;
            float cellSize = gridSettings.CellSize;
            float3 origin = gridSettings.GridOrigin;

            // Get flow field buffer
            var ffQuery = em.CreateEntityQuery(
                typeof(HordeSimulator.ECS.FlowFieldTagComponent),
                typeof(HordeSimulator.ECS.FlowFieldCellComponent));

            if (ffQuery.IsEmpty)
                return;

            var ffEntity = ffQuery.GetSingletonEntity();
            var buffer = em.GetBuffer<HordeSimulator.ECS.FlowFieldCellComponent>(ffEntity);

            if (buffer.Length == 0)
                return;

            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int idx = y * width + x;
                    if (idx >= buffer.Length) continue;

                    var cell = buffer[idx];
                    float3 worldPos = ECS.GridUtils.GridToWorld(new int2(x, y), origin, cellSize);
                    Vector3 center = new Vector3(worldPos.x, 0.01f, worldPos.z);

                    // Draw walls
                    if (showWalls && cell.IsWalkable == 0)
                    {
                        Gizmos.color = wallColor;
                        Gizmos.DrawCube(center, new Vector3(cellSize * 0.9f, 0.5f, cellSize * 0.9f));
                    }

                    // Draw grid
                    if (showGrid && cell.IsWalkable == 1)
                    {
                        Gizmos.color = walkableColor;
                        Gizmos.DrawWireCube(center, new Vector3(cellSize, 0.01f, cellSize));
                    }

                    // Draw flow directions
                    if (showFlowDirections && cell.IsWalkable == 1
                        && x % directionSkip == 0 && y % directionSkip == 0)
                    {
                        float2 dir = cell.Direction;
                        if (math.lengthsq(dir) > 0.01f)
                        {
                            Gizmos.color = directionColor;
                            Vector3 dirVec = new Vector3(dir.x, 0f, dir.y) * cellSize * 0.4f;
                            Gizmos.DrawLine(center, center + dirVec);

                            // Arrow head
                            Gizmos.DrawSphere(center + dirVec, cellSize * 0.05f);
                        }
                    }
                }
            }
        }
#endif
    }
}
