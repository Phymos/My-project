using Unity.Entities;
using Unity.Mathematics;

namespace HordeSimulator.ECS
{
    public struct GridSettingsComponent : IComponentData
    {
        public int GridWidth;
        public int GridHeight;
        public float CellSize;
        public float3 GridOrigin;
        public int2 TargetCell;
        /// <summary>Half extents (cells) of the protected area around <see cref="TargetCell"/> (city district); 0 = a point.</summary>
        public int2 ProtectHalf;
    }
}
