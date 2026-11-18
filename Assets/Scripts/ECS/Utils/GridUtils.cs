using System.Runtime.CompilerServices;
using Unity.Mathematics;

namespace HordeSimulator.ECS
{
    /// <summary>
    /// Pure static utility functions for grid coordinate conversions.
    /// All methods are aggressively inlined for Burst compatibility.
    /// </summary>
    public static class GridUtils
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int2 WorldToGrid(float3 worldPos, float3 gridOrigin, float cellSize)
        {
            float3 local = worldPos - gridOrigin;
            return new int2(
                (int)math.floor(local.x / cellSize),
                (int)math.floor(local.z / cellSize)
            );
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float3 GridToWorld(int2 gridPos, float3 gridOrigin, float cellSize)
        {
            return new float3(
                gridOrigin.x + (gridPos.x + 0.5f) * cellSize,
                gridOrigin.y,
                gridOrigin.z + (gridPos.y + 0.5f) * cellSize
            );
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int GridIndex(int2 gridPos, int gridWidth)
        {
            return gridPos.y * gridWidth + gridPos.x;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int2 GridPos(int index, int gridWidth)
        {
            return new int2(index % gridWidth, index / gridWidth);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool IsInBounds(int2 gridPos, int gridWidth, int gridHeight)
        {
            return gridPos.x >= 0 && gridPos.x < gridWidth &&
                   gridPos.y >= 0 && gridPos.y < gridHeight;
        }
    }
}
