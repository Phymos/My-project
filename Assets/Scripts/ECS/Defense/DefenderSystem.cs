using Unity.Burst;
using Unity.Entities;
using Unity.Mathematics;

namespace HordeSimulator.ECS
{
    /// <summary>
    /// Sortie knights: a handful of heavy units that walk to the densest nearby crowd,
    /// cut through it (small DamageZone every frame) and get worn down by the crowd around them.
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

            for (int i = defenders.Length - 1; i >= 0; i--)
            {
                var k = defenders[i];
                float prevLife = k.LifeTime;
                k.LifeTime += dt;

                // re-target twice a second
                if ((int)(prevLife * 2f) != (int)(k.LifeTime * 2f))
                {
                    if (TowerSystem.FindDensest(data, k.Position, 10f, out float2 target, out int _))
                        k.Target = target;
                }

                float2 to = k.Target - k.Position;
                float dist = math.length(to);
                if (dist > 0.3f)
                {
                    float2 next = k.Position + to / dist * math.min(dist, k.Speed * dt);
                    int2 cell = (int2)math.floor(next);
                    bool inside = cell.x >= 0 && cell.y >= 0 && cell.x < data.Width && cell.y < data.Height;
                    if (inside && flow.Length == data.Width * data.Height && flow[cell.y * data.Width + cell.x].IsWalkable == 1)
                        k.Position = next;
                }

                if ((int)(prevLife / KnightSwingInterval) != (int)(k.LifeTime / KnightSwingInterval))
                {
                    zones.Add(new DamageZone
                    {
                        Center = k.Position,
                        Radius = KnightReach,
                        Damage = KnightSwingDamage,
                        Capacity = KnightTargetsPerSwing,
                        Source = (byte)DefenseAbilityType.Sortie
                    });
                }

                // the crowd fights back
                int crowd = 0;
                int2 c = (int2)math.floor(k.Position);
                for (int z = c.y - 1; z <= c.y + 1; z++)
                for (int x = c.x - 1; x <= c.x + 1; x++)
                {
                    if (x < 0 || z < 0 || x >= data.Width || z >= data.Height) continue;
                    crowd += data.Density[z * data.Width + x];
                }
                k.Health -= math.min(crowd, 30) * CrowdDpsPerUnit * upgrades.DamageMul * dt;

                if (k.Health <= 0f || k.LifeTime > KnightMaxLife) defenders.RemoveAt(i);
                else defenders[i] = k;
            }
        }
    }
}
