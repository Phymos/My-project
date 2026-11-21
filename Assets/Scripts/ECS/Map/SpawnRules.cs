using Unity.Collections;
using Unity.Mathematics;

namespace HordeSimulator.ECS
{
    /// <summary>
    /// Where the horde may emerge (Burst friendly, static, no managed types).
    /// Cells are grid (== world, GridOrigin 0) coordinates of the current window.
    /// A spawn cell must be inside the window, walkable, reachable (finite flow field
    /// <see cref="FlowFieldCellComponent.Distance"/>) and at least <see cref="GameConfig.SpawnMinDistance"/>
    /// cells (Euclidean) from the citadel center and, on city maps, <see cref="GameConfig.SpawnDistrictMargin"/>
    /// cells from the fortified district's rectangle (half extents <c>protectHalf</c>). <see cref="SpawnRule.Edge"/> additionally requires
    /// the cell to lie in the outer <see cref="GameConfig.SpawnEdgeDepth"/> cells of the window.
    /// The rule applies to the chosen cell only; <see cref="CollectSpawnCells"/> may spread into the
    /// forbidden ring.
    /// </summary>
    public static class SpawnRules
    {
        public static bool IsAllowed(int2 cell, int width, int height, int2 citadelCell, in GameConfig cfg,
            NativeArray<FlowFieldCellComponent> flow, int2 protectHalf = default, int4 second = default)
        {
            if (cell.x < 0 || cell.y < 0 || cell.x >= width || cell.y >= height) return false;
            int idx = cell.y * width + cell.x;
            if (idx >= flow.Length) return false;
            var c = flow[idx];
            if (c.IsWalkable == 0 || c.Distance >= float.MaxValue) return false;

            float2 d = new float2(cell - citadelCell);
            float min = math.max(0, cfg.SpawnMinDistance);
            if (math.lengthsq(d) < min * min) return false;

            // city maps: also keep a margin from the edge of the fortified district (a square district's
            // corners reach far past the center distance)
            float margin = math.max(0, cfg.SpawnDistrictMargin);
            if (protectHalf.x > 0 || protectHalf.y > 0)
            {
                float2 outside = math.max(math.abs(d) - new float2(protectHalf), 0f);
                if (math.lengthsq(outside) < margin * margin) return false;
            }
            // a second district (wave 5+) is protected the same way
            if (second.z > 0 || second.w > 0)
            {
                float2 d2 = new float2(cell - second.xy);
                if (math.lengthsq(d2) < min * min) return false;
                float2 outside = math.max(math.abs(d2) - new float2(second.zw), 0f);
                if (math.lengthsq(outside) < margin * margin) return false;
            }

            if (cfg.SpawnRule == SpawnRule.Edge)
            {
                int edge = math.min(math.min(cell.x, cell.y), math.min(width - 1 - cell.x, height - 1 - cell.y));
                if (edge >= math.max(1, cfg.SpawnEdgeDepth)) return false;
            }
            return true;
        }

        /// <summary>The allowed cell farthest from the citadel (first in row order on ties), or int2(-1).</summary>
        public static int2 DefaultPoint(int width, int height, int2 citadelCell, in GameConfig cfg,
            NativeArray<FlowFieldCellComponent> flow, int2 protectHalf = default, int4 second = default)
        {
            int2 best = new int2(-1);
            long bestSq = -1;
            for (int z = 0; z < height; z++)
            for (int x = 0; x < width; x++)
            {
                var cell = new int2(x, z);
                int2 d = cell - citadelCell;
                long sq = (long)d.x * d.x + (long)d.y * d.y;
                if (sq <= bestSq) continue;
                if (!IsAllowed(cell, width, height, citadelCell, cfg, flow, protectHalf, second)) continue;
                bestSq = sq;
                best = cell;
            }
            return best;
        }

        /// <summary>
        /// 4-neighbour BFS from <paramref name="start"/> over walkable, reachable cells; appends up to
        /// <paramref name="cellCount"/> cell indices (nearest first) to <paramref name="result"/>.
        /// Nothing is added when the start itself is not walkable / reachable.
        /// </summary>
        public static void CollectSpawnCells(int2 start, int cellCount, int width, int height,
            NativeArray<FlowFieldCellComponent> flow, NativeList<int> result)
        {
            if (cellCount <= 0 || !Usable(start, width, height, flow)) return;

            var visited = new NativeArray<byte>(width * height, Allocator.Temp);
            var queue = new NativeList<int>(math.min(cellCount * 4, width * height), Allocator.Temp);
            int startIdx = start.y * width + start.x;
            visited[startIdx] = 1;
            queue.Add(startIdx);

            int head = 0;
            int added = 0;
            while (head < queue.Length && added < cellCount)
            {
                int idx = queue[head++];
                result.Add(idx);
                added++;

                int x = idx % width;
                int z = idx / width;
                for (int n = 0; n < 4; n++)
                {
                    int2 next = n switch
                    {
                        0 => new int2(x + 1, z),
                        1 => new int2(x - 1, z),
                        2 => new int2(x, z + 1),
                        _ => new int2(x, z - 1)
                    };
                    if (!Usable(next, width, height, flow)) continue;
                    int nIdx = next.y * width + next.x;
                    if (visited[nIdx] == 1) continue;
                    visited[nIdx] = 1;
                    queue.Add(nIdx);
                }
            }

            queue.Dispose();
            visited.Dispose();
        }

        /// <summary>Octant (0 = east, counter-clockwise, 8 total) of <paramref name="p"/> seen from <paramref name="center"/>.</summary>
        public static int Octant(float2 center, float2 p)
        {
            float2 d = p - center;
            if (math.lengthsq(d) < 1e-4f) return 0;
            int o = (int)math.round(math.atan2(d.y, d.x) / (math.PI / 4f));
            return ((o % 8) + 8) % 8;
        }

        private static bool Usable(int2 cell, int width, int height, NativeArray<FlowFieldCellComponent> flow)
        {
            if (cell.x < 0 || cell.y < 0 || cell.x >= width || cell.y >= height) return false;
            int idx = cell.y * width + cell.x;
            if (idx >= flow.Length) return false;
            var c = flow[idx];
            return c.IsWalkable == 1 && c.Distance < float.MaxValue;
        }
    }
}
