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
    }
}
