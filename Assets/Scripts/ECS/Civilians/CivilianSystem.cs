using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace HordeSimulator.ECS
{
    /// <summary>
    /// Civilians during the siege (Docs/specs/2026-11-20-vatandaslar-tasarim.md):
    ///  * escape field: cost to the nearest standing shelter's door; barricades are passable for them
    ///    (the defense lets its people in), buildings are not. Rebuilt when the castle is rebuilt or a shelter falls;
    ///  * after a short reaction delay each civilian runs down the field; reaching a door = hiding inside
    ///    (<see cref="WallSegment.Occupants"/>);
    ///  * horde units in the same cell catch them: p = 1 − e^(−rate·units·dt) → biomass, and (share
    ///    <see cref="GameConfig.CivilianRecruitShare"/>) the caught civilian rises as a new horde unit on the spot;
    ///  * a shelter that falls releases its occupants around it; they run to another shelter;
    ///  * when no shelter stands any more the field leads to the window edge instead: civilians who reach it
    ///    escape (<see cref="GameState.CiviliansEscaped"/>, no biomass), so the horde has to cut them off.
    /// About 2000 civilians: a Burst-compiled main-thread loop is enough.
    /// </summary>
    [BurstCompile]
    [UpdateInGroup(typeof(HordeSimulationGroup))]
    [UpdateAfter(typeof(UnitMovementSystem))]
    [UpdateBefore(typeof(UnitDamageSystem))]
    public partial struct CivilianSystem : ISystem
    {
        private EntityArchetype _archetype;
        private const int Straight = 10, Diagonal = 14;

        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<GameState>();
            state.RequireForUpdate<GameConfig>();
            state.RequireForUpdate<CastleState>();
            state.RequireForUpdate<BattlefieldData>();
            state.RequireForUpdate<GridSettingsComponent>();
            _archetype = state.EntityManager.CreateArchetype(typeof(CivilianTag), typeof(Civilian), typeof(LocalTransform));
            var e = state.EntityManager.CreateEntity(typeof(CivilianField));
            state.EntityManager.SetName(e, "CivilianField");
        }

        public void OnDestroy(ref SystemState state)
        {
            if (SystemAPI.TryGetSingletonRW<CivilianField>(out var field)) field.ValueRW.Dispose();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var gameEntity = SystemAPI.GetSingletonEntity<GameState>();
            var game = SystemAPI.GetComponent<GameState>(gameEntity);
            if (game.HasCivilians == 0 || game.Phase != GamePhase.Battle || game.RequestSpawn == 1) return;

            var config = SystemAPI.GetSingleton<GameConfig>();
            var grid = SystemAPI.GetSingleton<GridSettingsComponent>();
            var battlefield = SystemAPI.GetSingletonRW<BattlefieldData>();
            state.CompleteDependency(); // Density / CellSegment are read on the main thread
            var data = battlefield.ValueRO;
            int width = data.Width, height = data.Height;
            if (width != grid.GridWidth || !data.Density.IsCreated) return;

            var castleEntity = SystemAPI.GetSingletonEntity<CastleTag>();
            var castle = SystemAPI.GetComponent<CastleState>(castleEntity);
            var segments = SystemAPI.GetBuffer<WallSegment>(castleEntity);
            var field = SystemAPI.GetSingletonRW<CivilianField>();

            int standing = 0;
            for (int s = 0; s < segments.Length; s++)
                if (segments[s].Kind == SegmentKind.SafeZone && segments[s].Destroyed == 0) standing++;
            if (!field.ValueRO.Dist.IsCreated || field.ValueRO.Width != width || field.ValueRO.Height != height)
            {
                field.ValueRW.Dispose();
                field.ValueRW.Dist = new NativeArray<int>(width * height, Allocator.Persistent);
                field.ValueRW.Target = new NativeArray<int>(width * height, Allocator.Persistent);
                field.ValueRW.Width = width;
                field.ValueRW.Height = height;
                field.ValueRW.LayoutVersion = -1;
            }
            if (field.ValueRO.LayoutVersion != castle.LayoutVersion || field.ValueRO.SheltersStanding != standing)
            {
                BuildField(field.ValueRW.Dist, field.ValueRW.Target, data, segments, width, height, toEdge: standing == 0);
                field.ValueRW.LayoutVersion = castle.LayoutVersion;
                field.ValueRW.SheltersStanding = standing;
            }
            var dist = field.ValueRO.Dist;
            var target = field.ValueRO.Target;

            float dt = SystemAPI.Time.DeltaTime;
            var ecb = new EntityCommandBuffer(Allocator.Temp);
            // caught civilians join the horde: the horde starts small and grows by eating the city
            var prefab = SystemAPI.HasSingleton<SpawnSettingsComponent>() ? SystemAPI.GetSingleton<SpawnSettingsComponent>().UnitPrefab : Entity.Null;
            bool recruit = config.CivilianRecruitShare > 0f && prefab != Entity.Null && state.EntityManager.Exists(prefab)
                           && state.EntityManager.HasComponent<UnitState>(prefab);
            var upgrades = SystemAPI.HasSingleton<HordeUpgrades>() ? SystemAPI.GetSingleton<HordeUpgrades>() : HordeUpgrades.Default;
            var random = Random.CreateFromIndex((uint)(game.BattleTime * 1000f) + 7u);
            int sheltered = game.CiviliansSheltered, alive = game.CiviliansAlive, caught = game.CiviliansCaught;
            int escaped = game.CiviliansEscaped;

            // fallen shelters release their people around them
            for (int s = 0; s < segments.Length; s++)
            {
                var seg = segments[s];
                if (seg.Kind != SegmentKind.SafeZone || seg.Destroyed == 0 || seg.Occupants <= 0) continue;
                int2 min = math.max(seg.Min - 2, 0), max = math.min(seg.Max + 2, new int2(width - 1, height - 1));
                for (int k = 0; k < seg.Occupants; k++)
                {
                    int2 c = new int2(random.NextInt(min.x, max.x + 1), random.NextInt(min.y, max.y + 1));
                    var e = ecb.CreateEntity(_archetype);
                    ecb.SetComponent(e, LocalTransform.FromPosition(grid.GridOrigin + new float3(c.x + 0.5f, 0.2f, c.y + 0.5f)));
                    ecb.SetComponent(e, new Civilian
                    {
                        Speed = random.NextFloat(config.CivilianSpeedMin, config.CivilianSpeedMax),
                        Mode = CivilianMode.Fleeing,
                        Seed = random.NextUInt() | 1u
                    });
                }
                sheltered -= seg.Occupants;
                seg.Occupants = 0;
                segments[s] = seg;
            }

            // no shelter left: the survivors scatter; after CivilianEvacSeconds the rest count as escaped
            // (some hide where neither they nor the horde can reach: without this the city could never fall)
            float noShelter = standing > 0 ? 0f : game.NoShelterTime + dt;
            bool evacuated = standing == 0 && noShelter >= config.CivilianEvacSeconds;

            foreach (var (civRef, xf, entity) in SystemAPI.Query<RefRW<Civilian>, RefRW<LocalTransform>>()
                         .WithAll<CivilianTag>().WithEntityAccess())
            {
                if (evacuated)
                {
                    ecb.DestroyEntity(entity);
                    escaped++;
                    alive--;
                    continue;
                }
                ref var civ = ref civRef.ValueRW;
                float3 p = xf.ValueRO.Position;
                int2 cell = math.clamp(GridUtils.WorldToGrid(p, grid.GridOrigin, 1f), 0, new int2(width - 1, height - 1));
                int idx = cell.y * width + cell.x;

                // caught by the horde (the one place where "infection" can be added later)
                int units = data.Density[idx];
                if (units > 0)
                {
                    civ.Seed = civ.Seed * 1664525u + 1013904223u;
                    float roll = (civ.Seed >> 8) / 16777216f;
                    if (roll < 1f - math.exp(-config.CivilianCatchRate * units * dt))
                    {
                        ecb.DestroyEntity(entity);
                        if (recruit && random.NextFloat() < config.CivilianRecruitShare)
                        {
                            var u = ecb.Instantiate(prefab);
                            ecb.SetComponent(u, LocalTransform.FromPositionRotationScale(new float3(p.x, 0.25f, p.z), quaternion.identity, config.UnitScale));
                            ecb.SetComponent(u, new UnitComponent
                            {
                                Speed = random.NextFloat(config.UnitMinSpeed, config.UnitMaxSpeed) * upgrades.SpeedMul,
                                IsAlive = 1
                            });
                            ecb.SetComponent(u, new UnitHealth { Value = config.UnitBaseHealth * upgrades.HealthMul });
                            ecb.SetComponent(u, new UnitModifiers { Seed = random.NextUInt() | 1u });
                            ecb.SetComponent(u, new UnitState { Cell = idx, AttackCell = -1 });
                        }
                        caught++;
                        alive--;
                        continue;
                    }
                }

                // Fear Wave: frozen in place (they can still be caught)
                if (game.Frightened(new float2(cell.x + 0.5f, cell.y + 0.5f))) continue;

                // horde nearby? sparse look around (radius ≈ PanicRadius): direction away from the crowd
                float2 away = float2.zero;
                int threat = 0;
                for (int sz = -PanicRadius; sz <= PanicRadius; sz += 2)
                for (int sx = -PanicRadius; sx <= PanicRadius; sx += 2)
                {
                    int qx = cell.x + sx, qz = cell.y + sz;
                    if (qx < 0 || qz < 0 || qx >= width || qz >= height) continue;
                    int h = data.Density[qz * width + qx];
                    if (h == 0) continue;
                    float2 v = new float2(-sx, -sz);
                    float l2 = math.lengthsq(v) + 1f;
                    away += v * (h / l2);
                    threat += h;
                }

                if (civ.Mode == CivilianMode.Waiting && (game.BattleTime >= civ.Delay || threat > 0)) civ.Mode = CivilianMode.Fleeing;
                if (civ.Mode == CivilianMode.Waiting) continue;

                int d = dist[idx];
                if (d == int.MaxValue) civ.Mode = CivilianMode.Panic;
                if (d == 0)
                {
                    int s = target[idx];
                    if (s == EscapeTarget)
                    {
                        escaped++;
                        alive--;
                        ecb.DestroyEntity(entity);
                        continue;
                    }
                    if (s >= 0 && s < segments.Length && segments[s].Destroyed == 0)
                    {
                        var seg = segments[s];
                        seg.Occupants++;
                        segments[s] = seg;
                        sheltered++;
                        ecb.DestroyEntity(entity);
                        continue;
                    }
                }

                // towards the lowest neighbour of the escape field (no corner cutting)
                float2 dir = float2.zero;
                if (d != int.MaxValue)
                {
                    int best = d, next = -1;
                    for (int dz = -1; dz <= 1; dz++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if (dx == 0 && dz == 0) continue;
                        int nx = cell.x + dx, nz = cell.y + dz;
                        if (nx < 0 || nz < 0 || nx >= width || nz >= height) continue;
                        if (dx != 0 && dz != 0 && (dist[cell.y * width + nx] == int.MaxValue || dist[nz * width + cell.x] == int.MaxValue)) continue;
                        int j = nz * width + nx;
                        if (dist[j] < best) { best = dist[j]; next = j; }
                    }
                    if (next >= 0)
                        dir = math.normalizesafe(new float2(next % width + 0.5f, next / width + 0.5f) - (p.xz - grid.GridOrigin.xz));
                }
                // the horde is close: run away from it (still drifting towards the shelter if there is one)
                float speed = civ.Speed;
                if (threat > 0 && math.lengthsq(away) > 1e-6f)
                {
                    dir = math.normalizesafe(dir + math.normalize(away) * (d == int.MaxValue ? 1f : 1.2f));
                    speed *= 1.2f;
                }
                if (math.lengthsq(dir) < 1e-6f) continue;

                float2 np = p.xz + dir * speed * dt;
                if (!Passable(np, data, segments, grid, width, height))
                {
                    // slide along walls instead of stopping dead
                    var xOnly = new float2(np.x, p.z);
                    var zOnly = new float2(p.x, np.y);
                    if (Passable(xOnly, data, segments, grid, width, height)) np = xOnly;
                    else if (Passable(zOnly, data, segments, grid, width, height)) np = zOnly;
                    else continue;
                }
                xf.ValueRW.Position = new float3(np.x, p.y, np.y);
            }

            // structural changes last
            ecb.Playback(state.EntityManager);
            ecb.Dispose();

            game = SystemAPI.GetComponent<GameState>(gameEntity);
            game.CiviliansSheltered = math.max(0, sheltered);
            game.CiviliansAlive = math.max(0, alive);
            game.CiviliansCaught = caught;
            game.CiviliansEscaped = escaped;
            game.NoShelterTime = noShelter;
            if (evacuated) game.CiviliansAlive = math.max(0, game.CiviliansSheltered);
            SystemAPI.SetComponent(gameEntity, game);
        }

        /// <summary>Escape-field target of the window edge (no shelter left).</summary>
        public const int EscapeTarget = -2;

        /// <summary>Cells (≈ meters / 2.5) within which civilians notice the horde and run from it.</summary>
        public const int PanicRadius = 8;

        /// <summary>Civilians walk on streets / open ground, through barricades and rubble, never through buildings.</summary>
        private static bool Passable(float2 world, in BattlefieldData data, DynamicBuffer<WallSegment> segments,
            in GridSettingsComponent grid, int width, int height)
        {
            int2 c = GridUtils.WorldToGrid(new float3(world.x, 0f, world.y), grid.GridOrigin, 1f);
            if (c.x < 0 || c.y < 0 || c.x >= width || c.y >= height) return false;
            int i = c.y * width + c.x;
            int s = data.CellSegment[i];
            if (s >= 0 && s < segments.Length) return segments[s].Kind == SegmentKind.Barricade || segments[s].Destroyed == 1;
            return !data.Terrain.IsCreated || data.Terrain.Length != width * height ||
                   HordeSimulator.Map.CellTypes.IsWalkable((HordeSimulator.Map.CellType)data.Terrain[i]);
        }

        /// <summary>
        /// Dijkstra from the doors (passable cells next to standing shelters) over civilian-passable cells;
        /// with <paramref name="toEdge"/> from the passable cells on the window edge (target <see cref="EscapeTarget"/>).
        /// </summary>
        private static void BuildField(NativeArray<int> dist, NativeArray<int> target, in BattlefieldData data,
            DynamicBuffer<WallSegment> segments, int width, int height, bool toEdge)
        {
            int n = width * height;
            var passable = new NativeArray<bool>(n, Allocator.Temp);
            for (int i = 0; i < n; i++)
            {
                dist[i] = int.MaxValue;
                target[i] = -1;
                int s = data.CellSegment[i];
                if (s >= 0 && s < segments.Length)
                {
                    var seg = segments[s];
                    passable[i] = seg.Kind == SegmentKind.Barricade || seg.Destroyed == 1;
                }
                else
                {
                    passable[i] = !data.Terrain.IsCreated || data.Terrain.Length != n ||
                                  HordeSimulator.Map.CellTypes.IsWalkable((HordeSimulator.Map.CellType)data.Terrain[i]);
                }
            }

            var heap = new MinHeap(1024, Allocator.Temp);
            if (toEdge)
            {
                for (int i = 0; i < n; i++)
                {
                    int x = i % width, z = i / width;
                    if (!passable[i] || (x > 0 && z > 0 && x < width - 1 && z < height - 1)) continue;
                    dist[i] = 0;
                    target[i] = EscapeTarget;
                    heap.Push(0f, i);
                }
            }
            for (int i = 0; i < n && !toEdge; i++)
            {
                int s = data.CellSegment[i];
                if (s < 0 || s >= segments.Length) continue;
                var seg = segments[s];
                if (seg.Kind != SegmentKind.SafeZone || seg.Destroyed == 1) continue;
                int x = i % width, z = i / width;
                for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = x + dx, nz = z + dz;
                    if (nx < 0 || nz < 0 || nx >= width || nz >= height) continue;
                    int j = nz * width + nx;
                    if (!passable[j] || dist[j] == 0) continue;
                    dist[j] = 0;
                    target[j] = s;
                    heap.Push(0f, j);
                }
            }
            while (heap.Count > 0)
            {
                heap.Pop(out float key, out int i);
                if ((int)key > dist[i]) continue;
                int x = i % width, z = i / width;
                for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dz == 0) continue;
                    int nx = x + dx, nz = z + dz;
                    if (nx < 0 || nz < 0 || nx >= width || nz >= height) continue;
                    int j = nz * width + nx;
                    if (!passable[j]) continue;
                    if (dx != 0 && dz != 0 && (!passable[z * width + nx] || !passable[nz * width + x])) continue;
                    int nd = dist[i] + (dx != 0 && dz != 0 ? Diagonal : Straight);
                    if (nd >= dist[j]) continue;
                    dist[j] = nd;
                    target[j] = target[i];
                    heap.Push(nd, j);
                }
            }
            heap.Dispose();
            passable.Dispose();
        }
    }
}
