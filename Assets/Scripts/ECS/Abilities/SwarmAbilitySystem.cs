using Unity.Burst;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace HordeSimulator.ECS
{
    /// <summary>
    /// Executes swarm ability requests produced by GameFlowSystem (charges already paid).
    /// Wall effects are applied directly to segments; unit effects run as a parallel job.
    /// </summary>
    [BurstCompile]
    [UpdateInGroup(typeof(HordeSimulationGroup))]
    [UpdateAfter(typeof(UnitSpawnSystem))]
    public partial struct SwarmAbilitySystem : ISystem
    {
        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<GameState>();
            state.RequireForUpdate<CastleState>();
            state.RequireForUpdate<BattlefieldData>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var gameEntity = SystemAPI.GetSingletonEntity<GameState>();
            var requests = SystemAPI.GetBuffer<AbilityRequest>(gameEntity);
            if (requests.Length == 0) return;

            var game = SystemAPI.GetComponentRW<GameState>(gameEntity);
            if (game.ValueRO.Phase != GamePhase.Battle)
            {
                requests.Clear();
                return;
            }

            var castleEntity = SystemAPI.GetSingletonEntity<CastleTag>();
            var segments = SystemAPI.GetBuffer<WallSegment>(castleEntity);
            var fx = SystemAPI.GetBuffer<FxEvent>(gameEntity);

            for (int r = 0; r < requests.Length; r++)
            {
                var req = requests[r];
                float radius = AbilityCatalog.Radius(req.Type);
                float3 at = new float3(req.Position.x, 0f, req.Position.y);

                switch (req.Type)
                {
                    case AbilityType.AcidSpit:
                    {
                        for (int s = 0; s < segments.Length; s++)
                        {
                            var seg = segments[s];
                            if (!seg.Blocks) continue;
                            if (DistanceToRect(req.Position, seg) > radius) continue;
                            float frac = SegmentKinds.IsObjective(seg.Kind) ? AbilityCatalog.AcidFractionOfMaxHealth * 0.4f
                                                                          : AbilityCatalog.AcidFractionOfMaxHealth;
                            seg.AcidDps = frac * seg.MaxHealth / AbilityCatalog.AcidDuration;
                            seg.AcidTime = AbilityCatalog.AcidDuration;
                            segments[s] = seg;
                        }
                        fx.Add(new FxEvent { Type = FxType.AcidSplash, From = at, To = at, Radius = radius });
                        break;
                    }

                    case AbilityType.CorpseDetonation:
                    {
                        var data = SystemAPI.GetSingletonRW<BattlefieldData>().ValueRW;
                        state.CompleteDependency(); // arrays are read on the main thread
                        int corpses = ConsumeCorpses(data, req.Position, radius);
                        float damage = corpses * AbilityCatalog.CorpseDamagePerCorpse;
                        for (int s = 0; s < segments.Length; s++)
                        {
                            var seg = segments[s];
                            if (!seg.Blocks) continue;
                            if (DistanceToRect(req.Position, seg) > radius + 1f) continue;
                            seg.Health -= math.min(damage, seg.MaxHealth * AbilityCatalog.CorpseMaxDamageFraction);
                            seg.Health = math.max(seg.Health, 1f); // WallDamageSystem finishes it next tick if attacked
                            seg.HitFlash = 0.4f;
                            segments[s] = seg;
                        }
                        fx.Add(new FxEvent { Type = FxType.CorpseBlast, From = at, To = at, Radius = radius });
                        break;
                    }

                    case AbilityType.DecoySwarm:
                        game.ValueRW.DecoyTarget = req.Position;
                        game.ValueRW.DecoyTimeLeft = AbilityCatalog.DecoyDuration;
                        state.Dependency = new ApplyUnitAbilityJob
                        {
                            Type = req.Type, Center = req.Position, RadiusSq = float.MaxValue,
                            Duration = AbilityCatalog.DecoyDuration, Share = AbilityCatalog.DecoyShare
                        }.ScheduleParallel(state.Dependency);
                        fx.Add(new FxEvent { Type = FxType.Decoy, From = at, To = at, Radius = radius });
                        break;

                    case AbilityType.Tunnel:
                    {
                        var data = SystemAPI.GetSingletonRW<BattlefieldData>().ValueRW;
                        state.CompleteDependency();
                        // the exit must be open street (not a roof, the water or a defense structure)
                        if (!DefenderUnits.Nearest(DefenderKind.Soldier, req.Position, 4, data.Terrain, data.CellSegment,
                                data.Width, data.Height, out float2 exit))
                        {
                            fx.Add(new FxEvent { Type = FxType.SpawnRejected, From = at, To = at, Radius = 2f });
                            break;
                        }
                        int alive = math.max(1, game.ValueRO.UnitsAlive);
                        float share = math.min(AbilityCatalog.TunnelShare, AbilityCatalog.TunnelMaxUnits / (float)alive);
                        state.Dependency = new TunnelJob
                        {
                            Exit = exit, Share = share, Salt = (uint)(game.ValueRO.BattleTime * 997f) | 1u,
                            Terrain = data.Terrain, CellSegment = data.CellSegment, Width = data.Width, Height = data.Height
                        }.ScheduleParallel(state.Dependency);
                        float3 e3 = new float3(exit.x, 0f, exit.y);
                        fx.Add(new FxEvent { Type = FxType.Tunnel, From = e3, To = e3, Radius = radius });
                        break;
                    }

                    case AbilityType.Blackout:
                        game.ValueRW.BlackoutCenter = req.Position;
                        game.ValueRW.BlackoutTime = AbilityCatalog.BlackoutDuration;
                        fx.Add(new FxEvent { Type = FxType.Blackout, From = at, To = at, Radius = radius });
                        break;

                    case AbilityType.FearWave:
                        game.ValueRW.FearCenter = req.Position;
                        game.ValueRW.FearTime = AbilityCatalog.FearDuration;
                        fx.Add(new FxEvent { Type = FxType.FearWave, From = at, To = at, Radius = radius });
                        break;

                    case AbilityType.FrenzyRush:
                    case AbilityType.Carapace:
                        state.Dependency = new ApplyUnitAbilityJob
                        {
                            Type = req.Type, Center = req.Position, RadiusSq = radius * radius,
                            Duration = req.Type == AbilityType.FrenzyRush ? AbilityCatalog.FrenzyDuration : AbilityCatalog.CarapaceShield,
                            Share = 1f
                        }.ScheduleParallel(state.Dependency);
                        fx.Add(new FxEvent
                        {
                            Type = req.Type == AbilityType.FrenzyRush ? FxType.Frenzy : FxType.Carapace,
                            From = at, To = at, Radius = radius
                        });
                        break;
                }
            }

            requests.Clear();
        }

        public static float DistanceToRect(float2 p, in WallSegment seg)
        {
            float2 min = new float2(seg.Min.x, seg.Min.y);
            float2 max = new float2(seg.Max.x + 1, seg.Max.y + 1);
            float2 d = math.max(math.max(min - p, p - max), 0f);
            return math.length(d);
        }

        private static int ConsumeCorpses(BattlefieldData data, float2 center, float radius)
        {
            int total = 0;
            int r = (int)math.ceil(radius);
            int cx = (int)math.floor(center.x);
            int cz = (int)math.floor(center.y);
            for (int z = cz - r; z <= cz + r; z++)
            for (int x = cx - r; x <= cx + r; x++)
            {
                if (x < 0 || z < 0 || x >= data.Width || z >= data.Height) continue;
                if (math.lengthsq(new float2(x + 0.5f, z + 0.5f) - center) > radius * radius) continue;
                int idx = z * data.Width + x;
                total += data.Corpses[idx];
                data.Corpses[idx] = 0;
            }
            return total;
        }
    }

    [BurstCompile]
    public partial struct ApplyUnitAbilityJob : IJobEntity
    {
        public AbilityType Type;
        public float2 Center;
        public float RadiusSq;
        public float Duration;
        public float Share;

        public void Execute(in LocalTransform transform, ref UnitModifiers mods, ref UnitHealth health)
        {
            if (math.distancesq(transform.Position.xz, Center) > RadiusSq) return;

            switch (Type)
            {
                case AbilityType.FrenzyRush:
                    mods.FrenzyTime = Duration;
                    break;
                case AbilityType.Carapace:
                    health.Shield = math.max(health.Shield, Duration);
                    break;
                case AbilityType.DecoySwarm:
                    // stable per-unit pick: the same units answer the decoy each time
                    uint h = math.hash(new uint2(mods.Seed, 0x9E3779B9u));
                    if ((h & 0xFFFF) / 65535f < Share) mods.DecoyTime = Duration;
                    break;
            }
        }
    }

    /// <summary>Tunnel: a stable share of the horde comes up around the exit, each on an open cell.</summary>
    [BurstCompile]
    public partial struct TunnelJob : IJobEntity
    {
        public float2 Exit;
        public float Share;
        public uint Salt;
        [Unity.Collections.ReadOnly] public Unity.Collections.NativeArray<byte> Terrain;
        [Unity.Collections.ReadOnly] public Unity.Collections.NativeArray<int> CellSegment;
        public int Width, Height;

        public void Execute(ref LocalTransform transform, in UnitModifiers mods)
        {
            uint h = math.hash(new uint2(mods.Seed, Salt));
            if ((h & 0xFFFF) / 65535f >= Share) return;
            float a = ((h >> 16) & 0xFF) / 255f * 2f * math.PI;
            float r = ((h >> 24) & 0xFF) / 255f * AbilityCatalog.TunnelSpread;
            float2 p = Exit + new float2(math.cos(a), math.sin(a)) * r;
            int2 c = (int2)math.floor(p);
            if (!DefenderUnits.CanStand(DefenderKind.Soldier, Terrain, CellSegment, Width, Height, c)) p = Exit;
            transform.Position = new float3(p.x, transform.Position.y, p.y);
        }
    }
}
