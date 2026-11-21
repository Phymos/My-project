using Unity.Burst;
using Unity.Entities;
using Unity.Mathematics;

namespace HordeSimulator.ECS
{
    /// <summary>
    /// Mobile defenders (knights, soldiers, police, gunboats, helicopters, see DefenderUnits):
    /// each looks for the densest crowd in sight (within its leash), melee walks into it, shooters
    /// keep their range; the crowd around a unit wears it down (helicopters are out of reach).
    /// </summary>
    [BurstCompile]
    [UpdateInGroup(typeof(HordeSimulationGroup))]
    [UpdateAfter(typeof(CommanderSystem))]
    public partial struct DefenderSystem : ISystem
    {
        public const float KnightHealth = 160f;
        public const float KnightSwingDamage = 15f;
        public const float KnightSwingInterval = 0.6f;
        public const int KnightTargetsPerSwing = 3;
        public const float KnightReach = 1.4f;
        public const float KnightMaxLife = 35f;
        public const float CrowdDpsPerUnit = 0.6f;

        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<GameState>();
            state.RequireForUpdate<CastleState>();
            state.RequireForUpdate<BattlefieldData>();
            state.RequireForUpdate<FlowFieldTagComponent>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var game = SystemAPI.GetSingleton<GameState>();
            if (game.Phase != GamePhase.Battle) return;
            float dt = SystemAPI.Time.DeltaTime;
            if (dt <= 0f) return;

            var castleEntity = SystemAPI.GetSingletonEntity<CastleTag>();
            var defenders = SystemAPI.GetBuffer<DefenderElement>(castleEntity);
            if (defenders.Length == 0) return;

            var data = SystemAPI.GetSingletonRW<BattlefieldData>().ValueRW;
            state.CompleteDependency(); // arrays are read on the main thread
            var zones = SystemAPI.GetBuffer<DamageZone>(castleEntity);
            var flow = SystemAPI.GetBuffer<FlowFieldCellComponent>(SystemAPI.GetSingletonEntity<FlowFieldTagComponent>());
            var upgrades = SystemAPI.HasSingleton<HordeUpgrades>() ? SystemAPI.GetSingleton<HordeUpgrades>() : HordeUpgrades.Default;

            var fx = SystemAPI.GetSingletonBuffer<FxEvent>();
            for (int i = defenders.Length - 1; i >= 0; i--)
            {
                var k = defenders[i];
                var st = DefenderUnits.Stats(k.Kind);
                float prevLife = k.LifeTime;
                k.LifeTime += dt;
                bool landed = k.Drop == 0 || k.LifeTime >= DefenderUnits.DropSeconds;

                // re-target twice a second: the densest crowd in sight
                if ((int)(prevLife * 2f) != (int)(k.LifeTime * 2f) || prevLife == 0f)
                {
                    float2 look = k.Leash > 0f ? k.Home : k.Position;
                    float sight = k.Leash > 0f ? k.Leash + st.Range : st.Sight;
                    if (TowerSystem.FindDensest(data, look, sight, out float2 target, out int _)) k.Target = target;
                    else k.Target = k.Leash > 0f ? k.Home : k.Position;
                }

                // move: melee walks into the crowd, shooters keep their distance
                float2 to = k.Target - k.Position;
                float dist = math.length(to);
                float stopAt = st.Range > 0f ? st.Range * 0.8f : 0.3f;
                if (landed && dist > stopAt)
                {
                    float2 next = k.Position + to / dist * math.min(dist - stopAt * 0.5f, k.Speed * dt);
                    bool leashOk = k.Leash <= 0f || math.distancesq(next, k.Home) <= k.Leash * k.Leash
                                   || math.distancesq(next, k.Home) < math.distancesq(k.Position, k.Home);
                    if (leashOk && Passable(k.Kind, next, data, flow))
                        k.Position = next;
                }

                // attack
                k.ShotTimer -= dt;
                if (landed && k.ShotTimer <= 0f && !(st.Range > 0f && game.Blinded(k.Position))) // Blackout: shooters see nothing
                {
                    k.ShotTimer = st.Interval;
                    if (st.Range <= 0f)
                    {
                        zones.Add(new DamageZone { Center = k.Position, Radius = KnightReach, Damage = st.Damage,
                            Capacity = st.Capacity, Source = (byte)DefenseAbilityType.Sortie });
                    }
                    else if (dist <= st.Range && Density3(data, k.Target) > 0)
                    {
                        zones.Add(new DamageZone { Center = k.Target, Radius = 1.2f, Damage = st.Damage,
                            Capacity = st.Capacity, Source = (byte)Source(k.Kind) });
                        // every shot of the big guns, one in three rifle shots (readability, fewer lines)
                        if (k.Kind == DefenderKind.Boat || k.Kind == DefenderKind.Helicopter || (i % 3) == 0)
                        {
                            float y = k.Kind == DefenderKind.Helicopter ? 7f : 0.9f;
                            fx.Add(new FxEvent { Type = FxType.Gunfire, From = new float3(k.Position.x, y, k.Position.y),
                                To = new float3(k.Target.x, 0.3f, k.Target.y), Radius = 1f });
                        }
                    }
                }

                // the crowd fights back (not the helicopters)
                if (!st.Immune && landed)
                {
                    int crowd = 0;
                    int2 c = (int2)math.floor(k.Position);
                    for (int z = c.y - 1; z <= c.y + 1; z++)
                    for (int x = c.x - 1; x <= c.x + 1; x++)
                    {
                        if (x < 0 || z < 0 || x >= data.Width || z >= data.Height) continue;
                        crowd += data.Density[z * data.Width + x];
                    }
                    k.Health -= math.min(crowd, 30) * CrowdDpsPerUnit * upgrades.DamageMul * dt;
                }

                if (k.Health <= 0f || (st.MaxLife > 0f && k.LifeTime > st.MaxLife)) defenders.RemoveAt(i);
                else defenders[i] = k;
            }
        }

        private static DefenseAbilityType Source(DefenderKind kind) => kind switch
        {
            DefenderKind.Police => DefenseAbilityType.ArmedPolice,
            DefenderKind.Boat => DefenseAbilityType.Gunboats,
            DefenderKind.Helicopter => DefenseAbilityType.Helicopters,
            DefenderKind.Soldier => DefenseAbilityType.Paratroopers,
            _ => DefenseAbilityType.Sortie
        };

        private static int Density3(in BattlefieldData data, float2 at)
        {
            int2 c = (int2)math.floor(at);
            int n = 0;
            for (int z = c.y - 1; z <= c.y + 1; z++)
            for (int x = c.x - 1; x <= c.x + 1; x++)
                if (x >= 0 && z >= 0 && x < data.Width && z < data.Height) n += data.Density[z * data.Width + x];
            return n;
        }

        private static bool Passable(DefenderKind kind, float2 p, in BattlefieldData data, DynamicBuffer<FlowFieldCellComponent> flow)
        {
            int2 cell = (int2)math.floor(p);
            if (cell.x < 0 || cell.y < 0 || cell.x >= data.Width || cell.y >= data.Height) return false;
            if (kind == DefenderKind.Helicopter) return true;
            if (kind == DefenderKind.Boat)
                return DefenderUnits.CanStand(kind, data.Terrain, data.CellSegment, data.Width, data.Height, cell);
            return flow.Length == data.Width * data.Height && flow[cell.y * data.Width + cell.x].IsWalkable == 1;
        }
    }
}
