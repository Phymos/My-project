using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace HordeSimulator.ECS
{
    /// <summary>
    /// The castle commander AI. One readable decision at a time:
    ///  1. reads the pressure map (per-segment pressure from WallDamageSystem + density grid),
    ///  2. picks an ability with remaining charges via a small decision tree,
    ///  3. telegraphs it (PendingStrike with delay) so the player sees it coming,
    ///  4. executes it when the delay ends.
    /// Charges are limited per wave, so the player can bait them with feints (Decoy Swarm).
    /// </summary>
    [BurstCompile]
    [UpdateInGroup(typeof(HordeSimulationGroup))]
    [UpdateAfter(typeof(TowerSystem))]
    public partial struct CommanderSystem : ISystem
    {
        // ability numbers (kept here so the AI module is self-contained)
        public const float CatapultRadius = 4.5f;
        public const float CatapultDamage = 60f;
        public const float CatapultDelay = 2.0f;
        public const int CatapultCapacity = 220;
        public const int OilCapacity = 120;
        public const float OilRadius = 3.5f;
        public const float OilDps = 12f;
        public const float OilDuration = 5f;
        public const float OilDelay = 1.5f;
        public const float RepairFraction = 0.5f;
        public const float RepairDuration = 3f;
        public const float RepairDelay = 1.5f;
        public const float SortieDelay = 1.5f;
        public const int SortieKnights = 8;

        // decision thresholds
        private const float RepairBelowFraction = 0.4f;
        private const int OilMinAttackers = 12;
        private const int CatapultMinCluster = 40;
        private const float SortieMinFrontPressure = 220f;

        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<GameState>();
            state.RequireForUpdate<CastleState>();
            state.RequireForUpdate<BattlefieldData>();
            state.RequireForUpdate<GameConfig>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var game = SystemAPI.GetSingleton<GameState>();
            if (game.Phase != GamePhase.Battle) return;
            float dt = SystemAPI.Time.DeltaTime;
            if (dt <= 0f) return;

            var config = SystemAPI.GetSingleton<GameConfig>();
            var data = SystemAPI.GetSingletonRW<BattlefieldData>().ValueRW;
            state.CompleteDependency(); // arrays are read on the main thread
            var castleEntity = SystemAPI.GetSingletonEntity<CastleTag>();
            var castle = SystemAPI.GetComponentRW<CastleState>(castleEntity);
            var segments = SystemAPI.GetBuffer<WallSegment>(castleEntity);
            var strikes = SystemAPI.GetBuffer<PendingStrike>(castleEntity);
            var zones = SystemAPI.GetBuffer<DamageZone>(castleEntity);
            var defenders = SystemAPI.GetBuffer<DefenderElement>(castleEntity);
            var charges = SystemAPI.GetBuffer<DefenseCharge>(castleEntity);
            var fx = SystemAPI.GetSingletonBuffer<FxEvent>();

            // ---------- execute telegraphed strikes ----------
            for (int i = strikes.Length - 1; i >= 0; i--)
            {
                var s = strikes[i];
                s.Delay -= dt;
                if (s.Delay > 0f) { strikes[i] = s; continue; }

                Execute(s, segments, zones, defenders, fx, data);
                strikes.RemoveAt(i);
            }

            // ---------- think ----------
            castle.ValueRW.ThinkTimer -= dt;
            if (castle.ValueRO.ThinkTimer > 0f) return;
            castle.ValueRW.ThinkTimer = config.CommanderThinkInterval;

            if (strikes.Length > 0) return; // one readable action at a time
            if (game.BattleTime - castle.ValueRO.LastActionTime < config.CommanderMinActionGap) return;

            PendingStrike decision = default;
            bool decided = false;

            // 1) repair a badly damaged, contested segment
            if (Has(charges, DefenseAbilityType.FieldRepair))
            {
                int worst = -1;
                float worstFrac = RepairBelowFraction;
                for (int s = 0; s < segments.Length; s++)
                {
                    var seg = segments[s];
                    if (!seg.Blocks || seg.RepairTime > 0f) continue;
                    float frac = seg.HealthFraction;
                    if (frac < worstFrac && (seg.AttackersNow > 0 || seg.Pressure > 20f))
                    {
                        worstFrac = frac;
                        worst = s;
                    }
                }
                if (worst >= 0)
                {
                    decision = Strike(DefenseAbilityType.FieldRepair, segments[worst].Center, 2.5f, RepairDelay, worst);
                    decided = true;
                }
            }

            // 1b) city bombardments (bomb / fire / artillery), see Bombardment
            if (!decided)
            {
                int3 bc = new int3(Count(charges, DefenseAbilityType.AirBomb), Count(charges, DefenseAbilityType.FireBomb),
                    Count(charges, DefenseAbilityType.Artillery));
                if (math.any(bc > 0))
                {
                    var picked = new NativeList<PendingStrike>(Bombardment.ArtilleryShells, Allocator.Temp);
                    var type = Bombardment.Decide(data.DensityPrev, data.Width, data.Height, segments.AsNativeArray(),
                        zones.AsNativeArray(), bc, picked);
                    if (type != DefenseAbilityType.None)
                    {
                        for (int k = 0; k < picked.Length; k++) strikes.Add(picked[k]);
                        Spend(charges, type);
                        castle.ValueRW.LastActionTime = game.BattleTime;
                        picked.Dispose();
                        return;
                    }
                    picked.Dispose();
                }
            }

            // 1c) mobile units (paratroopers / police / helicopters / boats), see DefenderUnits
            if (!decided)
            {
                int4 uc = new int4(Count(charges, DefenseAbilityType.Paratroopers), Count(charges, DefenseAbilityType.ArmedPolice),
                    Count(charges, DefenseAbilityType.Helicopters), Count(charges, DefenseAbilityType.Gunboats));
                if (math.any(uc > 0))
                {
                    var picked = new NativeList<PendingStrike>(1, Allocator.Temp);
                    var type = DefenderUnits.Decide(data.DensityPrev, data.Width, data.Height, data.Terrain,
                        segments.AsNativeArray(), uc, picked);
                    if (type != DefenseAbilityType.None)
                    {
                        for (int k = 0; k < picked.Length; k++) strikes.Add(picked[k]);
                        Spend(charges, type);
                        castle.ValueRW.LastActionTime = game.BattleTime;
                        picked.Dispose();
                        return;
                    }
                    picked.Dispose();
                }
            }

            // 2) boiling oil on the wall with the most units hammering it
            if (!decided && Has(charges, DefenseAbilityType.BoilingOil))
            {
                int best = -1;
                int bestAttackers = OilMinAttackers - 1;
                for (int s = 0; s < segments.Length; s++)
                {
                    var seg = segments[s];
                    if (!seg.Blocks) continue;
                    if (seg.AttackersNow > bestAttackers) { bestAttackers = seg.AttackersNow; best = s; }
                }
                if (best >= 0)
                {
                    var seg = segments[best];
                    float2 foot = seg.Center + seg.Outward * 2.5f;
                    if (seg.CellList == 1)
                    {
                        // city structure: no outward side, pour on the densest crowd pressing against it
                        float reach = math.cmax(seg.Max - seg.Min) * 0.5f + 4f;
                        if (TowerSystem.FindDensest(data, seg.Center, reach, out float2 crowd, out _)) foot = crowd;
                    }
                    decision = Strike(DefenseAbilityType.BoilingOil, foot, OilRadius, OilDelay, best);
                    decided = true;
                }
            }

            // 3) catapult the biggest cluster in front of the hottest segment
            if (!decided && Has(charges, DefenseAbilityType.Catapult) && castle.ValueRO.HottestSegment >= 0)
            {
                var hot = segments[castle.ValueRO.HottestSegment];
                float2 probe = hot.Center + hot.Outward * 6f;
                float probeRadius = hot.CellList == 1 ? math.cmax(hot.Max - hot.Min) * 0.5f + 9f : 9f;
                if (TowerSystem.FindDensest(data, probe, probeRadius, out float2 target, out int cluster) &&
                    cluster * 2 >= CatapultMinCluster)
                {
                    decision = Strike(DefenseAbilityType.Catapult, target, CatapultRadius, CatapultDelay,
                        castle.ValueRO.HottestSegment);
                    decided = true;
                }
            }

            // 4) sortie through the gate when the front is swamped
            if (!decided && Has(charges, DefenseAbilityType.Sortie))
            {
                float front = 0f;
                int gate = -1;
                for (int s = 0; s < segments.Length; s++)
                {
                    var seg = segments[s];
                    if (seg.Side == 0) front += seg.Pressure;
                    if (seg.Kind == SegmentKind.Gate && seg.Blocks) gate = s;
                }
                if (gate >= 0 && front > SortieMinFrontPressure)
                {
                    var g = segments[gate];
                    decision = Strike(DefenseAbilityType.Sortie, g.Center + g.Outward * 3f, 3f, SortieDelay, gate);
                    decided = true;
                }
            }

            if (!decided) return;

            Spend(charges, decision.Type);
            strikes.Add(decision);
            castle.ValueRW.LastActionTime = game.BattleTime;
        }

        private static PendingStrike Strike(DefenseAbilityType type, float2 center, float radius, float delay, int segment)
        {
            return new PendingStrike
            {
                Type = type,
                Center = center,
                Radius = radius,
                Delay = delay,
                TotalDelay = delay,
                Segment = segment
            };
        }

        private static void Execute(in PendingStrike s, DynamicBuffer<WallSegment> segments,
            DynamicBuffer<DamageZone> zones, DynamicBuffer<DefenderElement> defenders, DynamicBuffer<FxEvent> fx,
            in BattlefieldData data)
        {
            float3 at = new float3(s.Center.x, 0f, s.Center.y);
            switch (s.Type)
            {
                case DefenseAbilityType.Catapult:
                    zones.Add(new DamageZone { Center = s.Center, Radius = s.Radius, Damage = CatapultDamage, Capacity = CatapultCapacity, Source = (byte)s.Type });
                    fx.Add(new FxEvent { Type = FxType.CatapultImpact, From = at, To = at, Radius = s.Radius });
                    break;

                case DefenseAbilityType.BoilingOil:
                    zones.Add(new DamageZone
                    {
                        Center = s.Center, Radius = s.Radius, Dps = OilDps, Duration = OilDuration,
                        SlowSeconds = 1.5f, Capacity = OilCapacity, Source = (byte)s.Type
                    });
                    fx.Add(new FxEvent { Type = FxType.OilPour, From = at, To = at, Radius = s.Radius });
                    break;

                case DefenseAbilityType.AirBomb:
                    zones.Add(Bombardment.Zone(s));
                    fx.Add(new FxEvent { Type = FxType.AirBomb, From = at, To = at, Radius = s.Radius });
                    break;

                case DefenseAbilityType.FireBomb:
                    zones.Add(Bombardment.Zone(s));
                    fx.Add(new FxEvent { Type = FxType.FireBomb, From = at, To = at, Radius = s.Radius });
                    break;

                case DefenseAbilityType.Artillery:
                    zones.Add(Bombardment.Zone(s));
                    fx.Add(new FxEvent { Type = FxType.ArtilleryShell, From = at, To = new float3(at.x, s.Segment == 0 ? 1f : 0f, at.z), Radius = s.Radius });
                    break;

                case DefenseAbilityType.Paratroopers:
                case DefenseAbilityType.ArmedPolice:
                case DefenseAbilityType.Helicopters:
                case DefenseAbilityType.Gunboats:
                {
                    int n = DefenderUnits.Execute(s, segments.AsNativeArray(), data.Terrain, data.CellSegment,
                        data.Width, data.Height, defenders);
                    var t = s.Type == DefenseAbilityType.Paratroopers ? FxType.Paradrop
                        : s.Type == DefenseAbilityType.ArmedPolice ? FxType.PoliceArmed
                        : s.Type == DefenseAbilityType.Helicopters ? FxType.HelicoptersIn : FxType.GunboatsIn;
                    fx.Add(new FxEvent { Type = t, From = at, To = at, Radius = n });
                    break;
                }

                case DefenseAbilityType.FieldRepair:
                    if (s.Segment >= 0 && s.Segment < segments.Length)
                    {
                        var seg = segments[s.Segment];
                        if (seg.Blocks)
                        {
                            seg.RepairRate = seg.MaxHealth * RepairFraction / RepairDuration;
                            seg.RepairTime = RepairDuration;
                            segments[s.Segment] = seg;
                        }
                    }
                    fx.Add(new FxEvent { Type = FxType.Repair, From = at, To = at, Radius = s.Radius });
                    break;

                case DefenseAbilityType.Sortie:
                    for (int k = 0; k < SortieKnights; k++)
                    {
                        float a = (k / (float)SortieKnights) * math.PI;
                        float2 offset = new float2(math.cos(a) * 2.5f, -math.sin(a) * 1.5f);
                        defenders.Add(new DefenderElement
                        {
                            Position = s.Center + offset,
                            Target = s.Center + offset * 2f,
                            Health = DefenderSystem.KnightHealth,
                            MaxHealth = DefenderSystem.KnightHealth,
                            Speed = 3.2f,
                            LifeTime = 0f
                        });
                    }
                    fx.Add(new FxEvent { Type = FxType.SortieHorn, From = at, To = at, Radius = s.Radius });
                    break;
            }
        }

        private static bool Has(DynamicBuffer<DefenseCharge> charges, DefenseAbilityType type)
        {
            for (int i = 0; i < charges.Length; i++)
                if (charges[i].Type == type) return charges[i].Charges > 0;
            return false;
        }

        private static int Count(DynamicBuffer<DefenseCharge> charges, DefenseAbilityType type)
        {
            for (int i = 0; i < charges.Length; i++)
                if (charges[i].Type == type) return charges[i].Charges;
            return 0;
        }

        private static void Spend(DynamicBuffer<DefenseCharge> charges, DefenseAbilityType type)
        {
            for (int i = 0; i < charges.Length; i++)
            {
                if (charges[i].Type != type) continue;
                var c = charges[i];
                c.Charges--;
                c.Used++;
                charges[i] = c;
                return;
            }
        }
    }
}
