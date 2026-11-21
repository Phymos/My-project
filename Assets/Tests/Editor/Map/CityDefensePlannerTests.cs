using System.Collections.Generic;
using System.Linq;
using HordeSimulator.ECS;
using HordeSimulator.Map;
using NUnit.Framework;
using UnityEngine;

namespace HordeSimulator.Tests
{
    /// <summary>City defense AI (İş 2) on hand-built maps and one real city.</summary>
    public class CityDefensePlannerTests
    {
        private const int N = 96;

        /// <summary>
        /// Street grid: 3-wide roads every 16 cells, building blocks in between (each block one building).
        /// The central block is one big building (the natural safe zone).
        /// </summary>
        private static void StreetGrid(out byte[] t, out int[] ids, out float[] heights)
        {
            t = new byte[N * N];
            ids = new int[N * N];
            int next = 0;
            var blockId = new System.Collections.Generic.Dictionary<int, int>();
            for (int z = 0; z < N; z++)
            for (int x = 0; x < N; x++)
            {
                int i = z * N + x;
                bool road = x % 16 < 3 || z % 16 < 3;
                if (road) { t[i] = (byte)CellType.Road; ids[i] = -1; continue; }
                int key = (z / 16) * 100 + x / 16;
                if (!blockId.TryGetValue(key, out int id)) blockId[key] = id = next++;
                t[i] = (byte)CellType.Building;
                ids[i] = id;
            }
            heights = Enumerable.Repeat(9f, next).ToArray();
            heights[blockId[(N / 2 / 16) * 100 + N / 2 / 16]] = 30f; // central block is tall
        }

        [Test]
        public void Planner_FortifiesADistrict_WithShelters_InsideBudget()
        {
            StreetGrid(out var t, out var ids, out var h);
            var plan = CityDefensePlanner.Plan(t, ids, h, N, N, 1, GameConfig.Default, null);

            Assert.IsFalse(plan.IsEmpty);
            var d = plan.District;
            Assert.GreaterOrEqual(d.Width, 24, "a district, not a single building");
            Assert.GreaterOrEqual(plan.DistrictBuildings.Count, CityDefensePlanner.MinDistrictBuildings);
            var shelters = plan.Structures.Where(s => s.Kind == SegmentKind.SafeZone).ToList();
            Assert.AreEqual(CityDefensePlanner.ShelterCount(1), shelters.Count);
            foreach (var s in shelters)
            {
                Assert.IsTrue(plan.DistrictBuildings.Contains(s.BuildingId), "shelters are district buildings");
                Assert.IsTrue(d.Contains((int)s.Center.x, (int)s.Center.y));
            }
            Assert.LessOrEqual(plan.BudgetUsed, plan.Budget + 0.01f);
            Assert.IsNotEmpty(plan.Reasons);
        }

        [Test]
        public void Planner_SealsEveryEntranceOfTheDistrict()
        {
            StreetGrid(out var t, out var ids, out var h);
            var plan = CityDefensePlanner.Plan(t, ids, h, N, N, 1, GameConfig.Default, null);
            AssertSealed(t, plan);
        }

        /// <summary>Barricades stand on district streets, and no street path from outside reaches the inside without crossing one.</summary>
        private static void AssertSealed(byte[] t, DefensePlan plan, int n = N)
        {
            var barricaded = new HashSet<int>();
            foreach (var s in plan.Structures.Where(s => s.Kind == SegmentKind.Barricade))
                foreach (int c in s.Cells)
                {
                    Assert.IsTrue(CellTypes.IsWalkable((CellType)t[c]), "barricades stand on streets");
                    Assert.IsTrue(plan.InDistrict(c % n, c / n), "barricades sit inside the district, on its edge");
                    barricaded.Add(c);
                }
            Assert.IsNotEmpty(barricaded);

            // flood from every outside street (8 directions, no corner cutting) avoiding barricades
            var seen = new bool[n * n];
            var queue = new Queue<int>();
            for (int i = 0; i < n * n; i++)
                if (CellTypes.IsWalkable((CellType)t[i]) && !plan.InDistrict(i % n, i / n)) { seen[i] = true; queue.Enqueue(i); }
            int inside = 0;
            while (queue.Count > 0)
            {
                int i = queue.Dequeue(), x = i % n, z = i / n;
                if (plan.InDistrict(x, z)) inside++;
                for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = x + dx, nz = z + dz;
                    if ((dx == 0 && dz == 0) || nx < 0 || nz < 0 || nx >= n || nz >= n) continue;
                    int j = nz * n + nx;
                    bool Open(int k) => CellTypes.IsWalkable((CellType)t[k]) && !barricaded.Contains(k);
                    if (seen[j] || !Open(j)) continue;
                    if (dx != 0 && dz != 0 && (!Open(z * n + nx) || !Open(nz * n + x))) continue;
                    seen[j] = true;
                    queue.Enqueue(j);
                }
            }
            Assert.AreEqual(0, inside, "no way into the district around the barricades");
        }

