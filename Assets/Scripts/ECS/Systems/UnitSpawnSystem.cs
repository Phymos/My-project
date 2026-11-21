using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace HordeSimulator.ECS
{
    /// <summary>
    /// Spawns / clears the horde on request from <see cref="GameFlowSystem"/>.
    /// The horde stands around its spawn point (chosen by the player, see SpawnRules) during Preparation and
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
            bool canSpawn = doSpawn && spawn.UnitPrefab != Entity.Null && em.Exists(spawn.UnitPrefab);

            // pick the cells first (reads the flow field); structural changes come after
            int baseCount = spawn.UnitCount > 0 ? spawn.UnitCount : config.BaseUnitCount;
            // city siege: the horde grows round by round like the defense does (İş 4e balance)
            bool siege = grid.ProtectHalf.x > 0 || grid.ProtectHalf.y > 0;
            if (siege) baseCount = (int)(baseCount * (1f + math.max(0f, config.HordeGrowthPerRound) * math.max(0, game.Wave - 1)));
            int count = math.max(1, baseCount + upgrades.ExtraUnits
                                    + math.max(0, game.CarriedUnits)); // city siege: last round's survivors
            var cells = new NativeList<int>(Allocator.Temp);
            int2 startCell = int2.zero;
            bool usedChosen = false, usedPaint = false;
            if (canSpawn) startCell = CollectCells(ref state, game, config, grid, count, cells, out usedChosen, out usedPaint);

            // clearing always precedes spawning (respawn on spawn point change)
            if (game.RequestClearUnits == 1 || doSpawn)
            {
                state.CompleteDependency();
                em.DestroyEntity(_units);
                spawned = 0;
            }

            if (canSpawn)
            {
                EnsurePrefabComponents(em, spawn.UnitPrefab);
                var entities = em.Instantiate(spawn.UnitPrefab, count, Allocator.Temp);

                var random = Random.CreateFromIndex((uint)(game.Wave * 7919 + game.Run * 104729 +
                                                           startCell.x * 31 + startCell.y * 1031 + 1));
                float hp = config.UnitBaseHealth * upgrades.HealthMul;
                float cellSize = grid.CellSize > 0f ? grid.CellSize : 1f;
                int width = math.max(1, grid.GridWidth);

                for (int i = 0; i < entities.Length; i++)
                {
                    var e = entities[i];
                    float3 pos;
                    if (cells.Length > 0)
                    {
                        // round robin: every cell holds at most UnitsPerSpawnCell units (unless the area is too small)
                        int2 c = GridUtils.GridPos(cells[i % cells.Length], width);
                        pos = grid.GridOrigin + new float3(
                            (c.x + random.NextFloat(0.1f, 0.9f)) * cellSize, 0f,
                            (c.y + random.NextFloat(0.1f, 0.9f)) * cellSize);
                    }
                    else
                    {
                        // no reachable cell at all (degenerate map): old staging rectangle
                        pos = new float3(random.NextFloat(spawn.SpawnAreaMin.x, spawn.SpawnAreaMax.x), 0f,
                            random.NextFloat(spawn.SpawnAreaMin.z, spawn.SpawnAreaMax.z));
                    }
                    pos.y = 0.25f;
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
            if (canSpawn)
            {
                // keep the state honest: SpawnPoint is where the horde actually stands, SpawnChosen only
                // stays 1 if the player's point was really used (it may have become unusable since)
                gs.SpawnChosen = (byte)(usedChosen ? 1 : 0);
                gs.SpawnPainted = (byte)(usedPaint ? 1 : 0);
                if (usedPaint)
                {
                    // the beacon / HUD point is the painted area's centroid
                    float2 sum = float2.zero;
                    for (int i = 0; i < cells.Length; i++) sum += new float2(GridUtils.GridPos(cells[i], math.max(1, grid.GridWidth)));
                    float cs = grid.CellSize > 0f ? grid.CellSize : 1f;
                    gs.SpawnPoint = grid.GridOrigin.xz + (sum / cells.Length + 0.5f) * cs;
                }
                else if (!usedChosen)
                {
                    float cellSize = grid.CellSize > 0f ? grid.CellSize : 1f;
                    gs.SpawnPoint = cells.Length > 0
                        ? grid.GridOrigin.xz + (new float2(startCell) + 0.5f) * cellSize
                        : (spawn.SpawnAreaMin.xz + spawn.SpawnAreaMax.xz) * 0.5f;
                }
            }
            em.SetComponentData(gameEntity, gs);
            cells.Dispose();
        }

        private static void EnsurePrefabComponents(EntityManager em, Entity prefab)
        {
            if (!em.HasComponent<UnitHealth>(prefab)) em.AddComponent<UnitHealth>(prefab);
            if (!em.HasComponent<UnitModifiers>(prefab)) em.AddComponent<UnitModifiers>(prefab);
            if (!em.HasComponent<UnitState>(prefab)) em.AddComponent<UnitState>(prefab);
        }

        /// <summary>
        /// Cells the horde stands on: BFS from the chosen spawn point (or <see cref="SpawnRules.DefaultPoint"/>)
        /// over walkable, reachable cells, ceil(count / UnitsPerSpawnCell) of them. Runs after the flow
        /// field, so Distance is valid. Returns the start cell; <paramref name="usedChosen"/> tells whether
        /// it is the player's point (false when that point yields no cell any more: default fallback).
        /// </summary>
        private int2 CollectCells(ref SystemState state, in GameState game, in GameConfig config,
            in GridSettingsComponent grid, int count, NativeList<int> cells, out bool usedChosen, out bool usedPaint)
        {
            usedChosen = false;
            usedPaint = false;
            if (!SystemAPI.HasSingleton<FlowFieldTagComponent>()) return int2.zero;
            var buffer = SystemAPI.GetBuffer<FlowFieldCellComponent>(SystemAPI.GetSingletonEntity<FlowFieldTagComponent>());
            int width = grid.GridWidth, height = grid.GridHeight;
            if (buffer.Length != width * height) return int2.zero;
            var flow = buffer.AsNativeArray();

            int perCell = math.max(1, config.UnitsPerSpawnCell);
            int cellCount = (count + perCell - 1) / perCell;

            // brush-painted area: every painted cell that is still walkable and reachable
            if (game.SpawnPainted == 1)
            {
                var paint = SystemAPI.GetBuffer<SpawnPaintCell>(SystemAPI.GetSingletonEntity<GameState>());
                for (int i = 0; i < paint.Length; i++)
                {
                    int idx = paint[i].Index;
                    if (idx < 0 || idx >= flow.Length) continue;
                    var c = flow[idx];
                    if (c.IsWalkable == 1 && c.Distance < float.MaxValue) cells.Add(idx);
                }
                if (cells.Length > 0)
                {
                    usedPaint = true;
                    return GridUtils.GridPos(cells[0], width);
                }
            }
            if (game.SpawnChosen == 1)
            {
                int2 chosen = GridUtils.WorldToGrid(new float3(game.SpawnPoint.x, 0f, game.SpawnPoint.y), grid.GridOrigin,
                    grid.CellSize > 0f ? grid.CellSize : 1f);
                SpawnRules.CollectSpawnCells(chosen, cellCount, width, height, flow, cells);
                if (cells.Length > 0)
                {
                    usedChosen = true;
                    return chosen;
                }
            }

            int2 start = SpawnRules.DefaultPoint(width, height, grid.TargetCell, config, flow, grid.ProtectHalf, grid.SecondProtect);
            if (start.x < 0)
            {
                // nothing satisfies the rule (tiny grid): farthest reachable cell regardless of distance / edge
                var relaxed = config;
                relaxed.SpawnMinDistance = 0;
                relaxed.SpawnDistrictMargin = 0;
                relaxed.SpawnRule = SpawnRule.FreePoint;
                start = SpawnRules.DefaultPoint(width, height, grid.TargetCell, relaxed, flow, grid.ProtectHalf, grid.SecondProtect);
            }
            if (start.x < 0) return int2.zero;

            SpawnRules.CollectSpawnCells(start, cellCount, width, height, flow, cells);
            return start;
        }
    }
}
