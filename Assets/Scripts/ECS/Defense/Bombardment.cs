using Unity.Collections;
using Unity.Mathematics;

namespace HordeSimulator.ECS
{
    /// <summary>
    /// City bombardments (İş 4c): air bomb, fire bombardment, artillery barrage.
    /// Every one is telegraphed first (a ring on the ground), then hits. Charges are per round.
    ///
    /// The AI uses them like a human commander would:
    ///  - waits for a worthwhile clump instead of firing at the first few units,
    ///  - keeps its last charge for a crisis (a shelter under attack) unless the target is huge,
    ///  - burns the street in front of a barricade the horde is stuck on (fire),
    ///  - saves the artillery for the main mass of the horde.
    /// Pure functions on plain arrays so they are testable without a world.
    /// </summary>
    public static class Bombardment
    {
        // air bomb: one heavy blast
        public const float BombRadius = 5f;
        public const float BombDamage = 80f;
        public const int BombCapacity = 300;
        public const float BombDelay = 2.5f;
        public const int BombMinClump = 45;

        // fire bombardment: a wide burning area that slows
        public const float FireRadius = 6f;
        public const float FireDps = 10f;
        public const float FireDuration = 8f;
        public const int FireCapacity = 200;
        public const float FireDelay = 2.0f;
        public const int FireMinAttackers = 8;

        // artillery: a barrage of shells over the main mass
        public const int ArtilleryShells = 6;
        public const float ArtilleryRadius = 3.5f;
        public const float ArtilleryDamage = 60f;
        public const int ArtilleryCapacity = 120;
        public const float ArtilleryDelay = 2.5f;
        public const float ArtilleryStagger = 0.45f;
        public const float ArtillerySpread = 9f;
        public const int ArtilleryMinMass = 150;

        /// <summary>Thresholds drop to this fraction when a shelter is under attack.</summary>
        public const float DesperateFactor = 0.45f;
        /// <summary>The last charge of a kind needs this much more than the normal threshold.</summary>
        public const float LastChargeFactor = 1.5f;

        /// <summary>Summed-area table of unit density, size (w+1)*(h+1).</summary>
        public static NativeArray<int> Sat(NativeArray<int> density, int w, int h, Allocator alloc)
        {
            int sw = w + 1;
            var sat = new NativeArray<int>(sw * (h + 1), alloc);
            for (int z = 0; z < h; z++)
            {
                int row = 0;
                for (int x = 0; x < w; x++)
                {
                    row += density[z * w + x];
                    sat[(z + 1) * sw + x + 1] = sat[z * sw + x + 1] + row;
                }
            }
            return sat;
        }

        /// <summary>Units in the square of half size r around cell (cx, cz).</summary>
        public static int BoxSum(NativeArray<int> sat, int w, int h, int cx, int cz, int r)
        {
            int sw = w + 1;
            int x0 = math.max(0, cx - r), z0 = math.max(0, cz - r);
            int x1 = math.min(w, cx + r + 1), z1 = math.min(h, cz + r + 1);
            if (x1 <= x0 || z1 <= z0) return 0;
            return sat[z1 * sw + x1] - sat[z0 * sw + x1] - sat[z1 * sw + x0] + sat[z0 * sw + x0];
        }

        /// <summary>The densest square of half size r anywhere on the map.</summary>
        public static bool BestClump(NativeArray<int> sat, int w, int h, int r, out float2 at, out int count)
        {
            at = default;
            count = 0;
            int step = math.max(1, r / 2);
            for (int z = r; z < h - r; z += step)
            for (int x = r; x < w - r; x += step)
            {
                int s = BoxSum(sat, w, h, x, z, r);
                if (s > count) { count = s; at = new float2(x + 0.5f, z + 0.5f); }
            }
            return count > 0;
        }

        /// <summary>Aim at the center of mass of the units inside the chosen square.</summary>
        public static float2 Centroid(NativeArray<int> density, int w, int h, float2 around, int r)
        {
            int cx = (int)around.x, cz = (int)around.y;
            float2 sum = 0f;
            int n = 0;
            for (int z = math.max(0, cz - r); z <= math.min(h - 1, cz + r); z++)
            for (int x = math.max(0, cx - r); x <= math.min(w - 1, cx + r); x++)
            {
                int d = density[z * w + x];
                if (d == 0) continue;
                sum += new float2(x + 0.5f, z + 0.5f) * d;
                n += d;
            }
            return n > 0 ? sum / n : around;
        }

        /// <summary>Densest square of half size r whose center is within reach of a point.</summary>
        public static bool BestClumpNear(NativeArray<int> sat, int w, int h, float2 near, float reach, int r,
            out float2 at, out int count)
        {
            at = near;
            count = 0;
            int cx = (int)near.x, cz = (int)near.y, rr = (int)math.ceil(reach);
            for (int z = cz - rr; z <= cz + rr; z++)
            for (int x = cx - rr; x <= cx + rr; x++)
            {
                if (x < 0 || z < 0 || x >= w || z >= h) continue;
                int s = BoxSum(sat, w, h, x, z, r);
                if (s > count) { count = s; at = new float2(x + 0.5f, z + 0.5f); }
            }
            return count > 0;
        }

        /// <summary>A shelter (the civilians) is being hit right now.</summary>
        public static bool Desperate(NativeArray<WallSegment> segments)
        {
            for (int i = 0; i < segments.Length; i++)
            {
                var s = segments[i];
                if (s.Kind == SegmentKind.SafeZone && s.Blocks && (s.AttackersNow > 0 || s.Pressure > 20f)) return true;
            }
            return false;
        }