        [Test]
        public void Planner_DistrictFollowsTheStreets_NotASquare()
        {
            StreetGrid(out var t, out var ids, out var h);
            var plan = CityDefensePlanner.Plan(t, ids, h, N, N, 1, GameConfig.Default, null);
            var d = plan.District;
            int outside = 0;
            for (int z = d.ZMin; z < d.ZMax; z++)
                for (int x = d.XMin; x < d.XMax; x++)
                    if (!plan.InDistrict(x, z)) outside++;
            Assert.Greater(outside, 0, "the district's shape follows its streets, it doesn't fill its bounding square");
            Assert.Greater(plan.DistrictBuildings.Count, CityDefensePlanner.MinDistrictBuildings - 1);
        }

        [Test]
        public void Planner_Kadikoy_DistrictIsSealed()
        {
            var e = BundledMaps.List().First(x => x.Id == "kadikoy");
            var city = MapRasterizer.Rasterize(OsmParser.Parse(BundledMaps.LoadJson(e.Id)), e.Lat, e.Lon);
            var plan = CityDefensePlanner.Plan(city.Cells, city.BuildingByCell, city.Buildings.Select(b => b.HeightMeters).ToArray(),
                city.Size, city.Size, 5, GameConfig.Default, null);
            Assert.IsFalse(plan.IsEmpty);
            Assert.AreEqual(city.Size, plan.MaskWidth);
            AssertSealed(city.Cells, plan, city.Size);
            var w1 = CityDefensePlanner.Plan(city.Cells, city.BuildingByCell, city.Buildings.Select(b => b.HeightMeters).ToArray(),
                city.Size, city.Size, 1, GameConfig.Default, null);
            Debug.Log("[MapReport] kadikoyWave1 " + string.Join(" | ", w1.Reasons));
        }

        [Test]
        public void Planner_Wave5_FortifiesASecondDistrict()
        {
            StreetGrid320(out var t, out var ids, out var h);
            var plan = CityDefensePlanner.Plan(t, ids, h, 320, 320, 5, GameConfig.Default, null);
            Assert.AreEqual(2, plan.Districts.Count, "two districts from wave 5");
            var a = plan.Districts[0];
            var b = plan.Districts[1];
            Assert.IsFalse(a.XMin < b.XMax && b.XMin < a.XMax && a.ZMin < b.ZMax && b.ZMin < a.ZMax, "they don't overlap");
            Assert.AreEqual(CityDefensePlanner.ShelterCount(5), plan.SafeZones, "the shelters are shared between them");
            Assert.LessOrEqual(plan.BudgetUsed, plan.Budget + 0.01f);
            Assert.IsTrue(plan.Reasons.Any(r => r.Contains("İkinci")));

            var wave1 = CityDefensePlanner.Plan(t, ids, h, 320, 320, 1, GameConfig.Default, null);
            Assert.AreEqual(1, wave1.Districts.Count, "one district before wave 5");
        }

