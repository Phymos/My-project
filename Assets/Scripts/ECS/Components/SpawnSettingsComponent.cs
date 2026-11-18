using Unity.Entities;
using Unity.Mathematics;

namespace HordeSimulator.ECS
{
    public struct SpawnSettingsComponent : IComponentData
    {
        public int UnitCount;
        public float3 SpawnAreaMin;
        public float3 SpawnAreaMax;
        public Entity UnitPrefab;
        public byte HasSpawned;
    }
}
