using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace HordeSimulator.ECS
{
    /// <summary>
    /// Computes a flow field via BFS from the target cell.
    /// Only runs when a FlowFieldDirtyTag is present on the flow field entity.
    /// </summary>
    [BurstCompile]
    public partial struct FlowFieldSystem : ISystem
    {
        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<GridSettingsComponent>();
            state.RequireForUpdate<FlowFieldTagComponent>();
            state.RequireForUpdate<FlowFieldDirtyTag>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var gridSettings = SystemAPI.GetSingleton<GridSettingsComponent>();
            int width = gridSettings.GridWidth;
            int height = gridSettings.GridHeight;
            int totalCells = width * height;

            // Get the flow field entity and its buffer
            var ffEntity = SystemAPI.GetSingletonEntity<FlowFieldTagComponent>();
            var buffer = SystemAPI.GetBuffer<FlowFieldCellComponent>(ffEntity);

            // Ensure buffer is correctly sized
            if (buffer.Length != totalCells)
            {
                buffer.ResizeUninitialized(totalCells);
                // Initialize all cells as walkable with zero direction
                for (int i = 0; i < totalCells; i++)
                {
                    buffer[i] = new FlowFieldCellComponent
                    {
                        Direction = float2.zero,
                        IsWalkable = 1
                    };
                }
            }

            // --- BFS to compute distances ---
            var distances = new NativeArray<int>(totalCells, Allocator.Temp);
            for (int i = 0; i < totalCells; i++)
                distances[i] = int.MaxValue;

            var queue = new NativeQueue<int2>(Allocator.Temp);
            var targetCell = gridSettings.TargetCell;

            // Validate target
            if (GridUtils.IsInBounds(targetCell, width, height))
            {
                int targetIdx = GridUtils.GridIndex(targetCell, width);
                distances[targetIdx] = 0;
                queue.Enqueue(targetCell);
            }

            // 4-directional neighbors
            var neighbors = new NativeArray<int2>(4, Allocator.Temp);
            neighbors[0] = new int2(1, 0);
            neighbors[1] = new int2(-1, 0);
            neighbors[2] = new int2(0, 1);
            neighbors[3] = new int2(0, -1);

            while (queue.Count > 0)
            {
                int2 current = queue.Dequeue();
                int currentIdx = GridUtils.GridIndex(current, width);
                int currentDist = distances[currentIdx];

                for (int n = 0; n < 4; n++)
                {
                    int2 neighbor = current + neighbors[n];

                    if (!GridUtils.IsInBounds(neighbor, width, height))
                        continue;

                    int neighborIdx = GridUtils.GridIndex(neighbor, width);

                    // Skip walls
                    if (buffer[neighborIdx].IsWalkable == 0)
                        continue;

                    int newDist = currentDist + 1;
                    if (newDist < distances[neighborIdx])
                    {
                        distances[neighborIdx] = newDist;
                        queue.Enqueue(neighbor);
                    }
                }
            }

            // --- Compute flow directions ---
            // 8-directional neighbors for smoother flow
            var dirNeighbors = new NativeArray<int2>(8, Allocator.Temp);
            dirNeighbors[0] = new int2(1, 0);
            dirNeighbors[1] = new int2(-1, 0);
            dirNeighbors[2] = new int2(0, 1);
            dirNeighbors[3] = new int2(0, -1);
            dirNeighbors[4] = new int2(1, 1);
            dirNeighbors[5] = new int2(1, -1);
            dirNeighbors[6] = new int2(-1, 1);
            dirNeighbors[7] = new int2(-1, -1);

            for (int i = 0; i < totalCells; i++)
            {
                if (distances[i] == int.MaxValue)
                    continue; // unreachable

                int2 cellPos = GridUtils.GridPos(i, width);
                int bestDist = distances[i];
                int2 bestNeighborPos = cellPos;

                for (int n = 0; n < 8; n++)
                {
                    int2 neighbor = cellPos + dirNeighbors[n];

                    if (!GridUtils.IsInBounds(neighbor, width, height))
                        continue;

                    int neighborIdx = GridUtils.GridIndex(neighbor, width);
                    if (distances[neighborIdx] < bestDist)
                    {
                        bestDist = distances[neighborIdx];
                        bestNeighborPos = neighbor;
                    }
                }

                float2 dir = float2.zero;
                if (bestDist < distances[i])
                {
                    float2 diff = new float2(
                        bestNeighborPos.x - cellPos.x,
                        bestNeighborPos.y - cellPos.y
                    );
                    dir = math.normalizesafe(diff);
                }

                var cell = buffer[i];
                cell.Direction = dir;
                buffer[i] = cell;
            }

            // Clean up and remove dirty tag
            distances.Dispose();
            queue.Dispose();
            neighbors.Dispose();
            dirNeighbors.Dispose();

            state.EntityManager.RemoveComponent<FlowFieldDirtyTag>(ffEntity);
        }
    }
}
