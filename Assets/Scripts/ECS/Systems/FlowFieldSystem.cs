using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace HordeSimulator.ECS
{
    /// <summary>
    /// Computes the flow field with Dijkstra from all target cells (the citadel).
    /// Breakable walls are not hard obstacles: they cost <see cref="FlowFieldCellComponent.WallCost"/>
    /// to cross, so the horde naturally flows toward the cheapest (weakest / closest) wall
    /// and starts hitting it. When a wall falls its cost drops to 1 and the breach pulls
    /// everyone in. Only runs when a FlowFieldDirtyTag is present.
    /// </summary>
    [BurstCompile]
    [UpdateInGroup(typeof(HordeSimulationGroup))]
    [UpdateAfter(typeof(CastleBuildSystem))]
    public partial struct FlowFieldSystem : ISystem
    {
        private const float Diagonal = 1.41421356f;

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

            var ffEntity = SystemAPI.GetSingletonEntity<FlowFieldTagComponent>();
            var buffer = SystemAPI.GetBuffer<FlowFieldCellComponent>(ffEntity);
            EnsureSized(buffer, totalCells);

            var dist = new NativeArray<float>(totalCells, Allocator.Temp);
            var closed = new NativeArray<byte>(totalCells, Allocator.Temp);
            var heap = new MinHeap(totalCells * 2, Allocator.Temp);

            for (int i = 0; i < totalCells; i++) dist[i] = float.MaxValue;

            // Sources: target cells, or the configured target as fallback.
            bool anySource = false;
            for (int i = 0; i < totalCells; i++)
            {
                if (buffer[i].IsTarget == 1)
                {
                    dist[i] = 0f;
                    heap.Push(0f, i);
                    anySource = true;
                }
            }
            if (!anySource && GridUtils.IsInBounds(gridSettings.TargetCell, width, height))
            {
                int t = GridUtils.GridIndex(gridSettings.TargetCell, width);
                dist[t] = 0f;
                heap.Push(0f, t);
            }

            // Dijkstra, 8-neighbour, no corner cutting through blocked cells.
            while (heap.Count > 0)
            {
                heap.Pop(out float d, out int idx);
                if (closed[idx] == 1) continue;
                closed[idx] = 1;

                int cx = idx % width;
                int cz = idx / width;

                for (int n = 0; n < 8; n++)
                {
                    int2 off = Offset(n);
                    int nx = cx + off.x;
                    int nz = cz + off.y;
                    if (nx < 0 || nz < 0 || nx >= width || nz >= height) continue;
                    int nIdx = nz * width + nx;
                    if (closed[nIdx] == 1) continue;

                    var nCell = buffer[nIdx];
                    float enter = EnterCost(nCell);
                    if (enter < 0f) continue;

                    bool diagonal = off.x != 0 && off.y != 0;
                    if (diagonal)
                    {
                        // forbid squeezing diagonally between two obstacles
                        var a = buffer[cz * width + nx];
                        var b = buffer[nz * width + cx];
                        if (a.IsWalkable == 0 || b.IsWalkable == 0) continue;
                    }

                    float nd = d + enter * (diagonal ? Diagonal : 1f);
                    if (nd < dist[nIdx])
                    {
                        dist[nIdx] = nd;
                        heap.Push(nd, nIdx);
                    }
                }
            }

            // Directions: point to the lowest-distance neighbour.
            for (int i = 0; i < totalCells; i++)
            {
                var cell = buffer[i];
                cell.Distance = dist[i];
                cell.Direction = float2.zero;

                if (dist[i] < float.MaxValue && cell.IsTarget == 0)
                {
                    int cx = i % width;
                    int cz = i / width;
                    float best = dist[i];
                    int2 bestOff = int2.zero;

                    for (int n = 0; n < 8; n++)
                    {
                        int2 off = Offset(n);
                        int nx = cx + off.x;
                        int nz = cz + off.y;
                        if (nx < 0 || nz < 0 || nx >= width || nz >= height) continue;
                        if (off.x != 0 && off.y != 0)
                        {
                            if (buffer[cz * width + nx].IsWalkable == 0 || buffer[nz * width + cx].IsWalkable == 0)
                                continue;
                        }
                        float nd = dist[nz * width + nx];
                        if (nd < best)
                        {
                            best = nd;
                            bestOff = off;
                        }
                    }

                    cell.Direction = math.normalizesafe(new float2(bestOff.x, bestOff.y));
                }

                buffer[i] = cell;
            }

            dist.Dispose();
            closed.Dispose();
            heap.Dispose();

            state.EntityManager.RemoveComponent<FlowFieldDirtyTag>(ffEntity);
        }

        /// <summary>-1 = impassable, otherwise the cost of stepping into the cell.</summary>
        /// <summary>Extra flow cost of walking over rubble (units are also slowed there, see UnitMovementSystem).</summary>
        public const float RubbleExtraCost = 1.5f;

        private static float EnterCost(in FlowFieldCellComponent cell)
        {
            if (cell.IsWalkable == 1) return cell.Rubble == 1 ? 1f + RubbleExtraCost : 1f;
            if (cell.WallCost > 0f) return 1f + cell.WallCost;
            return -1f;
        }

        private static int2 Offset(int n)
        {
            switch (n)
            {
                case 0: return new int2(1, 0);
                case 1: return new int2(-1, 0);
                case 2: return new int2(0, 1);
                case 3: return new int2(0, -1);
                case 4: return new int2(1, 1);
                case 5: return new int2(1, -1);
                case 6: return new int2(-1, 1);
                default: return new int2(-1, -1);
            }
        }

        public static void EnsureSized(DynamicBuffer<FlowFieldCellComponent> buffer, int totalCells)
        {
            if (buffer.Length == totalCells) return;
            buffer.ResizeUninitialized(totalCells);
            for (int i = 0; i < totalCells; i++)
            {
                buffer[i] = new FlowFieldCellComponent
                {
                    Direction = float2.zero,
                    IsWalkable = 1,
                    IsTarget = 0,
                    WallCost = 0f,
                    Distance = float.MaxValue
                };
            }
        }
    }
}
