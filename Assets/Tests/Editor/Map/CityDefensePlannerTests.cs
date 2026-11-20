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
        public void Planner_PicksOneSafeZone_InsideBudget()
        {
            StreetGrid(out var t, out var ids, out var h);
            var cfg = GameConfig.Default;
            var plan = CityDefensePlanner.Plan(t, ids, h, N, N, 1, cfg, null);

            Assert.AreEqual(1, plan.SafeZones);
            var safe = plan.Structures.Single(s => s.Kind == SegmentKind.SafeZone);
            Assert.Greater(safe.Cells.Count, 50, "a whole block becomes the safe zone");
            Assert.LessOrEqual(Vector2.Distance(new Vector2(safe.Center.x, safe.Center.y), new Vector2(N / 2f, N / 2f)), 20f,
                "the tall central block wins");
            Assert.LessOrEqual(plan.BudgetUsed, plan.Budget + 0.01f);
            Assert.IsNotEmpty(plan.Reasons);
        }

        [Test]
        public void Planner_BarricadesNarrowStreets_AndGarrisonsSeeTraffic()
        {
            StreetGrid(out var t, out var ids, out var h);
            var plan = CityDefensePlanner.Plan(t, ids, h, N, N, 1, GameConfig.Default, null);

            var barricades = plan.Structures.Where(s => s.Kind == SegmentKind.Barricade).ToList();
            Assert.IsNotEmpty(barricades, "3-wide streets are chokepoints");
            foreach (var b in barricades)
            {
                Assert.LessOrEqual(b.Cells.Count, CityDefensePlanner.MaxBarricadeWidth * 2);
                foreach (int c in b.Cells) Assert.AreEqual((byte)CellType.Road, t[c], "barricades stand on streets");
            }
            var garrisons = plan.Structures.Where(s => s.Kind == SegmentKind.Garrison).ToList();
            Assert.IsNotEmpty(garrisons);
            foreach (var g in garrisons) Assert.Greater(g.Archers, 0);
        }

        [Test]
        public void Planner_MoreSafeZonesInLaterWaves()
        {
            StreetGrid(out var t, out var ids, out var h);
            Assert.AreEqual(1, CityDefensePlanner.Plan(t, ids, h, N, N, 1, GameConfig.Default, null).SafeZones);
            Assert.AreEqual(2, CityDefensePlanner.Plan(t, ids, h, N, N, 3, GameConfig.Default, null).SafeZones);
        }

        [Test]
        public void Planner_MemoryIsMentioned_AndShiftsBarricadesTowardsThatSide()
        {
            StreetGrid(out var t, out var ids, out var h);
            var south = new int[8]; south[6] = 5;   // came from the south
            var north = new int[8]; north[2] = 5;
            var ps = CityDefensePlanner.Plan(t, ids, h, N, N, 1, GameConfig.Default, south);
            var pn = CityDefensePlanner.Plan(t, ids, h, N, N, 1, GameConfig.Default, north);
            Assert.IsTrue(ps.Reasons.Any(r => r.Contains("Hafıza")), "the AI explains it remembered");

            float MeanZ(DefensePlan p) => p.Structures.Where(s => s.Kind != SegmentKind.SafeZone).Select(s => s.Center.y).DefaultIfEmpty(N / 2f).Average();
            Assert.Less(MeanZ(ps), MeanZ(pn), "defense leans towards the remembered direction");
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
            Assert.AreEqual(3, plan.SafeZones);
            Assert.Less(sw.ElapsedMilliseconds, 1000);
        }
    }
}
