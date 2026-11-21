using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using HordeSimulator.Map;

namespace HordeSimulator.ECS
{
    /// <summary>
    /// Builds the castle for a given wave as plain data (segments + towers).
    /// The castle "builds itself and grows stronger" between waves:
    ///   wave 1: outer ring, 2 gate towers
    ///   wave 2: + front corner towers
    ///   wave 3: + back corner towers
    ///   wave 4+: + inner palisade around the citadel
    /// plus health growth per wave and extra health on sides that were breached before.
    /// Layout is authored for a 100x100 grid; on a city map it is moved with <see cref="Translate"/>
    /// so that <see cref="CitadelCenter"/> lands on the defense site.
    /// </summary>
    public static class CastleLayout
    {
        // Outer ring (inclusive grid cells)
        public const int X0 = 26, X1 = 73, Z0 = 50, Z1 = 83;
        public const int Thickness = 2;
        public const int SegmentLength = 4;
        public const int CitadelX0 = 44, CitadelZ0 = 66, CitadelX1 = 55, CitadelZ1 = 75;
        public static int2 CitadelMin => new int2(CitadelX0, CitadelZ0);
        public static int2 CitadelMax => new int2(CitadelX1, CitadelZ1);
        /// <summary>Integer citadel center cell of the authored layout (true center is 49.5/70.5).</summary>
        public const int CenterX = 49, CenterZ = 70;
        public static int2 CitadelCenter => new int2(CenterX, CenterZ);

        /// <summary>
        /// Castle bounding box (corner towers overhang by 1 cell) relative to the citadel center (49,70).
        /// Inclusive cells X0-1..X1 x Z0-1..Z1; RectInt max is exclusive.
        /// </summary>
        // 49/70 are the integer citadel center cell (true geometric center is 49.5/70.5).
        public static UnityEngine.RectInt FootprintRelative => new UnityEngine.RectInt(
            X0 - 1 - CenterX, Z0 - 1 - CenterZ, X1 - (X0 - 1) + 1, Z1 - (Z0 - 1) + 1);

        public struct Context
        {
            public GameConfig Config;
            public int Wave;
            public int4 Breaches;
            public float HealthMul => 1f + Config.CastleHealthGrowthPerWave * (Wave - 1);
            public float TowerMul => 1f + Config.TowerGrowthPerWave * (Wave - 1);
        }

