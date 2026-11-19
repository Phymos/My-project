using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace HordeSimulator.ECS
{
    /// <summary>
    /// Applies all DamageZones (towers, catapult, oil, knights) to units in one parallel pass,
    /// kills units at 0 HP (ECB destroy) and adds them to the corpse grid.
    /// Then ages persistent zones and drops instant ones.
    /// </summary>
    [BurstCompile]
    [UpdateInGroup(typeof(HordeSimulationGroup))]
    [UpdateAfter(typeof(DefenderSystem))]
    public partial struct UnitDamageSystem : ISystem
    {
        private uint _frame;

        private static int CountInside(in BattlefieldData data, float2 center, float radius)
        {
            int r = (int)math.ceil(radius);
            int cx = (int)math.floor(center.x);
            int cz = (int)math.floor(center.y);
            int total = 0;
            float rr = (radius + 0.5f) * (radius + 0.5f);
            for (int z = cz - r; z <= cz + r; z++)
            for (int x = cx - r; x <= cx + r; x++)
            {
                if (x < 0 || z < 0 || x >= data.Width || z >= data.Height) continue;
                if (math.distancesq(new float2(x + 0.5f, z + 0.5f), center) > rr) continue;
                total += data.Density[z * data.Width + x];
            }
            return total;
        }

        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<GameState>();
            state.RequireForUpdate<CastleState>();
            state.RequireForUpdate<BattlefieldData>();
            state.RequireForUpdate<GridSettingsComponent>();
            state.RequireForUpdate<EndSimulationEntityCommandBufferSystem.Singleton>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var castleEntity = SystemAPI.GetSingletonEntity<CastleTag>();
            var zones = SystemAPI.GetBuffer<DamageZone>(castleEntity);
            if (zones.Length == 0) return;

            var game = SystemAPI.GetSingleton<GameState>();
            if (game.Phase != GamePhase.Battle)
            {
                zones.Clear();
                return;
            }

            float dt = SystemAPI.Time.DeltaTime;
            var grid = SystemAPI.GetSingleton<GridSettingsComponent>();
            var data = SystemAPI.GetSingletonRW<BattlefieldData>().ValueRW;
            state.CompleteDependency(); // arrays are read on the main thread
            var ecb = SystemAPI.GetSingleton<EndSimulationEntityCommandBufferSystem.Singleton>()
                .CreateCommandBuffer(state.WorldUnmanaged);

            var zoneArray = new NativeArray<DamageZone>(zones.Length, Allocator.TempJob);
            zones.AsNativeArray().CopyTo(zoneArray);

            // bounding box of all zones: cheap early-out for most units
            float2 bMin = new float2(float.MaxValue);
            float2 bMax = new float2(float.MinValue);
            for (int i = 0; i < zoneArray.Length; i++)
            {
                var z = zoneArray[i];
                bMin = math.min(bMin, z.Center - z.Radius);
                bMax = math.max(bMax, z.Center + z.Radius);

                // capacity → per-unit hit chance from the density grid
                z.HitChance = 1f;
                if (z.Capacity > 0)
                {
                    int inside = CountInside(data, z.Center, z.Radius);
                    if (inside > z.Capacity) z.HitChance = z.Capacity / (float)inside;
                }
                zoneArray[i] = z;
            }
            _frame++;

            state.Dependency = new ApplyDamageZonesJob
            {
                Zones = zoneArray,
                BoundsMin = bMin,
                BoundsMax = bMax,
                DeltaTime = dt,
                Corpses = new AtomicGrid(data.Corpses),
                FrameSeed = _frame * 0x9E3779B9u + 1u,
                GridWidth = grid.GridWidth,
                GridHeight = grid.GridHeight,
                CellSize = grid.CellSize,
                GridOrigin = grid.GridOrigin,
                Ecb = ecb.AsParallelWriter()
            }.ScheduleParallel(state.Dependency);
            state.Dependency = zoneArray.Dispose(state.Dependency);

            // age zones (the job works on its own copy)
            for (int i = zones.Length - 1; i >= 0; i--)
            {
                var z = zones[i];
                z.Duration -= dt;
                if (z.Duration <= 0f) zones.RemoveAt(i);
                else zones[i] = z;
            }
        }
    }

    [BurstCompile]
    public partial struct ApplyDamageZonesJob : IJobEntity
    {
        [ReadOnly] public NativeArray<DamageZone> Zones;
        public float2 BoundsMin;
        public float2 BoundsMax;
        public float DeltaTime;
        public AtomicGrid Corpses;
        public uint FrameSeed;
        public int GridWidth;
        public int GridHeight;
        public float CellSize;
        public float3 GridOrigin;
        public EntityCommandBuffer.ParallelWriter Ecb;

        public void Execute(Entity entity, [ChunkIndexInQuery] int chunkIndex, in LocalTransform transform,
            ref UnitHealth health, ref UnitModifiers mods, ref UnitComponent unit)
        {
            if (unit.IsAlive == 0) return;
            float2 p = transform.Position.xz;
            if (p.x < BoundsMin.x || p.y < BoundsMin.y || p.x > BoundsMax.x || p.y > BoundsMax.y) return;

            float damage = 0f;
            for (int i = 0; i < Zones.Length; i++)
            {
                var z = Zones[i];
                if (math.distancesq(p, z.Center) > z.Radius * z.Radius) continue;
                if (z.HitChance < 1f)
                {
                    uint h = math.hash(new uint3(mods.Seed, FrameSeed, (uint)i));
                    if ((h & 0xFFFFFF) / 16777215f > z.HitChance) continue;
                }
                damage += z.Damage + z.Dps * DeltaTime;
                if (z.SlowSeconds > 0f) mods.SlowTime = math.max(mods.SlowTime, z.SlowSeconds);
            }
            if (damage <= 0f) return;

            if (health.Shield > 0f)
            {
                float absorbed = math.min(health.Shield, damage);
                health.Shield -= absorbed;
                damage -= absorbed;
            }
            health.Value -= damage;

            if (health.Value <= 0f)
            {
                unit.IsAlive = 0;
                Ecb.DestroyEntity(chunkIndex, entity);
                int2 g = GridUtils.WorldToGrid(transform.Position, GridOrigin, CellSize);
                if (GridUtils.IsInBounds(g, GridWidth, GridHeight))
                    Corpses.Increment(GridUtils.GridIndex(g, GridWidth));
            }
        }
    }
}
