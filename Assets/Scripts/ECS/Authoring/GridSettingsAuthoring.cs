using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace HordeSimulator.ECS
{
    /// <summary>
    /// Authoring component for grid settings.
    /// Place on a GameObject in a SubScene to configure the flow field grid.
    /// </summary>
    public class GridSettingsAuthoring : MonoBehaviour
    {
        [Header("Grid Dimensions")]
        public int gridWidth = 100;
        public int gridHeight = 100;
        public float cellSize = 1f;

        [Header("Target")]
        [Tooltip("Grid cell the horde flows toward (center of castle courtyard)")]
        public Vector2Int targetCell = new Vector2Int(50, 74);

        public class Baker : Unity.Entities.Baker<GridSettingsAuthoring>
        {
            public override void Bake(GridSettingsAuthoring authoring)
            {
                var entity = GetEntity(TransformUsageFlags.None);

                AddComponent(entity, new GridSettingsComponent
                {
                    GridWidth = authoring.gridWidth,
                    GridHeight = authoring.gridHeight,
                    CellSize = authoring.cellSize,
                    GridOrigin = float3.zero,
                    TargetCell = new int2(authoring.targetCell.x, authoring.targetCell.y)
                });
            }
        }
    }
}
