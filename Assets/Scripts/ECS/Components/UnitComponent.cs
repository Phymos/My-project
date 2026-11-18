using Unity.Entities;

namespace HordeSimulator.ECS
{
    public struct UnitComponent : IComponentData
    {
        public float Speed;
        public byte IsAlive;
    }
}
