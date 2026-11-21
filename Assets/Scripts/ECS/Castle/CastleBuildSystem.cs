using HordeSimulator.Map;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace HordeSimulator.ECS
{
    /// <summary>
    /// (Re)builds the castle when GameState.RequestCastleBuild is set (start of every wave).
    /// Writes segments, towers and commander charges, stamps the grid and dirties the flow field.
    /// On a city map the layout is moved by <see cref="MapState.CastleOffset"/>, the window's cell types
    /// are copied from <see cref="MapData"/> into <see cref="BattlefieldData.Terrain"/> and the castle
    /// plaza (footprint + <see cref="MapSuitability.PlazaMargin"/>) is cleared to Ground.
    /// </summary>
    [UpdateInGroup(typeof(HordeSimulationGroup))]
    [UpdateAfter(typeof(GameFlowSystem))]
    [UpdateAfter(typeof(MapBuildSystem))]
    public partial struct CastleBuildSystem : ISystem
    {
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<GameState>();
            state.RequireForUpdate<CastleState>();
            state.RequireForUpdate<BattlefieldData>();
            state.RequireForUpdate<GameConfig>();
            state.RequireForUpdate<GridSettingsComponent>();
            state.RequireForUpdate<FlowFieldTagComponent>();
        }

        public void OnUpdate(ref SystemState state)
        {
            {
                var gs = SystemAPI.GetSingleton<GameState>();
                if (gs.RequestRefit == 1 && gs.RequestCastleBuild == 0)
                {
                    Refit(ref state, math.max(1, gs.Wave));
                    return;
                }
            }
            var game = SystemAPI.GetSingletonRW<GameState>();
            if (game.ValueRO.RequestCastleBuild == 0) return;

            var config = SystemAPI.GetSingleton<GameConfig>();
            var grid = SystemAPI.GetSingleton<GridSettingsComponent>();
            var battlefield = SystemAPI.GetSingletonRW<BattlefieldData>();
            state.CompleteDependency(); // arrays are read on the main thread
            var castleEntity = SystemAPI.GetSingletonEntity<CastleTag>();
            var castle = SystemAPI.GetComponentRW<CastleState>(castleEntity);
            var memory = SystemAPI.GetComponentRW<CastleMemory>(castleEntity);

            bool newRun = game.ValueRO.NewRun == 1;
            if (newRun)
            {
                memory.ValueRW.BreachesBySide = int4.zero;
                memory.ValueRW.SpawnDirs0 = int4.zero;
                memory.ValueRW.SpawnDirs1 = int4.zero;
                game.ValueRW.NewRun = 0;
            }

            var segments = SystemAPI.GetBuffer<WallSegment>(castleEntity);
            var towers = SystemAPI.GetBuffer<TowerElement>(castleEntity);
            var segmentCells = SystemAPI.GetBuffer<SegmentCell>(castleEntity);
            segmentCells.Clear();

            var ctx = new CastleLayout.Context
            {
                Config = config,
                Wave = math.max(1, game.ValueRO.Wave),
                Breaches = memory.ValueRO.BreachesBySide
            };
            var mapState = SystemAPI.HasSingleton<MapState>() ? SystemAPI.GetSingleton<MapState>() : default;
            MapData map = SystemAPI.TryGetSingleton(out MapData found) ? found : default;
            var data = battlefield.ValueRW;
            bool cityDefense = MapBuildSystem.HasCity(map) && mapState.HasCity == 1 &&
                               map.BuildingIds.IsCreated && map.BuildingIds.Length == map.Size * map.Size;
            FillTerrain(data.Terrain, grid.GridWidth, grid.GridHeight, map, mapState, clearPlaza: !cityDefense);

            int citadel = -1;
            CityDefensePlanner.LastPlan = null;
            if (cityDefense)
            {
                if (newRun || map.RunsOnMap == 0)
                {
                    map.RunsOnMap++;
                    SystemAPI.SetSingleton(map);
                }
                int seed = CityDefensePlanner.RunSeed(map.Seed, map.RunsOnMap);
                var plan = PlanCity(data.Terrain, grid.GridWidth, grid.GridHeight, map, mapState, ctx.Wave, config, memory.ValueRO, seed);
                if (!plan.IsEmpty)
                {
                    citadel = CityDefensePlanner.Apply(plan, config, ctx.Wave, grid.GridWidth, segments, segmentCells, towers);
                    CityDefensePlanner.LastPlan = plan;
                    // spawn rules and the fallback flow target use the fortified district's center
                    var g = grid;
                    g.TargetCell = (int2)plan.District.Center;
                    g.ProtectHalf = new int2(plan.District.Width / 2, plan.District.Height / 2);
                    g.SecondProtect = int4.zero;
                    if (plan.Districts.Count > 1)
                    {
                        var s2 = plan.Districts[1];
                        g.SecondProtect = new int4((int2)s2.Center, s2.Width / 2, s2.Height / 2);
                    }
                    SystemAPI.SetSingleton(g);
                    grid = g;
                }
            }
            if (citadel < 0)
            {
                if (grid.ProtectHalf.x != 0 || grid.ProtectHalf.y != 0 || math.any(grid.SecondProtect != int4.zero))
                {
                    var g = grid;
                    g.ProtectHalf = int2.zero;
                    g.SecondProtect = int4.zero;
                    SystemAPI.SetSingleton(g);
                    grid = g;
                }
                CastleLayout.Build(ctx, segments, towers, out citadel);
                CastleLayout.Translate(segments, towers, mapState.CastleOffset);
                if (cityDefense) FillTerrain(data.Terrain, grid.GridWidth, grid.GridHeight, map, mapState, clearPlaza: true);
            }
            CastleLayout.FillDefenseCharges(ctx.Wave, SystemAPI.GetBuffer<DefenseCharge>(castleEntity),
                CastleLayout.HasSafeZone(SystemAPI.GetBuffer<WallSegment>(castleEntity)),
                DefenderUnits.CountWater(data.Terrain) >= DefenderUnits.MinWaterCells, config.ArmyRound);

            SystemAPI.GetBuffer<DamageZone>(castleEntity).Clear();
            SystemAPI.GetBuffer<PendingStrike>(castleEntity).Clear();
            SystemAPI.GetBuffer<DefenderElement>(castleEntity).Clear();

            // corpses from the previous siege are cleared away
            for (int i = 0; i < data.Corpses.Length; i++) data.Corpses[i] = 0;

            var ffEntity = SystemAPI.GetSingletonEntity<FlowFieldTagComponent>();
            var flow = SystemAPI.GetBuffer<FlowFieldCellComponent>(ffEntity);
            FlowFieldSystem.EnsureSized(flow, grid.GridWidth * grid.GridHeight);
            CastleLayout.StampGrid(segments, data.CellSegment, data.Terrain, flow, grid.GridWidth, grid.GridHeight, config,
                segmentCells);

            castle.ValueRW.CitadelSegment = citadel;
            castle.ValueRW.LayoutVersion++;
            castle.ValueRW.SegmentsDestroyed = 0;
            castle.ValueRW.CostsDirty = 0;
            castle.ValueRW.FlowRefreshTimer = 0f;
            castle.ValueRW.ThinkTimer = 0f;
            castle.ValueRW.LastActionTime = -100f;
            castle.ValueRW.HottestSegment = -1;

            game.ValueRW.CitadelDestroyed = 0;
            game.ValueRW.RequestCastleBuild = 0;

            // structural change last: it invalidates the RefRW / buffer handles above
            if (!state.EntityManager.HasComponent<FlowFieldDirtyTag>(ffEntity))
                state.EntityManager.AddComponent<FlowFieldDirtyTag>(ffEntity);
        }

        /// <summary>
        /// City siege, between rounds (İş 4): no new plan, the damaged city stays. Standing structures get
        /// <see cref="GameConfig.RoundRepair"/> of their missing health back, fallen barricades are rebuilt at that
        /// fraction (the streets are closed again), fallen shelters / garrisons stay rubble. Commander charges
        /// refill, corpses are cleared, and civilians still outside take shelter during the lull.
        /// </summary>
        private void Refit(ref SystemState state, int wave)
        {
            var config = SystemAPI.GetSingleton<GameConfig>();
            var grid = SystemAPI.GetSingleton<GridSettingsComponent>();
            state.EntityManager.CompleteAllTrackedJobs();
            var battlefield = SystemAPI.GetSingletonRW<BattlefieldData>();
            state.CompleteDependency();
            var data = battlefield.ValueRW;
            var castleEntity = SystemAPI.GetSingletonEntity<CastleTag>();
            var castle = SystemAPI.GetComponentRW<CastleState>(castleEntity);
            var segments = SystemAPI.GetBuffer<WallSegment>(castleEntity);
            var segmentCells = SystemAPI.GetBuffer<SegmentCell>(castleEntity);

            float k = math.saturate(config.RoundRepair);
            for (int s = 0; s < segments.Length; s++)
            {
                var seg = segments[s];
                seg.AcidDps = 0f;
                seg.AcidTime = 0f;
                seg.RepairTime = 0f;
                seg.AttackersNow = 0;
                seg.Pressure = 0f;
                seg.HitFlash = 0f;
                seg.IsRamp = 0; // corpses are cleared below
                if (seg.Destroyed == 0) seg.Health += (seg.MaxHealth - seg.Health) * k;
                else if (seg.Kind == SegmentKind.Barricade)
                {
                    seg.Destroyed = 0;
                    seg.Health = seg.MaxHealth * k;
                }
                segments[s] = seg;
            }

            // the AI fills the holes with this round's budget (never re-plans: the damage stays)
            var plan = CityDefensePlanner.LastPlan;
            MapData map = SystemAPI.TryGetSingleton(out MapData foundMap) ? foundMap : default;
            var mapState = SystemAPI.HasSingleton<MapState>() ? SystemAPI.GetSingleton<MapState>() : default;
            if (plan != null && plan.Structures.Count == segments.Length && MapBuildSystem.HasCity(map) &&
                map.BuildingIds.IsCreated && map.BuildingIds.Length == map.Size * map.Size)
            {
                var fallen = new bool[segments.Length];
                for (int s = 0; s < segments.Length; s++) fallen[s] = segments[s].Destroyed != 0;
                WindowArrays(data.Terrain, grid.GridWidth, grid.GridHeight, map, mapState, out var t, out var ids, out var heights);
                int from = CityDefensePlanner.Reinforce(plan, t, ids, heights, grid.GridWidth, grid.GridHeight, wave, config, fallen);
                if (plan.Structures.Count > from)
                    CityDefensePlanner.Append(plan, from, config, wave, segments, segmentCells,
                        SystemAPI.GetBuffer<TowerElement>(castleEntity));
                if (plan.Districts.Count > 1)
                {
                    var g = grid;
                    var s2 = plan.Districts[1];
                    g.SecondProtect = new int4((int2)s2.Center, s2.Width / 2, s2.Height / 2);
                    SystemAPI.SetSingleton(g);
                    grid = g;
                }
            }

            CastleLayout.FillDefenseCharges(wave, SystemAPI.GetBuffer<DefenseCharge>(castleEntity),
                CastleLayout.HasSafeZone(SystemAPI.GetBuffer<WallSegment>(castleEntity)),
                DefenderUnits.CountWater(data.Terrain) >= DefenderUnits.MinWaterCells, config.ArmyRound);
            SystemAPI.GetBuffer<DamageZone>(castleEntity).Clear();
            SystemAPI.GetBuffer<PendingStrike>(castleEntity).Clear();
            SystemAPI.GetBuffer<DefenderElement>(castleEntity).Clear();
            for (int i = 0; i < data.Corpses.Length; i++) data.Corpses[i] = 0;

            var ffEntity = SystemAPI.GetSingletonEntity<FlowFieldTagComponent>();
            var flow = SystemAPI.GetBuffer<FlowFieldCellComponent>(ffEntity);
            FlowFieldSystem.EnsureSized(flow, grid.GridWidth * grid.GridHeight);
            CastleLayout.StampGrid(segments, data.CellSegment, data.Terrain, flow, grid.GridWidth, grid.GridHeight, config,
                segmentCells);

            // the army (İş 4d): squads posted at every shelter and barricade from the round after ArmyRound
            if (wave > config.ArmyRound && CastleLayout.HasSafeZone(segments))
            {
                var units = SystemAPI.GetBuffer<DefenderElement>(castleEntity);
                int n = DefenderUnits.SpawnArmy(segments.AsNativeArray(), data.Terrain, data.CellSegment,
                    grid.GridWidth, grid.GridHeight, units);
                if (wave == config.ArmyRound + 1 && n > 0 && SystemAPI.HasSingleton<FxEvent>())
                    SystemAPI.GetSingletonBuffer<FxEvent>().Add(new FxEvent { Type = FxType.ArmyArrived, Radius = n });
            }

            castle.ValueRW.LayoutVersion++;
            castle.ValueRW.SegmentsDestroyed = 0;
            castle.ValueRW.CostsDirty = 0;
            castle.ValueRW.FlowRefreshTimer = 0f;
            castle.ValueRW.ThinkTimer = 0f;
            castle.ValueRW.LastActionTime = -100f;
            castle.ValueRW.HottestSegment = -1;

            // civilians still outside reach the nearest standing shelter during the lull
            var civQuery = SystemAPI.QueryBuilder().WithAll<CivilianTag, Unity.Transforms.LocalTransform>().Build();
            var civs = civQuery.ToComponentDataArray<Unity.Transforms.LocalTransform>(Allocator.Temp);
            int sheltered = 0;
            if (civs.Length > 0)
            {
                for (int c = 0; c < civs.Length; c++)
                {
                    float2 p = civs[c].Position.xz - grid.GridOrigin.xz;
                    int best = -1;
                    float bestD = float.MaxValue;
                    for (int s = 0; s < segments.Length; s++)
                    {
                        var seg = segments[s];
                        if (seg.Kind != SegmentKind.SafeZone || seg.Destroyed != 0) continue;
                        float d = math.distancesq(seg.Center, p);
                        if (d < bestD) { bestD = d; best = s; }
                    }
                    if (best < 0) break;
                    var b = segments[best];
                    b.Occupants++;
                    segments[best] = b;
                    sheltered++;
                }
            }
            civs.Dispose();

            var game = SystemAPI.GetSingletonRW<GameState>();
            game.ValueRW.CitadelDestroyed = 0;
            game.ValueRW.RequestRefit = 0;
            game.ValueRW.CiviliansSheltered += sheltered;

            // structural changes last
            if (sheltered > 0) state.EntityManager.DestroyEntity(civQuery);
            if (!state.EntityManager.HasComponent<FlowFieldDirtyTag>(ffEntity))
                state.EntityManager.AddComponent<FlowFieldDirtyTag>(ffEntity);
        }

        /// <summary>Managed copies of the window's cell types, building ids (-1 none) and the building heights.</summary>
        private static void WindowArrays(NativeArray<byte> terrain, int width, int height, in MapData map, in MapState mapState,
            out byte[] t, out int[] ids, out float[] heights)
        {
            int n = width * height;
            t = new byte[n];
            ids = new int[n];
            for (int z = 0; z < height; z++)
            for (int x = 0; x < width; x++)
            {
                int i = z * width + x;
                t[i] = terrain[i];
                int mx = x + mapState.WindowMin.x, mz = z + mapState.WindowMin.y;
                ids[i] = mx >= 0 && mz >= 0 && mx < map.Size && mz < map.Size ? map.BuildingIds[mz * map.Size + mx] : -1;
            }
            heights = map.BuildingHeights.IsCreated ? map.BuildingHeights.ToArray() : null;
        }

        /// <summary>Copies the window's terrain / building ids and runs the city defense AI.</summary>
        private static DefensePlan PlanCity(NativeArray<byte> terrain, int width, int height, in MapData map,
            in MapState mapState, int wave, in GameConfig config, in CastleMemory memory, int seed)
        {
            WindowArrays(terrain, width, height, map, mapState, out var t, out var ids, out var heights);
            var dirs = new int[8];
            for (int d = 0; d < 8; d++) dirs[d] = memory.SpawnDir(d);
            return CityDefensePlanner.Plan(t, ids, heights, width, height, wave, config, dirs, seed);
        }

        /// <summary>Window cell types from the full map, castle plaza cleared to Ground. All Ground without a city.</summary>
        private static void FillTerrain(NativeArray<byte> terrain, int width, int height, in MapData map, in MapState mapState,
            bool clearPlaza)
        {
            if (!terrain.IsCreated || terrain.Length != width * height) return;

            if (!MapBuildSystem.HasCity(map) || mapState.HasCity == 0)
            {
                for (int i = 0; i < terrain.Length; i++) terrain[i] = (byte)CellType.Ground;
                return;
            }

            int2 min = mapState.WindowMin;
            for (int z = 0; z < height; z++)
            for (int x = 0; x < width; x++)
            {
                int mx = x + min.x, mz = z + min.y;
                bool inside = mx >= 0 && mz >= 0 && mx < map.Size && mz < map.Size;
                terrain[z * width + x] = inside ? map.Cells[mz * map.Size + mx] : (byte)CellType.Water;
            }

            if (!clearPlaza) return;

            // castle plaza: footprint + margin around the (moved) citadel center
            var rel = CastleLayout.FootprintRelative;
            int2 center = CastleLayout.CitadelCenter + mapState.CastleOffset;
            int m = MapSuitability.PlazaMargin;
            int x0 = math.max(0, center.x + rel.xMin - m), x1 = math.min(width, center.x + rel.xMax + m);
            int z0 = math.max(0, center.y + rel.yMin - m), z1 = math.min(height, center.y + rel.yMax + m);
            for (int z = z0; z < z1; z++)
            for (int x = x0; x < x1; x++)
                terrain[z * width + x] = (byte)CellType.Ground;
        }
    }
}
