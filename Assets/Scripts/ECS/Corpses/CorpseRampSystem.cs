using Unity.Burst;
using Unity.Entities;
using Unity.Mathematics;

namespace HordeSimulator.ECS
{
    /// <summary>
    /// OPTIONAL module (design doc §7, off by default: GameConfig.EnableCorpseRamps).
    /// Corpses piling up at the outer foot of a wall turn it into a ramp: the segment stays
    /// standing but becomes walkable, so the horde climbs over it.
    /// Corpse counting itself is always on (UnitDamageSystem) because Corpse Detonation uses it.
    /// </summary>
    [BurstCompile]
    [UpdateInGroup(typeof(HordeSimulationGroup))]
    [UpdateAfter(typeof(UnitDamageSystem))]
    public partial struct CorpseRampSystem : ISystem
    {
        private float _timer;

        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<GameState>();
            state.RequireForUpdate<GameConfig>();
            state.RequireForUpdate<CastleState>();
            state.RequireForUpdate<BattlefieldData>();
            state.RequireForUpdate<FlowFieldTagComponent>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var config = SystemAPI.GetSingleton<GameConfig>();
            if (config.EnableCorpseRamps == 0) return;
            var game = SystemAPI.GetSingleton<GameState>();
            if (game.Phase != GamePhase.Battle) return;

            _timer -= SystemAPI.Time.DeltaTime;
            if (_timer > 0f) return;
            _timer = 0.5f;

            var data = SystemAPI.GetSingletonRW<BattlefieldData>().ValueRW;
            state.CompleteDependency(); // arrays are read on the main thread
            var castleEntity = SystemAPI.GetSingletonEntity<CastleTag>();
            var segments = SystemAPI.GetBuffer<WallSegment>(castleEntity);
            var fx = SystemAPI.GetSingletonBuffer<FxEvent>();
            bool changed = false;

            for (int s = 0; s < segments.Length; s++)
            {
                var seg = segments[s];
                if (!seg.Blocks || SegmentKinds.IsObjective(seg.Kind) || seg.Kind == SegmentKind.Garrison || seg.Kind == SegmentKind.Tower) continue;

                int pile = CountFootCorpses(data, seg);
                int length = math.max(seg.Max.x - seg.Min.x, seg.Max.y - seg.Min.y) + 1;
                if (pile < config.CorpseRampThreshold * length) continue;

                seg.IsRamp = 1;
                segments[s] = seg;
                changed = true;
                var c = seg.Center;
                fx.Add(new FxEvent { Type = FxType.RampFormed, From = new float3(c.x, 0f, c.y), To = new float3(c.x, 0f, c.y), Radius = length });
            }

            if (!changed) return;

            var ffEntity = SystemAPI.GetSingletonEntity<FlowFieldTagComponent>();
            var flow = SystemAPI.GetBuffer<FlowFieldCellComponent>(ffEntity);
            if (flow.Length == data.CellSegment.Length)
                CastleLayout.WriteFlowCosts(segments, data.CellSegment, data.Terrain, flow, config);
            if (!state.EntityManager.HasComponent<FlowFieldDirtyTag>(ffEntity))
                state.EntityManager.AddComponent<FlowFieldDirtyTag>(ffEntity);
        }

        /// <summary>Corpses in the 2-cell band on the outer side of a segment.</summary>
        public static int CountFootCorpses(in BattlefieldData data, in WallSegment seg)
        {
            int2 o = (int2)math.round(seg.Outward);
            int2 min = seg.Min, max = seg.Max;
            if (o.x < 0) { max.x = seg.Min.x - 1; min.x = seg.Min.x - 2; }
            else if (o.x > 0) { min.x = seg.Max.x + 1; max.x = seg.Max.x + 2; }
            if (o.y < 0) { max.y = seg.Min.y - 1; min.y = seg.Min.y - 2; }
            else if (o.y > 0) { min.y = seg.Max.y + 1; max.y = seg.Max.y + 2; }

            int total = 0;
            for (int z = min.y; z <= max.y; z++)
            for (int x = min.x; x <= max.x; x++)
            {
                if (x < 0 || z < 0 || x >= data.Width || z >= data.Height) continue;
                total += data.Corpses[z * data.Width + x];
            }
            return total;
        }
    }
}