        private static void StreetGrid320(out byte[] t, out int[] ids, out float[] heights)
        {
            const int M = 320;
            t = new byte[M * M];
            ids = new int[M * M];
            int next = 0;
            var blockId = new Dictionary<int, int>();
            for (int z = 0; z < M; z++)
            for (int x = 0; x < M; x++)
            {
                int i = z * M + x;
                if (x % 16 < 3 || z % 16 < 3) { t[i] = (byte)CellType.Road; ids[i] = -1; continue; }
                int key = (z / 16) * 100 + x / 16;
                if (!blockId.TryGetValue(key, out int id)) blockId[key] = id = next++;
                t[i] = (byte)CellType.Building;
                ids[i] = id;
            }
            heights = Enumerable.Repeat(9f, next).ToArray();
        }

        [Test]
        public void Planner_GarrisonsGuardTheApproaches()
        {
            StreetGrid(out var t, out var ids, out var h);
            var plan = CityDefensePlanner.Plan(t, ids, h, N, N, 1, GameConfig.Default, null);
            var garrisons = plan.Structures.Where(s => s.Kind == SegmentKind.Garrison).ToList();
            Assert.IsNotEmpty(garrisons);
            var d = plan.District;
            foreach (var g in garrisons)
            {
                Assert.Greater(g.Archers, 0);
                Assert.IsTrue(g.Center.x > d.XMin - 12 && g.Center.x < d.XMax + 12 && g.Center.y > d.ZMin - 12 && g.Center.y < d.ZMax + 12,
                    "archers stay near the district");
            }
        }

        [Test]
        public void Planner_Seed_VariesThePlace_SeedZeroIsDeterministic()
        {
            StreetGrid(out var t, out var ids, out var h);
            var a = CityDefensePlanner.Plan(t, ids, h, N, N, 1, GameConfig.Default, null).District.Center;
            var b = CityDefensePlanner.Plan(t, ids, h, N, N, 1, GameConfig.Default, null).District.Center;
            Assert.AreEqual(a, b, "seed 0 always picks the best plan");

            var places = new HashSet<Vector2>();
            for (int seed = 1; seed <= 20; seed++)
            {
                var c = CityDefensePlanner.Plan(t, ids, h, N, N, 1, GameConfig.Default, null, seed).District.Center;
                places.Add(new Vector2(c.x, c.y));
            }
            Assert.Greater(places.Count, 1, "different runs defend different places");
        }

        [Test]
        public void Planner_MemoryDoesNotMovePlacement()
        {
            StreetGrid(out var t, out var ids, out var h);
            var south = new int[8]; south[6] = 5;
            var a = CityDefensePlanner.Plan(t, ids, h, N, N, 1, GameConfig.Default, null);
            var b = CityDefensePlanner.Plan(t, ids, h, N, N, 1, GameConfig.Default, south);
            CollectionAssert.AreEqual(
                a.Structures.Where(s => s.Kind == SegmentKind.Garrison).Select(s => s.BuildingId).ToArray(),
                b.Structures.Where(s => s.Kind == SegmentKind.Garrison).Select(s => s.BuildingId).ToArray(),
                "the horde changing sides must not fool the AI");
        }

        private static void AssertEntrancesWatched(DefensePlan plan, bool[] fallen = null)
        {
            float r2 = GameConfig.Default.TowerRange * GameConfig.Default.TowerRange;
            var watchers = plan.Structures.Select((s, k) => (s, k))
                .Where(p => p.s.Kind == SegmentKind.Garrison && (fallen == null || p.k >= fallen.Length || !fallen[p.k]))
                .Select(p => p.s.Center).ToList();
            foreach (var e in plan.Structures.Where(s => s.Kind == SegmentKind.Barricade))
                Assert.IsTrue(watchers.Any(w => Unity.Mathematics.math.distancesq(w, e.Center) <= r2),
                    $"entrance at {e.Center} is watched by a garrison");
        }

        [Test]
        public void Planner_EveryEntranceIsWatched()
        {
            StreetGrid(out var t, out var ids, out var h);
            var plan = CityDefensePlanner.Plan(t, ids, h, N, N, 1, GameConfig.Default, null);
            AssertEntrancesWatched(plan);
            Assert.IsTrue(plan.Reasons.Any(r => r.Contains("giriş görüş altında")));
        }

