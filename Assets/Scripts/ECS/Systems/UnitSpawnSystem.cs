using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace HordeSimulator.ECS
{
    /// <summary>
    /// Spawns / clears the horde on request from <see cref="GameFlowSystem"/>.
    /// The horde stands in its staging area (chosen corridor) during Preparation and
    /// starts flowing when the battle begins.
    /// </summary>
    [BurstCompile]
    [UpdateInGroup(typeof(HordeSimulationGroup))]
    [UpdateAfter(typeof(FlowFieldSystem))]
    public partial struct UnitSpawnSystem : ISystem
    {
        private EntityQuery _units;

        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<SpawnSettingsComponent>();
            state.RequireForUpdate<GameState>();
            state.RequireForUpdate<GameConfig>();
            state.RequireForUpdate<GridSettingsComponent>();
            _units = SystemAPI.QueryBuilder().WithAll<UnitComponent>().Build();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var game = SystemAPI.GetSingleton<GameState>();
            if (game.RequestClearUnits == 0 && game.RequestSpawn == 0) return;

            var em = state.EntityManager;
            var spawn = SystemAPI.GetSingleton<SpawnSettingsComponent>();
            var config = SystemAPI.GetSingleton<GameConfig>();
            var grid = SystemAPI.GetSingleton<GridSettingsComponent>();
            var upgrades = SystemAPI.HasSingleton<HordeUpgrades>() ? SystemAPI.GetSingleton<HordeUpgrades>() : HordeUpgrades.Default;
            var gameEntity = SystemAPI.GetSingletonEntity<GameState>();

            bool doSpawn = game.RequestSpawn == 1;
            int spawned = game.UnitsSpawned;

            // clearing always precedes spawning (respawn on corridor change)
            if (game.RequestClearUnits == 1 || doSpawn)
            {
                state.CompleteDependency();
                em.DestroyEntity(_units);
                spawned = 0;
            }

            if (doSpawn && spawn.UnitPrefab != Entity.Null && em.Exists(spawn.UnitPrefab))
            {
                EnsurePrefabComponents(em, spawn.UnitPrefab);

                int count = math.max(1, (spawn.UnitCount > 0 ? spawn.UnitCount : config.BaseUnitCount) + upgrades.ExtraUnits);
                var entities = em.Instantiate(spawn.UnitPrefab, count, Allocator.Temp);

                GetCorridorArea(game.Corridor, spawn, grid, out float2 min, out float2 max);
                var random = Random.CreateFromIndex((uint)(game.Wave * 7919 + game.Run * 104729 + (int)game.Corridor + 1));
                float hp = config.UnitBaseHealth * upgrades.HealthMul;

                for (int i = 0; i < entities.Length; i++)
                {
                    var e = entities[i];
                    float3 pos = new float3(random.NextFloat(min.x, max.x), 0.25f, random.NextFloat(min.y, max.y));
                    em.SetComponentData(e, LocalTransform.FromPositionRotationScale(pos, quaternion.identity, config.UnitScale));
                    em.SetComponentData(e, new UnitComponent
                    {
                        Speed = random.NextFloat(config.UnitMinSpeed, config.UnitMaxSpeed) * upgrades.SpeedMul,
                        IsAlive = 1
                    });
                    em.SetComponentData(e, new UnitHealth { Value = hp, Shield = 0f });
                    em.SetComponentData(e, new UnitModifiers { Seed = random.NextUInt() | 1u });
                    em.SetComponentData(e, new UnitState { Cell = 0, AttackCell = -1 });
                }

                spawned = entities.Length;
                entities.Dispose();
            }

            var gs = em.GetComponentData<GameState>(gameEntity);
            gs.RequestClearUnits = 0;
            gs.RequestSpawn = 0;
            gs.UnitsSpawned = spawned;
            gs.UnitsAlive = spawned;
            em.SetComponentData(gameEntity, gs);
        }

        private static void EnsurePrefabComponents(EntityManager em, Entity prefab)
        {
            if (!em.HasComponent<UnitHealth>(prefab)) em.AddComponent<UnitHealth>(prefab);
            if (!em.HasComponent<UnitModifiers>(prefab)) em.AddComponent<UnitModifiers>(prefab);
            if (!em.HasComponent<UnitState>(prefab)) em.AddComponent<UnitState>(prefab);
        }

        public static void GetCorridorArea(SpawnCorridor corridor, in SpawnSettingsComponent spawn,
            in GridSettingsComponent grid, out float2 min, out float2 max)
        {
            float w = grid.GridWidth * grid.CellSize;
            float zMin = math.max(1f, spawn.SpawnAreaMin.z);
            float zMax = math.max(zMin + 4f, spawn.SpawnAreaMax.z);
            switch (corridor)
            {
                case SpawnCorridor.Left:
                    min = new float2(w * 0.02f, zMin); max = new float2(w * 0.35f, zMax + 6f); break;
                case SpawnCorridor.Right:
                    min = new float2(w * 0.65f, zMin); max = new float2(w * 0.98f, zMax + 6f); break;
                case SpawnCorridor.Spread:
                    min = new float2(w * 0.03f, zMin); max = new float2(w * 0.97f, zMax); break;
                default:
                    min = new float2(spawn.SpawnAreaMin.x, zMin); max = new float2(spawn.SpawnAreaMax.x, zMax); break;
            }
        }
    }
}