        public static void Build(in Context ctx, DynamicBuffer<WallSegment> segments,
            DynamicBuffer<TowerElement> towers, out int citadelIndex)
        {
            segments.Clear();
            towers.Clear();

            // --- corner towers (4x4) ---
            int bl = AddTower(ctx, segments, new int2(X0 - 1, Z0 - 1), 0, new float2(-0.7f, -0.7f));
            int br = AddTower(ctx, segments, new int2(X1 - 2, Z0 - 1), 0, new float2(0.7f, -0.7f));
            int tl = AddTower(ctx, segments, new int2(X0 - 1, Z1 - 2), 3, new float2(-0.7f, 0.7f));
            int tr = AddTower(ctx, segments, new int2(X1 - 2, Z1 - 2), 3, new float2(0.7f, 0.7f));

            // --- gate + gate towers on the front wall ---
            int gateX0 = 48, gateX1 = 51;
            int gtl = AddTower(ctx, segments, new int2(gateX0 - 4, Z0 - 1), 0, new float2(0f, -1f));
            int gtr = AddTower(ctx, segments, new int2(gateX1 + 1, Z0 - 1), 0, new float2(0f, -1f));
            AddSegment(ctx, segments, SegmentKind.Gate, new int2(gateX0, Z0), new int2(gateX1, Z0 + Thickness - 1),
                0, new float2(0f, -1f), ctx.Config.GateHealth);

            // --- straight wall runs ---
            // front: X0+3 .. gateX0-5 and gateX1+5 .. X1-3
            AddRunX(ctx, segments, X0 + 3, gateX0 - 5, Z0, 0, new float2(0f, -1f));
            AddRunX(ctx, segments, gateX1 + 5, X1 - 3, Z0, 0, new float2(0f, -1f));
            // back
            AddRunX(ctx, segments, X0 + 3, X1 - 3, Z1 - Thickness + 1, 3, new float2(0f, 1f));
            // left / right
            AddRunZ(ctx, segments, Z0 + 3, Z1 - 3, X0, 1, new float2(-1f, 0f));
            AddRunZ(ctx, segments, Z0 + 3, Z1 - 3, X1 - Thickness + 1, 2, new float2(1f, 0f));

            // --- inner palisade (wave 4+) with openings on left/right ---
            if (ctx.Wave >= 4)
            {
                int px0 = CitadelMin.x - 4, px1 = CitadelMax.x + 4;
                int pz0 = CitadelMin.y - 4, pz1 = CitadelMax.y + 3;
                float palisade = ctx.Config.WallSegmentHealth * 0.6f;
                AddRunX(ctx, segments, px0, px1, pz0, 4, new float2(0f, -1f), 1, palisade);
                AddRunZ(ctx, segments, pz0 + 1, pz0 + 3, px0, 4, new float2(-1f, 0f), 1, palisade);
                AddRunZ(ctx, segments, pz0 + 1, pz0 + 3, px1, 4, new float2(1f, 0f), 1, palisade);
            }

            // --- citadel (the win condition) ---
            citadelIndex = AddSegment(ctx, segments, SegmentKind.Citadel, CitadelMin, CitadelMax, 5,
                new float2(0f, -1f), ctx.Config.CitadelHealth);

            // --- towers: which tower segments get archers this wave ---
            AddArcher(ctx, segments, towers, gtl);
            AddArcher(ctx, segments, towers, gtr);
            if (ctx.Wave >= 2) { AddArcher(ctx, segments, towers, bl); AddArcher(ctx, segments, towers, br); }
            if (ctx.Wave >= 3) { AddArcher(ctx, segments, towers, tl); AddArcher(ctx, segments, towers, tr); }
            if (ctx.Wave >= 5) AddArcher(ctx, segments, towers, citadelIndex);
        }

        /// <summary>Moves the whole layout (segment cells and archer positions) by <paramref name="offset"/> cells.</summary>
        public static void Translate(DynamicBuffer<WallSegment> segments, DynamicBuffer<TowerElement> towers, int2 offset)
        {
            if (offset.x == 0 && offset.y == 0) return;
            for (int i = 0; i < segments.Length; i++)
            {
                var seg = segments[i];
                seg.Min += offset;
                seg.Max += offset;
                segments[i] = seg;
            }
            for (int i = 0; i < towers.Length; i++)
            {
                var t = towers[i];
                t.Position += (float2)offset;
                towers[i] = t;
            }
        }

