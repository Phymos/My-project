using Unity.Burst;
using Unity.Entities;
using Unity.Mathematics;

namespace HordeSimulator.ECS
{
    /// <summary>
    /// Marks wall cells in the flow field buffer as non-walkable.
    /// Runs once at startup after flow field buffer is initialized.
    /// Creates a U-shaped wall (3-sided castle).
    /// </summary>
    [BurstCompile]
    [UpdateBefore(typeof(FlowFieldSystem))]
    public partial struct WallSetupSystem : ISystem
    {
        private bool _hasRun;

        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            _hasRun = false;
            state.RequireForUpdate<GridSettingsComponent>();
            state.RequireForUpdate<FlowFieldTagComponent>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            if (_hasRun)
            {
                state.Enabled = false;
                return;
            }

            var gridSettings = SystemAPI.GetSingleton<GridSettingsComponent>();
            int width = gridSettings.GridWidth;
            int height = gridSettings.GridHeight;
            int totalCells = width * height;

            var ffEntity = SystemAPI.GetSingletonEntity<FlowFieldTagComponent>();
            var buffer = SystemAPI.GetBuffer<FlowFieldCellComponent>(ffEntity);

            // Ensure buffer is sized
            if (buffer.Length != totalCells)
            {
                buffer.ResizeUninitialized(totalCells);
                for (int i = 0; i < totalCells; i++)
                {
                    buffer[i] = new FlowFieldCellComponent
                    {
                        Direction = float2.zero,
                        IsWalkable = 1
                    };
                }
            }

            // --- U-shaped wall ---
            // Wall parameters (in grid cells)
            int wallThickness = 2;

            // Back wall: runs horizontally near the top of the grid
            int backWallY = (int)(height * 0.75f);
            int wallLeftX = (int)(width * 0.2f);
            int wallRightX = (int)(width * 0.8f);

            // Side walls: run vertically from back wall downward
            int sideWallLength = (int)(height * 0.3f);

            // Back wall (horizontal)
            for (int x = wallLeftX; x <= wallRightX; x++)
            {
                for (int t = 0; t < wallThickness; t++)
                {
                    int y = backWallY + t;
                    if (GridUtils.IsInBounds(new int2(x, y), width, height))
                    {
                        int idx = GridUtils.GridIndex(new int2(x, y), width);
                        var cell = buffer[idx];
                        cell.IsWalkable = 0;
                        buffer[idx] = cell;
                    }
                }
            }

            // Left wall (vertical, going down from back wall)
            for (int y = backWallY; y >= backWallY - sideWallLength; y--)
            {
                for (int t = 0; t < wallThickness; t++)
                {
                    int x = wallLeftX + t;
                    if (GridUtils.IsInBounds(new int2(x, y), width, height))
                    {
                        int idx = GridUtils.GridIndex(new int2(x, y), width);
                        var cell = buffer[idx];
                        cell.IsWalkable = 0;
                        buffer[idx] = cell;
                    }
                }
            }

            // Right wall (vertical, going down from back wall)
            for (int y = backWallY; y >= backWallY - sideWallLength; y--)
            {
                for (int t = 0; t < wallThickness; t++)
                {
                    int x = wallRightX - t;
                    if (GridUtils.IsInBounds(new int2(x, y), width, height))
                    {
                        int idx = GridUtils.GridIndex(new int2(x, y), width);
                        var cell = buffer[idx];
                        cell.IsWalkable = 0;
                        buffer[idx] = cell;
                    }
                }
            }

            // Add dirty tag to trigger flow field recalculation
            if (!state.EntityManager.HasComponent<FlowFieldDirtyTag>(ffEntity))
            {
                state.EntityManager.AddComponent<FlowFieldDirtyTag>(ffEntity);
            }

            _hasRun = true;
            state.Enabled = false;
        }
    }
}
