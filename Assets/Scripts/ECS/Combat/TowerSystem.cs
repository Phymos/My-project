using Unity.Burst;
using Unity.Entities;
using Unity.Mathematics;

namespace HordeSimulator.ECS
{
    /// <summary>
    /// Archer towers. Instead of targeting single units (O(towers × units)) each tower picks
    /// the densest cell in range from the density grid and drops a splash DamageZone there.
    /// </summary>
    [BurstCompile]
    [UpdateInGroup(typeof(HordeSimulationGroup))]
    [UpdateAfter(typeof(WallDamageSystem))]
    public partial struct TowerSystem : ISystem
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
            var game = SystemAPI.GetSingleton<GameState>();
            if (game.Phase != GamePhase.Battle) return;
            float dt = SystemAPI.Time.DeltaTime;
            if (dt <= 0f) return;

            var data = SystemAPI.GetSingletonRW<BattlefieldData>().ValueRW;
            state.CompleteDependency(); // arrays are read on the main thread
            var castleEntity = SystemAPI.GetSingletonEntity<CastleTag>();
            var towers = SystemAPI.GetBuffer<TowerElement>(castleEntity);
            var zones = SystemAPI.GetBuffer<DamageZone>(castleEntity);
            var fx = SystemAPI.GetSingletonBuffer<FxEvent>();

            for (int t = 0; t < towers.Length; t++)
            {
                var tower = towers[t];
                if (tower.Active == 0) continue;

                tower.Timer -= dt;
                if (tower.Timer > 0f) { towers[t] = tower; continue; }

                if (game.Blinded(tower.Position)) { tower.Timer = 0.25f; towers[t] = tower; continue; } // Blackout
                if (FindDensest(data, tower.Position, tower.Range, out float2 target, out int density) && density > 0)
                {
                    zones.Add(new DamageZone
                    {
                        Center = target,
                        Radius = tower.Splash,
                        Damage = tower.Damage,
                        Capacity = tower.Arrows,
                        Source = 0
                    });
                    fx.Add(new FxEvent
                    {
                        Type = FxType.TowerShot,
                        From = new float3(tower.Position.x, 7f, tower.Position.y),
                        To = new float3(target.x, 0.2f, target.y),
                        Radius = tower.Splash
                    });
                    tower.LastTarget = target;
                    tower.Timer = tower.Interval;
                }
                else
                {
                    tower.Timer = 0.25f; // nothing in range, look again soon
                }
                towers[t] = tower;
            }
        }

        /// <summary>Densest walkable cell (3x3 sum) within range of a point.</summary>
        public static bool FindDensest(in BattlefieldData data, float2 from, float range, out float2 best, out int bestSum)
        {
            best = from;
            bestSum = 0;
            int r = (int)math.ceil(range);
            int cx = (int)math.floor(from.x);
            int cz = (int)math.floor(from.y);
            float rangeSq = range * range;
            bool found = false;

            for (int z = cz - r; z <= cz + r; z += 1)
            for (int x = cx - r; x <= cx + r; x += 1)
            {
                if (x < 1 || z < 1 || x >= data.Width - 1 || z >= data.Height - 1) continue;
                float2 c = new float2(x + 0.5f, z + 0.5f);
                if (math.distancesq(c, from) > rangeSq) continue;

                int idx = z * data.Width + x;
                int center = data.Density[idx];
                if (center == 0) continue;

                int sum = center
                          + data.Density[idx - 1] + data.Density[idx + 1]
                          + data.Density[idx - data.Width] + data.Density[idx + data.Width];
                if (sum > bestSum)
                {
                    bestSum = sum;
                    best = c;
                    found = true;
                }
            }
            return found;
        }
    }
}