        [Test]
        public void Planner_HoldsTheBridge()
        {
            // street grid cut by a river (z 100..107), one 3-wide bridge at x 48..50
            const int M = 160;
            var t = new byte[M * M];
            var ids = new int[M * M];
            int next = 0;
            var blockId = new Dictionary<int, int>();
            for (int z = 0; z < M; z++)
            for (int x = 0; x < M; x++)
            {
                int i = z * M + x;
                ids[i] = -1;
                if (z >= 100 && z < 108) { t[i] = (byte)(x >= 48 && x < 51 ? CellType.Bridge : CellType.Water); continue; }
                bool ring = x < 2 || z < 2 || x >= M - 2 || z >= M - 2; // a ring road: every edge entry is a street
                if (ring || x % 16 < 3 || z % 16 < 3) { t[i] = (byte)CellType.Road; continue; }
                int key = (z / 16) * 100 + x / 16;
                if (!blockId.TryGetValue(key, out int id)) blockId[key] = id = next++;
                t[i] = (byte)CellType.Building;
                ids[i] = id;
            }
            var h = Enumerable.Repeat(9f, next).ToArray();
            var plan = CityDefensePlanner.Plan(t, ids, h, M, M, 1, GameConfig.Default, null);
            Assert.IsFalse(plan.IsEmpty);
            Assert.IsTrue(plan.Reasons.Any(r => r.Contains("köprü")), "the only bridge is a chokepoint: " + string.Join(" | ", plan.Reasons));
        }

        [Test]
        public void Reinforce_FillsHoles_AndOpensASecondDistrictFromRound5()
        {
            StreetGrid320(out var t, out var ids, out var h);
            var plan = CityDefensePlanner.Plan(t, ids, h, 320, 320, 1, GameConfig.Default, null);
            Assert.AreEqual(1, plan.Districts.Count);

            // round 2: every garrison fell
            var fallen = plan.Structures.Select(s => s.Kind == SegmentKind.Garrison).ToArray();
            int from = CityDefensePlanner.Reinforce(plan, t, ids, h, 320, 320, 2, GameConfig.Default, fallen);
            var added = plan.Structures.Skip(from).ToList();
            Assert.IsNotEmpty(added, "the AI replaces lost garrisons");
            Assert.IsTrue(added.All(s => s.Kind == SegmentKind.Garrison));
            var fallenIds = new HashSet<int>(plan.Structures.Take(from).Where(s => s.Kind == SegmentKind.Garrison).Select(s => s.BuildingId));
            Assert.IsFalse(added.Any(s => fallenIds.Contains(s.BuildingId)), "rubble is not reused");
            Assert.LessOrEqual(plan.BudgetUsed, plan.Budget + 0.01f);
            Assert.IsTrue(plan.Reasons.Any(r => r.Contains("Tur 2 takviyesi")));

            // round 5: a second district
            var none = new bool[plan.Structures.Count];
            from = CityDefensePlanner.Reinforce(plan, t, ids, h, 320, 320, 5, GameConfig.Default, none);
            Assert.AreEqual(2, plan.Districts.Count, "a fallback district from round 5");
            Assert.AreEqual(2, plan.Structures.Skip(from).Count(s => s.Kind == SegmentKind.SafeZone));
            AssertSealed(t, plan, 320);
        }

        [Test]
        public void Planner_Kadikoy320_UnderASecond()
        {
            var e = BundledMaps.List().First(x => x.Id == "kadikoy");
            var city = MapRasterizer.Rasterize(OsmParser.Parse(BundledMaps.LoadJson(e.Id)), e.Lat, e.Lon);
            var ids = city.BuildingByCell;
            var h = city.Buildings.Select(b => b.HeightMeters).ToArray();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var plan = CityDefensePlanner.Plan(city.Cells, ids, h, city.Size, city.Size, 5, GameConfig.Default, null);
            sw.Stop();
            Debug.Log($"[MapReport] planner320 ms={sw.ElapsedMilliseconds} districts={plan.Districts.Count} zones={plan.SafeZones} structures={plan.Structures.Count} reasons={string.Join(" | ", plan.Reasons)}");
            Assert.AreEqual(CityDefensePlanner.ShelterCount(5), plan.SafeZones);
            Assert.Less(sw.ElapsedMilliseconds, 1000);
        }
    }
}