        /// <summary>Commander charges per wave. Gradual: new tools appear as waves go on.</summary>
        public static void FillDefenseCharges(int wave, DynamicBuffer<DefenseCharge> charges, bool city = false,
            bool water = false, int armyRound = 4)
        {
            charges.Clear();
            if (city)
            {
                // a siege round: modern bombardments instead of catapults and knights (İş 4c)
                charges.Add(new DefenseCharge { Type = DefenseAbilityType.FieldRepair, Charges = 1 + (wave >= 3 ? 1 : 0) });
                charges.Add(new DefenseCharge { Type = DefenseAbilityType.BoilingOil, Charges = 1 + (wave >= 4 ? 1 : 0) });
                charges.Add(new DefenseCharge { Type = DefenseAbilityType.AirBomb, Charges = 1 + (wave >= 3 ? 1 : 0) + (wave >= 5 ? 1 : 0) });
                charges.Add(new DefenseCharge { Type = DefenseAbilityType.FireBomb, Charges = (wave >= 2 ? 1 : 0) + (wave >= 5 ? 1 : 0) });
                charges.Add(new DefenseCharge { Type = DefenseAbilityType.Artillery, Charges = (wave >= 3 ? 1 : 0) + (wave >= 6 ? 1 : 0) });
                // units (İş 4d); the army (after armyRound) brings one more drop and one more helicopter call
                bool army = wave > armyRound;
                charges.Add(new DefenseCharge { Type = DefenseAbilityType.ArmedPolice, Charges = wave >= 2 ? 1 : 0 });
                charges.Add(new DefenseCharge { Type = DefenseAbilityType.Paratroopers, Charges = (wave >= 3 ? 1 : 0) + (army ? 1 : 0) });
                charges.Add(new DefenseCharge { Type = DefenseAbilityType.Helicopters, Charges = (wave >= 4 ? 1 : 0) + (army ? 1 : 0) });
                if (water) charges.Add(new DefenseCharge { Type = DefenseAbilityType.Gunboats, Charges = (wave >= 2 ? 1 : 0) + (wave >= 4 ? 1 : 0) });
                return;
            }
            charges.Add(new DefenseCharge { Type = DefenseAbilityType.BoilingOil, Charges = 1 + (wave >= 3 ? 1 : 0) + (wave >= 6 ? 1 : 0) });
            charges.Add(new DefenseCharge { Type = DefenseAbilityType.FieldRepair, Charges = 1 + (wave >= 3 ? 1 : 0) });
            charges.Add(new DefenseCharge { Type = DefenseAbilityType.Catapult, Charges = (wave >= 2 ? 1 : 0) + (wave >= 5 ? 1 : 0) + (wave >= 7 ? 1 : 0) });
            charges.Add(new DefenseCharge { Type = DefenseAbilityType.Sortie, Charges = (wave >= 4 ? 1 : 0) + (wave >= 7 ? 1 : 0) });
        }

        public static bool HasSafeZone(DynamicBuffer<WallSegment> segments)
        {
            for (int i = 0; i < segments.Length; i++)
                if (segments[i].Kind == SegmentKind.SafeZone) return true;
            return false;
        }

        // ------------------------------------------------------------------

        private static float SideBonus(in Context ctx, int side)
        {
            // +25% health per remembered breach on that side, max +75%
            int b = side switch { 0 => ctx.Breaches.x, 1 => ctx.Breaches.y, 2 => ctx.Breaches.z, 3 => ctx.Breaches.w, _ => 0 };
            return 1f + 0.25f * math.min(b, 3);
        }

        private static int AddSegment(in Context ctx, DynamicBuffer<WallSegment> segments, SegmentKind kind,
            int2 min, int2 max, int side, float2 outward, float baseHealth)
        {
            float hp = baseHealth * ctx.HealthMul * SideBonus(ctx, side);
            segments.Add(new WallSegment
            {
                Kind = kind,
                Min = min,
                Max = max,
                Side = side,
                Outward = math.normalizesafe(outward),
                Health = hp,
                MaxHealth = hp
            });
            return segments.Length - 1;
        }

        private static int AddTower(in Context ctx, DynamicBuffer<WallSegment> segments, int2 min, int side, float2 outward)
        {
            return AddSegment(ctx, segments, SegmentKind.Tower, min, min + new int2(3, 3), side, outward,
                ctx.Config.TowerSegmentHealth);
        }

        private static void AddRunX(in Context ctx, DynamicBuffer<WallSegment> segments, int xFrom, int xTo, int z,
            int side, float2 outward, int thickness = Thickness, float health = -1f)
        {
            if (health < 0f) health = ctx.Config.WallSegmentHealth;
            for (int x = xFrom; x <= xTo; x += SegmentLength)
            {
                int x1 = math.min(x + SegmentLength - 1, xTo);
                AddSegment(ctx, segments, SegmentKind.Wall, new int2(x, z), new int2(x1, z + thickness - 1), side, outward, health);
            }
        }

        private static void AddRunZ(in Context ctx, DynamicBuffer<WallSegment> segments, int zFrom, int zTo, int x,
            int side, float2 outward, int thickness = Thickness, float health = -1f)
        {
            if (health < 0f) health = ctx.Config.WallSegmentHealth;
            for (int z = zFrom; z <= zTo; z += SegmentLength)
            {
                int z1 = math.min(z + SegmentLength - 1, zTo);
                AddSegment(ctx, segments, SegmentKind.Wall, new int2(x, z), new int2(x + thickness - 1, z1), side, outward, health);
            }
        }