        public static int Threshold(int normal, int chargesLeft, bool desperate)
        {
            float t = normal;
            if (desperate) t *= DesperateFactor;
            else if (chargesLeft == 1) t *= LastChargeFactor;
            return math.max(1, (int)math.round(t));
        }

        /// <summary>
        /// Picks one bombardment, or none. Order: artillery on the main mass, bomb on a clump,
        /// fire on the street in front of a held barricade / shelter.
        /// Charges: x = bomb, y = fire, z = artillery. Adds the telegraphed strikes to <paramref name="outStrikes"/>.
        /// </summary>
        public static DefenseAbilityType Decide(NativeArray<int> density, int w, int h, NativeArray<WallSegment> segments,
            NativeArray<DamageZone> zones, int3 charges, NativeList<PendingStrike> outStrikes)
        {
            if (math.all(charges <= 0)) return DefenseAbilityType.None;
            bool desperate = Desperate(segments);
            var sat = Sat(density, w, h, Allocator.Temp);
            var picked = Pick(density, sat, w, h, segments, zones, charges, desperate, outStrikes);
            sat.Dispose();
            return picked;
        }

        private static DefenseAbilityType Pick(NativeArray<int> density, NativeArray<int> sat, int w, int h, NativeArray<WallSegment> segments,
            NativeArray<DamageZone> zones, int3 charges, bool desperate, NativeList<PendingStrike> outStrikes)
        {
            {
                // 1) artillery: only for the real mass of the horde
                if (charges.z > 0 &&
                    BestClump(sat, w, h, (int)ArtillerySpread, out float2 mass, out int massCount) &&
                    massCount >= Threshold(ArtilleryMinMass, charges.z, desperate))
                {
                    mass = Centroid(density, w, h, mass, (int)ArtillerySpread);
                    for (int k = 0; k < ArtilleryShells; k++)
                    {
                        // golden-angle spiral: shells cover the area, nothing random
                        float a = k * 2.39996f;
                        float d = ArtillerySpread * 0.75f * math.sqrt((k + 0.5f) / ArtilleryShells);
                        float2 p = mass + new float2(math.cos(a), math.sin(a)) * d;
                        float delay = ArtilleryDelay + k * ArtilleryStagger;
                        outStrikes.Add(new PendingStrike
                        {
                            Type = DefenseAbilityType.Artillery, Center = p, Radius = ArtilleryRadius,
                            Delay = delay, TotalDelay = delay, Segment = k
                        });
                    }
                    return DefenseAbilityType.Artillery;
                }

                // 2) air bomb on the densest clump
                if (charges.x > 0 &&
                    BestClump(sat, w, h, (int)BombRadius, out float2 clump, out int clumpCount) &&
                    clumpCount >= Threshold(BombMinClump, charges.x, desperate))
                {
                    clump = Centroid(density, w, h, clump, (int)BombRadius);
                    outStrikes.Add(new PendingStrike
                    {
                        Type = DefenseAbilityType.AirBomb, Center = clump, Radius = BombRadius,
                        Delay = BombDelay, TotalDelay = BombDelay, Segment = -1
                    });
                    return DefenseAbilityType.AirBomb;
                }

                // 3) fire on the crowd stuck at a barricade / shelter
                if (charges.y > 0)
                {
                    int best = -1, bestAttackers = Threshold(FireMinAttackers, charges.y, desperate) - 1;
                    for (int i = 0; i < segments.Length; i++)
                    {
                        var s = segments[i];
                        if (!s.Blocks || (s.Kind != SegmentKind.Barricade && s.Kind != SegmentKind.SafeZone)) continue;
                        // shelters first when they are hit: a human protects the civilians
                        int a = s.AttackersNow + (s.Kind == SegmentKind.SafeZone ? 4 : 0);
                        if (s.AttackersNow > 0 && a > bestAttackers) { bestAttackers = a; best = i; }
                    }
                    if (best >= 0)
                    {
                        var s = segments[best];
                        float reach = math.cmax(s.Max - s.Min) * 0.5f + 4f;
                        BestClumpNear(sat, w, h, s.Center, reach, 2, out float2 crowd, out _);
                        crowd = Centroid(density, w, h, crowd, 2);
                        if (!Burning(zones, crowd))
                        {
                            outStrikes.Add(new PendingStrike
                            {
                                Type = DefenseAbilityType.FireBomb, Center = crowd, Radius = FireRadius,
                                Delay = FireDelay, TotalDelay = FireDelay, Segment = best
                            });
                            return DefenseAbilityType.FireBomb;
                        }
                    }
                }
                return DefenseAbilityType.None;
            }
        }

        private static bool Burning(NativeArray<DamageZone> zones, float2 at)
        {
            for (int i = 0; i < zones.Length; i++)
                if (zones[i].Duration > 0f && math.distancesq(zones[i].Center, at) < FireRadius * FireRadius) return true;
            return false;
        }

        public static DamageZone Zone(in PendingStrike s)
        {
            return s.Type switch
            {
                DefenseAbilityType.AirBomb => new DamageZone
                    { Center = s.Center, Radius = s.Radius, Damage = BombDamage, Capacity = BombCapacity, Source = (byte)s.Type },
                DefenseAbilityType.FireBomb => new DamageZone
                {
                    Center = s.Center, Radius = s.Radius, Dps = FireDps, Duration = FireDuration,
                    SlowSeconds = 1.5f, Capacity = FireCapacity, Source = (byte)s.Type
                },
                _ => new DamageZone
                    { Center = s.Center, Radius = s.Radius, Damage = ArtilleryDamage, Capacity = ArtilleryCapacity, Source = (byte)s.Type }
            };
        }
    }
}
