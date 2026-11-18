using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace HordeSimulator.ECS
{
    /// <summary>
    /// Spawns units once at game start based on SpawnSettingsComponent.
    /// Distributes units randomly within the defined spawn area.
    /// </summary>
    [BurstCompile]
    public partial struct UnitSpawnSystem : ISystem
    {
        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<SpawnSettingsComponent>();
        }

        // Cannot BurstCompile OnUpdate because EntityManager.Instantiate
        // with managed structural changes is not Burst-compatible.
        public void OnUpdate(ref SystemState state)
        {
            var spawnSettings = SystemAPI.GetSingleton<SpawnSettingsComponent>();

            if (spawnSettings.HasSpawned == 1)
            {
                state.Enabled = false;
                return;
            }

            if (spawnSettings.UnitPrefab == Entity.Null)
                return;

            var ecb = new EntityCommandBuffer(Allocator.Temp);
            var random = new Random((uint)System.DateTime.Now.Ticks);

            for (int i = 0; i < spawnSettings.UnitCount; i++)
            {
                var entity = ecb.Instantiate(spawnSettings.UnitPrefab);

                float3 pos = new float3(
                    random.NextFloat(spawnSettings.SpawnAreaMin.x, spawnSettings.SpawnAreaMax.x),
                    0f,
                    random.NextFloat(spawnSettings.SpawnAreaMin.z, spawnSettings.SpawnAreaMax.z)
                );

                ecb.SetComponent(entity, LocalTransform.FromPosition(pos));
                ecb.SetComponent(entity, new UnitComponent
                {
                    Speed = random.NextFloat(2f, 4f),
                    IsAlive = 1
                });
            }

            ecb.Playback(state.EntityManager);
            ecb.Dispose();

            // Mark as spawned
            var settingsEntity = SystemAPI.GetSingletonEntity<SpawnSettingsComponent>();
            state.EntityManager.SetComponentData(settingsEntity, new SpawnSettingsComponent
            {
                UnitCount = spawnSettings.UnitCount,
                SpawnAreaMin = spawnSettings.SpawnAreaMin,
                SpawnAreaMax = spawnSettings.SpawnAreaMax,
                UnitPrefab = spawnSettings.UnitPrefab,
                HasSpawned = 1
            });

            state.Enabled = false;
        }
    }
}
