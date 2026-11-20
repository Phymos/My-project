using Unity.Burst;
using Unity.Entities;
using Unity.Mathematics;

namespace HordeSimulator.ECS
{
    /// <summary>
    /// Applies horde damage (units pushing into wall cells), acid and repair to wall segments,
    /// computes per-segment pressure for the AI, handles destruction (breach → flow field refresh)
    /// and periodically refreshes flow costs so the horde shifts toward weakened walls.
    /// </summary>
    [BurstCompile]
    [UpdateInGroup(typeof(HordeSimulationGroup))]
    [UpdateAfter(typeof(UnitMovementSystem))]
    public partial struct WallDamageSystem : ISystem
    {
        private const int PressureBand = 3;

        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<GameState>();
            state.RequireForUpdate<CastleState>();
            state.RequireForUpdate<BattlefieldData>();
            state.RequireForUpdate<GameConfig>();
            state.RequireForUpdate<FlowFieldTagComponent>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var game = SystemAPI.GetSingletonRW<GameState>();
            var castleEntity = SystemAPI.GetSingletonEntity<CastleTag>();
            var segments = SystemAPI.GetBuffer<WallSegment>(castleEntity);
            float dt = SystemAPI.Time.DeltaTime;

            // presentation helper decays in every phase
            for (int s = 0; s < segments.Length; s++)
            {
                var seg = segments[s];
                if (seg.HitFlash > 0f) { seg.HitFlash = math.max(0f, seg.HitFlash - dt); segments[s] = seg; }
            }

            if (game.ValueRO.Phase != GamePhase.Battle || dt <= 0f) return;

            var config = SystemAPI.GetSingleton<GameConfig>();
            var upgrades = SystemAPI.HasSingleton<HordeUpgrades>() ? SystemAPI.GetSingleton<HordeUpgrades>() : HordeUpgrades.Default;
            var data = SystemAPI.GetSingletonRW<BattlefieldData>().ValueRW;
            state.CompleteDependency(); // arrays are read on the main thread
            var castle = SystemAPI.GetComponentRW<CastleState>(castleEntity);
            var memory = SystemAPI.GetComponentRW<CastleMemory>(castleEntity);
            var towers = SystemAPI.GetBuffer<TowerElement>(castleEntity);
            var fx = SystemAPI.GetSingletonBuffer<FxEvent>();

            int width = data.Width;
            int height = data.Height;
            float unitDps = config.UnitWallDps * upgrades.DamageMul;
            bool breach = false;
            float hottest = 0f;
            int hottestIdx = -1;

            for (int s = 0; s < segments.Length; s++)
            {
                var seg = segments[s];
                if (seg.Destroyed == 1) continue;

                // --- attackers on this segment ---
                int attackers = 0;
                for (int z = seg.Min.y; z <= seg.Max.y; z++)
                for (int x = seg.Min.x; x <= seg.Max.x; x++)
                {
                    if (x < 0 || z < 0 || x >= width || z >= height) continue;
                    // irregular city structures: the bounding box may cover other buildings / streets
                    if (seg.CellList == 1 && data.CellSegment[z * width + x] != s) continue;
                    attackers += math.min(data.Attackers[z * width + x], config.MaxAttackersPerCell);
                }
                seg.AttackersNow = attackers;

                // --- crowd in front of it (AI pressure) ---
                int crowd = 0;
                int2 bMin = math.max(seg.Min - PressureBand, 0);
                int2 bMax = math.min(seg.Max + PressureBand, new int2(width - 1, height - 1));
                for (int z = bMin.y; z <= bMax.y; z++)
                for (int x = bMin.x; x <= bMax.x; x++)
                {
                    int idx = z * width + x;
                    if (data.CellSegment[idx] < 0) crowd += data.DensityPrev[idx];
                }
                float targetPressure = attackers * 3f + crowd;
                seg.Pressure = math.lerp(seg.Pressure, targetPressure, math.saturate(dt * 2f));
                if (seg.Kind != SegmentKind.Citadel && seg.Pressure > hottest)
                {
                    hottest = seg.Pressure;
                    hottestIdx = s;
                }

                if (seg.IsRamp == 1) { segments[s] = seg; continue; }

                // --- damage / heal ---
                float damage = attackers * unitDps * dt;
                if (seg.AcidTime > 0f)
                {
                    damage += seg.AcidDps * dt;
                    seg.AcidTime -= dt;
                }
                float heal = 0f;
                if (seg.RepairTime > 0f)
                {
                    heal = seg.RepairRate * dt;
                    seg.RepairTime -= dt;
                }

                float before = seg.Health;
                seg.Health = math.min(seg.MaxHealth, seg.Health - damage + heal);
                if (damage > 0f) seg.HitFlash = 0.15f;
                if (math.abs(before - seg.Health) > 0.001f) castle.ValueRW.CostsDirty = 1;

                if (seg.Health <= 0f)
                {
                    seg.Health = 0f;
                    seg.Destroyed = 1;
                    breach = true;
                    castle.ValueRW.SegmentsDestroyed++;

                    var c = seg.Center;
                    fx.Add(new FxEvent
                    {
                        Type = FxType.SegmentDestroyed,
                        From = new float3(c.x, 0f, c.y),
                        To = new float3(seg.Max.x - seg.Min.x + 1, (float)seg.Kind, seg.Max.y - seg.Min.y + 1),
                        Radius = s
                    });

                    switch (seg.Side)
                    {
                        case 0: memory.ValueRW.BreachesBySide.x++; break;
                        case 1: memory.ValueRW.BreachesBySide.y++; break;
                        case 2: memory.ValueRW.BreachesBySide.z++; break;
                        case 3: memory.ValueRW.BreachesBySide.w++; break;
                    }

                    if (SegmentKinds.IsObjective(seg.Kind))
                    {
                        // the siege is won when every objective (citadel / all safe zones) is down
                        bool anyLeft = false;
                        for (int o = 0; o < segments.Length; o++)
                            if (o != s && SegmentKinds.IsObjective(segments[o].Kind) && segments[o].Destroyed == 0) { anyLeft = true; break; }
                        if (!anyLeft) game.ValueRW.CitadelDestroyed = 1;
                    }

                    for (int t = 0; t < towers.Length; t++)
                    {
                        if (towers[t].Segment != s) continue;
                        var tw = towers[t];
                        tw.Active = 0;
                        towers[t] = tw;
                    }
                }

                segments[s] = seg;
            }

            castle.ValueRW.HottestSegment = hottestIdx;

            // --- flow field refresh: immediately on breach, periodically for cost drift ---
            castle.ValueRW.FlowRefreshTimer -= dt;
            bool refresh = breach || (castle.ValueRO.CostsDirty == 1 && castle.ValueRO.FlowRefreshTimer <= 0f);
            if (!refresh) return;

            castle.ValueRW.FlowRefreshTimer = config.FlowRefreshInterval;
            castle.ValueRW.CostsDirty = 0;

            var ffEntity = SystemAPI.GetSingletonEntity<FlowFieldTagComponent>();
            var flow = SystemAPI.GetBuffer<FlowFieldCellComponent>(ffEntity);
            if (flow.Length == data.CellSegment.Length)
                CastleLayout.WriteFlowCosts(segments, data.CellSegment, data.Terrain, flow, config);

            if (!state.EntityManager.HasComponent<FlowFieldDirtyTag>(ffEntity))
                state.EntityManager.AddComponent<FlowFieldDirtyTag>(ffEntity);
        }
    }
}
