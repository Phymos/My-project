using HordeSimulator.Map;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace HordeSimulator.ECS
{
    public enum DefenderKind : byte
    {
        Knight = 0,      // castle sortie (melee)
        Soldier = 1,     // army / paratrooper (rifle)
        Police = 2,      // armed civilians (pistol), stay by their shelter
        Boat = 3,        // gunboat, water only
        Helicopter = 4   // flies over buildings, out of the horde's reach, leaves after a while
    }

    public struct DefenderStats
    {
        public float Health, Speed, Range, Damage, Interval, Sight, MaxLife;
        public int Capacity;
        public bool Immune;
    }

    /// <summary>
    /// Mobile defender units (İş 4d): stats, where they may stand, how they are spawned and
    /// when the commander calls them. Pure functions on plain arrays (testable without a world).
    /// </summary>
    public static class DefenderUnits
    {
        public const int ParatrooperCount = 100;
        public const float ParatrooperSpread = 8f;
        public const float ParatrooperLeash = 12f;
        public const float ParadropDelay = 3f;
        public const float DropSeconds = 2.5f;       // time in the air (presentation)

        public const int PoliceMax = 12;
        public const float PoliceLeash = 6f;
        public const float PoliceDelay = 1f;

        public const int HelicopterCount = 2;
        public const float HelicopterDelay = 2f;
        public const int HelicopterMinMass = 120;

        public const int BoatCount = 2;
        public const float BoatDelay = 2f;
        public const int BoatMinCrowd = 30;
        public const float BoatReach = 8f;

        public const int ArmyPerBarricade = 5;
        public const int ArmyPerShelter = 4;
        public const int ArmyMax = 72;
        public const float ArmyLeash = 5f;

        public const int ParaMinCrowdAtBreach = 30;
        public const int MinWaterCells = 150;

        public static DefenderStats Stats(DefenderKind kind) => kind switch
        {
            DefenderKind.Soldier => new DefenderStats { Health = 40f, Speed = 2.6f, Range = 7f, Damage = 12f, Interval = 1.4f, Capacity = 1, Sight = 10f },
            DefenderKind.Police => new DefenderStats { Health = 25f, Speed = 2.4f, Range = 5.5f, Damage = 10f, Interval = 1.6f, Capacity = 1, Sight = 8f },
            DefenderKind.Boat => new DefenderStats { Health = 250f, Speed = 3f, Range = 10f, Damage = 15f, Interval = 0.5f, Capacity = 3, Sight = 16f, MaxLife = 60f },
            DefenderKind.Helicopter => new DefenderStats { Health = 1f, Speed = 7f, Range = 9f, Damage = 15f, Interval = 0.35f, Capacity = 4, Sight = 22f, MaxLife = 35f, Immune = true },
            _ => new DefenderStats
            {
                Health = DefenderSystem.KnightHealth, Speed = 3.2f, Range = 0f, Damage = DefenderSystem.KnightSwingDamage,
                Interval = DefenderSystem.KnightSwingInterval, Capacity = DefenderSystem.KnightTargetsPerSwing, Sight = 10f,
                MaxLife = DefenderSystem.KnightMaxLife
            }
        };

        public static bool CanStand(DefenderKind kind, NativeArray<byte> terrain, NativeArray<int> cellSegment, int w, int h, int2 c)
        {
            if (c.x < 0 || c.y < 0 || c.x >= w || c.y >= h) return false;
            if (kind == DefenderKind.Helicopter) return true;
            int i = c.y * w + c.x;
            var t = terrain.Length == w * h ? (CellType)terrain[i] : CellType.Ground;
            if (kind == DefenderKind.Boat) return t == CellType.Water || t == CellType.Bridge;
            if (!CellTypes.IsWalkable(t)) return false;
            return cellSegment.Length != w * h || cellSegment[i] < 0;
        }

        public static DefenderElement Make(DefenderKind kind, float2 at, float leash, bool drop = false)
        {
            var st = Stats(kind);
            return new DefenderElement
            {
                Kind = kind, Position = at, Target = at, Home = at, Leash = leash,
                Health = st.Health, MaxHealth = st.Health, Speed = st.Speed,
                Drop = (byte)(drop ? 1 : 0),
                ShotTimer = st.Interval * 0.5f
            };
        }

        /// <summary>
        /// Places up to <paramref name="count"/> units on a golden-angle spiral around center,
        /// each nudged to the nearest cell it may stand on. Returns how many were placed.
        /// </summary>
        public static int Spawn(DefenderKind kind, float2 center, int count, float spread, float leash, bool drop,
            NativeArray<byte> terrain, NativeArray<int> cellSegment, int w, int h, DynamicBuffer<DefenderElement> outUnits)
        {
            int placed = 0;
            for (int k = 0; k < count; k++)
            {
                float a = k * 2.39996f;
                float d = spread * math.sqrt((k + 0.5f) / math.max(1, count));
                float2 p = center + new float2(math.cos(a), math.sin(a)) * d;
                if (!Nearest(kind, p, 3, terrain, cellSegment, w, h, out float2 at)) continue;
                outUnits.Add(Make(kind, at, leash, drop));
                placed++;
            }
            return placed;
        }

        public static bool Nearest(DefenderKind kind, float2 p, int search, NativeArray<byte> terrain, NativeArray<int> cellSegment,
            int w, int h, out float2 at)
        {
            int2 c = (int2)math.floor(p);
            at = p;
            float best = float.MaxValue;
            bool found = false;
            for (int z = c.y - search; z <= c.y + search; z++)
            for (int x = c.x - search; x <= c.x + search; x++)
            {
                if (!CanStand(kind, terrain, cellSegment, w, h, new int2(x, z))) continue;
                float2 q = new float2(x + 0.5f, z + 0.5f);
                float dd = math.distancesq(q, p);
                if (dd < best) { best = dd; at = q; found = true; }
            }
            return found;
        }

        public static int CountWater(NativeArray<byte> terrain)
        {
            int n = 0;
            for (int i = 0; i < terrain.Length; i++) if (terrain[i] == (byte)CellType.Water) n++;
            return n;
        }

        /// <summary>The army after <c>ArmyRound</c>: squads at every standing barricade and shelter.</summary>
        public static int SpawnArmy(NativeArray<WallSegment> segments, NativeArray<byte> terrain, NativeArray<int> cellSegment,
            int w, int h, DynamicBuffer<DefenderElement> outUnits)
        {
            int total = 0;
            for (int pass = 0; pass < 2; pass++)
            for (int i = 0; i < segments.Length && total < ArmyMax; i++)
            {
                var s = segments[i];
                if (!s.Blocks) continue;
                // shelters first: a commander guards the civilians before the streets
                bool shelter = s.Kind == SegmentKind.SafeZone;
                if (pass == 0 ? !shelter : s.Kind != SegmentKind.Barricade) continue;
                int n = math.min(shelter ? ArmyPerShelter : ArmyPerBarricade, ArmyMax - total);
                float spread = math.cmax(s.Max - s.Min) * 0.5f + 3f;
                total += Spawn(DefenderKind.Soldier, s.Center, n, spread, ArmyLeash, false, terrain, cellSegment, w, h, outUnits);
            }
            return total;
        }

        /// <summary>
        /// Picks one unit call, or none. Charges: x = paratroopers, y = police, z = helicopters, w = boats.
        /// Human order: arm the civilians when a shelter is hit, drop troops into a breach,
        /// helicopters on the main mass, boats where the horde walks along the water.
        /// </summary>
        public static DefenseAbilityType Decide(NativeArray<int> density, int w, int h, NativeArray<byte> terrain,
            NativeArray<WallSegment> segments, int4 charges, NativeList<PendingStrike> outStrikes)
        {
            if (math.all(charges <= 0)) return DefenseAbilityType.None;
            bool desperate = Bombardment.Desperate(segments);
            var sat = Bombardment.Sat(density, w, h, Allocator.Temp);
            var picked = Pick(density, sat, w, h, terrain, segments, charges, desperate, outStrikes);
            sat.Dispose();
            return picked;
        }

        private static DefenseAbilityType Pick(NativeArray<int> density, NativeArray<int> sat, int w, int h, NativeArray<byte> terrain,
            NativeArray<WallSegment> segments, int4 charges, bool desperate, NativeList<PendingStrike> outStrikes)
        {
            // 1) police: the shelter under attack arms its civilians
            int hit = MostHitShelter(segments);
            if (charges.y > 0 && hit >= 0 && segments[hit].Occupants > 0)
            {
                outStrikes.Add(Strike(DefenseAbilityType.ArmedPolice, segments[hit].Center, 4f, PoliceDelay, hit));
                return DefenseAbilityType.ArmedPolice;
            }

            // 2) paratroopers: into the worst breach, between it and the nearest shelter
            if (charges.x > 0)
            {
                int breach = -1, breachCrowd = Bombardment.Threshold(ParaMinCrowdAtBreach, charges.x, desperate) - 1;
                for (int i = 0; i < segments.Length; i++)
                {
                    var s = segments[i];
                    if (s.Kind != SegmentKind.Barricade || s.Destroyed == 0) continue;
                    int c = Bombardment.BoxSum(sat, w, h, (int)s.Center.x, (int)s.Center.y, 8);
                    if (c > breachCrowd) { breachCrowd = c; breach = i; }
                }
                if (breach >= 0 || hit >= 0)
                {
                    float2 from = breach >= 0 ? segments[breach].Center : segments[hit].Center;
                    int shelter = hit >= 0 ? hit : NearestShelter(segments, from);
                    float2 drop = from;
                    if (shelter >= 0)
                    {
                        float2 home = segments[shelter].Center;
                        float2 dir = math.normalizesafe(from - home);
                        float dist = math.distance(from, home);
                        drop = home + dir * math.min(dist * 0.5f, 12f) + dir * 4f;
                    }
                    outStrikes.Add(Strike(DefenseAbilityType.Paratroopers, drop, ParatrooperSpread, ParadropDelay, shelter));
                    return DefenseAbilityType.Paratroopers;
                }
            }

            // 3) helicopters over the main mass
            if (charges.z > 0 && Bombardment.BestClump(sat, w, h, 9, out float2 mass, out int massCount) &&
                massCount >= Bombardment.Threshold(HelicopterMinMass, charges.z, desperate))
            {
                mass = Bombardment.Centroid(density, w, h, mass, 9);
                outStrikes.Add(Strike(DefenseAbilityType.Helicopters, mass, 6f, HelicopterDelay, -1));
                return DefenseAbilityType.Helicopters;
            }

            // 4) gunboats where the crowd is next to the water
            if (charges.w > 0 && terrain.Length == w * h && BestShore(sat, terrain, w, h, out float2 water, out int shoreCrowd) &&
                shoreCrowd >= Bombardment.Threshold(BoatMinCrowd, charges.w, desperate))
            {
                outStrikes.Add(Strike(DefenseAbilityType.Gunboats, water, 3f, BoatDelay, -1));
                return DefenseAbilityType.Gunboats;
            }
            return DefenseAbilityType.None;
        }

        /// <summary>Water cell with the most units within <see cref="BoatReach"/>.</summary>
        public static bool BestShore(NativeArray<int> sat, NativeArray<byte> terrain, int w, int h, out float2 at, out int count)
        {
            at = default;
            count = 0;
            int r = (int)BoatReach;
            for (int z = 0; z < h; z += 2)
            for (int x = 0; x < w; x += 2)
            {
                if (terrain[z * w + x] != (byte)CellType.Water) continue;
                int s = Bombardment.BoxSum(sat, w, h, x, z, r);
                if (s > count) { count = s; at = new float2(x + 0.5f, z + 0.5f); }
            }
            return count > 0;
        }

        private static int MostHitShelter(NativeArray<WallSegment> segments)
        {
            int best = -1;
            float bestP = 0f;
            for (int i = 0; i < segments.Length; i++)
            {
                var s = segments[i];
                if (s.Kind != SegmentKind.SafeZone || !s.Blocks) continue;
                float p = s.AttackersNow * 10f + s.Pressure;
                if ((s.AttackersNow > 0 || s.Pressure > 20f) && p > bestP) { bestP = p; best = i; }
            }
            return best;
        }

        private static int NearestShelter(NativeArray<WallSegment> segments, float2 from)
        {
            int best = -1;
            float bestD = float.MaxValue;
            for (int i = 0; i < segments.Length; i++)
            {
                var s = segments[i];
                if (s.Kind != SegmentKind.SafeZone || !s.Blocks) continue;
                float d = math.distancesq(s.Center, from);
                if (d < bestD) { bestD = d; best = i; }
            }
            return best;
        }

        private static PendingStrike Strike(DefenseAbilityType type, float2 center, float radius, float delay, int segment)
        {
            return new PendingStrike { Type = type, Center = center, Radius = radius, Delay = delay, TotalDelay = delay, Segment = segment };
        }

        /// <summary>Runs a unit call when its telegraph ends. Returns the number of units that arrived.</summary>
        public static int Execute(in PendingStrike s, NativeArray<WallSegment> segments, NativeArray<byte> terrain,
            NativeArray<int> cellSegment, int w, int h, DynamicBuffer<DefenderElement> outUnits)
        {
            switch (s.Type)
            {
                case DefenseAbilityType.Paratroopers:
                    return Spawn(DefenderKind.Soldier, s.Center, ParatrooperCount, ParatrooperSpread, ParatrooperLeash, true,
                        terrain, cellSegment, w, h, outUnits);
                case DefenseAbilityType.ArmedPolice:
                {
                    int occupants = s.Segment >= 0 && s.Segment < segments.Length ? segments[s.Segment].Occupants : 0;
                    int n = math.clamp(occupants / 3, 4, PoliceMax);
                    float spread = s.Segment >= 0 && s.Segment < segments.Length
                        ? math.cmax(segments[s.Segment].Max - segments[s.Segment].Min) * 0.5f + 2f : 4f;
                    return Spawn(DefenderKind.Police, s.Center, n, spread, PoliceLeash, false, terrain, cellSegment, w, h, outUnits);
                }
                case DefenseAbilityType.Helicopters:
                    for (int k = 0; k < HelicopterCount; k++)
                        outUnits.Add(Make(DefenderKind.Helicopter, s.Center + new float2(k * 4f - 2f, -10f), 0f));
                    return HelicopterCount;
                case DefenseAbilityType.Gunboats:
                    return Spawn(DefenderKind.Boat, s.Center, BoatCount, 3f, 0f, false, terrain, cellSegment, w, h, outUnits);
            }
            return 0;
        }
    }
}