        private static void AddArcher(in Context ctx, DynamicBuffer<WallSegment> segments,
            DynamicBuffer<TowerElement> towers, int segmentIndex)
        {
            var seg = segments[segmentIndex];
            towers.Add(new TowerElement
            {
                Position = seg.Center,
                Segment = segmentIndex,
                Range = ctx.Config.TowerRange,
                Damage = ctx.Config.TowerDamage * ctx.TowerMul,
                Interval = ctx.Config.TowerInterval / math.sqrt(ctx.TowerMul),
                Timer = 0.5f + 0.15f * towers.Length,
                Splash = ctx.Config.TowerSplash,
                Arrows = (int)(ctx.Config.TowerArrows * ctx.TowerMul),
                Active = 1
            });
        }

        /// <summary>
        /// Writes segment occupancy into the cell map and walkability/costs into the flow field.
        /// <paramref name="terrain"/> holds the window's <see cref="CellType"/>s (same size as the grid);
        /// an empty / uncreated array means open ground everywhere.
        /// </summary>
        public static void StampGrid(DynamicBuffer<WallSegment> segments, NativeArray<int> cellSegment,
            NativeArray<byte> terrain, DynamicBuffer<FlowFieldCellComponent> flow, int width, int height,
            in GameConfig config, DynamicBuffer<SegmentCell> segmentCells = default)
        {
            for (int i = 0; i < cellSegment.Length; i++) cellSegment[i] = -1;

            // irregular segments (city buildings / barricades) list their cells explicitly
            if (segmentCells.IsCreated)
                for (int i = 0; i < segmentCells.Length; i++)
                {
                    var sc = segmentCells[i];
                    if (sc.Index >= 0 && sc.Index < cellSegment.Length) cellSegment[sc.Index] = sc.Segment;
                }

            for (int s = 0; s < segments.Length; s++)
            {
                var seg = segments[s];
                if (seg.CellList == 1) continue;
                for (int z = seg.Min.y; z <= seg.Max.y; z++)
                for (int x = seg.Min.x; x <= seg.Max.x; x++)
                {
                    if (x < 0 || z < 0 || x >= width || z >= height) continue;
                    cellSegment[z * width + x] = s;
                }
            }

            WriteFlowCosts(segments, cellSegment, terrain, flow, config);
        }

        /// <summary>
        /// Refreshes walkability / wall costs from current segment health. Non-castle cells whose
        /// terrain is not walkable (building, water) are hard obstacles: IsWalkable 0, WallCost 0.
        /// </summary>
        public static void WriteFlowCosts(DynamicBuffer<WallSegment> segments, NativeArray<int> cellSegment,
            NativeArray<byte> terrain, DynamicBuffer<FlowFieldCellComponent> flow, in GameConfig config)
        {
            bool hasTerrain = terrain.IsCreated && terrain.Length == flow.Length;
            for (int i = 0; i < flow.Length; i++)
            {
                var cell = flow[i];
                int s = cellSegment[i];
                cell.IsTarget = 0;
                cell.Rubble = 0;
                if (s < 0)
                {
                    cell.IsWalkable = (byte)(!hasTerrain || CellTypes.IsWalkable((CellType)terrain[i]) ? 1 : 0);
                    cell.WallCost = 0f;
                }
                else
                {
                    var seg = segments[s];
                    if (SegmentKinds.IsObjective(seg.Kind) && seg.Destroyed == 0)
                    {
                        cell.IsTarget = 1;
                        cell.IsWalkable = 0;
                        cell.WallCost = config.WallBaseCost;
                    }
                    else if (!seg.Blocks)
                    {
                        cell.IsWalkable = 1;
                        cell.WallCost = 0f;
                        // destroyed city structures leave rubble: walkable but slow
                        cell.Rubble = (byte)(seg.CellList == 1 && seg.Destroyed != 0 ? 1 : 0);
                    }
                    else
                    {
                        cell.IsWalkable = 0;
                        cell.WallCost = config.WallBaseCost + config.WallHealthCost * seg.HealthFraction;
                    }
                }
                flow[i] = cell;
            }
        }
    }
}
