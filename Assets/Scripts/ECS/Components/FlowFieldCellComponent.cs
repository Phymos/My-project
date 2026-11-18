using Unity.Entities;
using Unity.Mathematics;

namespace HordeSimulator.ECS
{
    [InternalBufferCapacity(0)]
    public struct FlowFieldCellComponent : IBufferElementData
    {
        public float2 Direction;
        public byte IsWalkable;
    }
}
