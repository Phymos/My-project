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
            var d = plan.District;
            var barricaded = new HashSet<int>();
            foreach (var s in plan.Structures.Where(s => s.Kind == SegmentKind.Barricade))
                foreach (int c in s.Cells)
                {
                    Assert.AreEqual((byte)CellType.Road, t[c], "barricades stand on streets");
                    Assert.IsTrue(d.OnBorder(c % N, c / N), "barricades sit on the district border");
                    barricaded.Add(c);
                }
            for (int z = d.ZMin; z < d.ZMax; z++)
                for (int x = d.XMin; x < d.XMax; x++)
                    if (d.OnBorder(x, z) && CellTypes.IsWalkable((CellType)t[z * N + x]))
                        Assert.IsTrue(barricaded.Contains(z * N + x), $"border street cell ({x},{z}) is sealed");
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
        public void Planner_MemoryIsMentioned()
        {
            StreetGrid(out var t, out var ids, out var h);
            var south = new int[8]; south[6] = 5;
            var plan = CityDefensePlanner.Plan(t, ids, h, N, N, 1, GameConfig.Default, south);
            Assert.IsTrue(plan.Reasons.Any(r => r.Contains("Hafıza")), "the AI explains it remembered");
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
            Debug.Log($"[MapReport] planner320 ms={sw.ElapsedMilliseconds} zones={plan.SafeZones} structures={plan.Structures.Count}");
            Assert.AreEqual(CityDefensePlanner.ShelterCount(5), plan.SafeZones);
            Assert.Less(sw.ElapsedMilliseconds, 1000);
        }
    }
}
