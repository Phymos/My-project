using System.Globalization;
using System.Linq;
using HordeSimulator.ECS;
using HordeSimulator.Map;
using NUnit.Framework;
using UnityEngine;

namespace HordeSimulator.Tests
{
    public class DefenseSiteTests
    {
        const int Size = 320;
        const int Window = 160;

        static CityMap NewMap(CellType fill)
        {
            var m = new CityMap(Size, 2.5f, 0, 0);
            for (int i = 0; i < m.Cells.Length; i++) m.Cells[i] = (byte)fill;
            return m;
        }

        static void Fill(CityMap m, int x0, int z0, int x1, int z1, CellType t)
        {
            for (int z = z0; z <= z1; z++)
                for (int x = x0; x <= x1; x++)
                    m.Cells[m.Index(x, z)] = (byte)t;
        }

        static void AddBuilding(CityMap m, int x0, int z0, int w, int h)
        {
            var b = new BuildingInfo { Id = m.Buildings.Count, Bounds = new RectInt(x0, z0, w, h), CellCount = w * h };
            m.Buildings.Add(b);
        }

        static RectInt Footprint(Vector2Int site)
        {
            var f = CastleLayout.FootprintRelative;
            return new RectInt(site.x + f.x, site.y + f.y, f.width, f.height);
        }

        [Test]
        public void FootprintRelative_IsCastleBoundingBox()
        {
            var f = CastleLayout.FootprintRelative;
            Assert.AreEqual(-24, f.xMin);
            Assert.AreEqual(-21, f.yMin);
            Assert.AreEqual(49, f.width);
            Assert.AreEqual(35, f.height);
        }

        [Test]
        public void Site_AvoidsWater()
        {
            var m = NewMap(CellType.Ground);
            Fill(m, 0, 0, 159, Size - 1, CellType.Water);
            for (int z = 0; z < Size; z++)
                for (int x = 160; x < Size; x++)
                    m.Cells[m.Index(x, z)] = (byte)((x % 8 < 3 || z % 8 < 3) ? CellType.Road : CellType.Building);

            var site = DefenseSiteSelector.Select(m, Window);
            Assert.IsTrue(site.HasValue);
            var f = Footprint(site.Value);
            int water = 0;
            for (int z = f.yMin; z < f.yMax; z++)
                for (int x = f.xMin; x < f.xMax; x++)
                    if (m.Get(x, z) == CellType.Water) water++;
            Assert.AreEqual(0, water, "ayak izinde su olmamali");
            Assert.AreNotEqual(CellType.Water, m.Get(site.Value.x, site.Value.y));
        }

        [Test]
        public void Site_RejectsSingleEntranceCulDeSac()
        {
            var m = NewMap(CellType.Ground);
            // Merkezdeki ayak izi (160,160): cevresi bina, yalniz guneyde yol (tek giris).
            var f = Footprint(new Vector2Int(160, 160));
            Fill(m, f.xMin - 10, f.yMin - 10, f.xMax - 1 + 10, f.yMax - 1 + 10, CellType.Building);
            Fill(m, f.xMin, f.yMin, f.xMax - 1, f.yMax - 1, CellType.Ground);
            Fill(m, 159, f.yMin - 10, 161, f.yMin - 1, CellType.Road); // 3 genisliginde tek giris
            // Disarida iki yollu meydan: yatay ve dikey yol izgarasi.
            for (int z = 0; z < Size; z++)
                for (int x = 200; x < Size; x++)
                    if (x % 6 < 2 || z % 6 < 2) m.Cells[m.Index(x, z)] = (byte)CellType.Road;

            var site = DefenseSiteSelector.Select(m, Window);
            Assert.IsTrue(site.HasValue);
            Assert.AreNotEqual(new Vector2Int(160, 160), site.Value, "cikmaz sokak secilmemeli");
            Assert.Greater(site.Value.x, 160, "secim meydan tarafina (dogu) kaymali");
        }

        [Test]
        public void Suitability_AllWater_Rejected()
        {
            var m = NewMap(CellType.Water);
            var r = MapSuitability.Check(m, Window);
            Assert.IsFalse(r.Ok);
            StringAssert.Contains("uygun yer", r.ReasonTr);
        }

        [Test]
        public void Suitability_NoBuildings_Rejected()
        {
            var m = NewMap(CellType.Ground);
            for (int z = 0; z < Size; z++)
                for (int x = 0; x < Size; x++)
                    if (x % 8 < 3 || z % 8 < 3) m.Cells[m.Index(x, z)] = (byte)CellType.Road;
            var r = MapSuitability.Check(m, Window);
            Assert.IsFalse(r.Ok);
            StringAssert.Contains("yeterli bina", r.ReasonTr);
        }

        [Test]
        public void Suitability_SiteOnSmallIsland_NotReachable()
        {
            // Sol taraf (yol yok -> site olamaz) buyuk bir acik zemin; sag taraf (yol + bina) suyla ayrilmis kucuk bolge.
            var m = NewMap(CellType.Ground);
            for (int z = 0; z < Size; z++)
                for (int x = 180; x < Size; x++)
                    m.Cells[m.Index(x, z)] = (byte)((x % 8 < 2 || z % 8 < 2) ? CellType.Road : CellType.Building);
            Fill(m, 170, 0, 179, Size - 1, CellType.Water);
            for (int i = 0; i < 40; i++) AddBuilding(m, 185 + (i % 6) * 8, 90 + (i / 6) * 8, 5, 5);

            var r = MapSuitability.Check(m, Window);
            Assert.IsFalse(r.Ok);
            StringAssert.Contains("yürüyerek", r.ReasonTr);
            Assert.GreaterOrEqual(r.Site.x, 200);
        }

        static CityMap GridMap()
        {
            var m = NewMap(CellType.Ground);
            for (int z = 0; z < Size; z++)
                for (int x = 0; x < Size; x++)
                    if (x % 8 < 3 || z % 8 < 3) m.Cells[m.Index(x, z)] = (byte)CellType.Road;
            return m;
        }

        [Test]
        public void Suitability_CountsBuildingsInWindowOnly()
        {
            var m = GridMap();
            for (int i = 0; i < 29; i++) AddBuilding(m, 100 + i * 4, 100, 2, 2);          // pencere ici (80..239)
            for (int i = 0; i < 60; i++) AddBuilding(m, 5 + (i % 10) * 4, 5 + (i / 10) * 4, 2, 2); // pencere disi
            var r = MapSuitability.Check(m, Window);
            Assert.IsFalse(r.Ok);
            StringAssert.Contains("yeterli bina", r.ReasonTr);

            AddBuilding(m, 100 + 29 * 4, 100, 2, 2); // tam 30 ici
            r = MapSuitability.Check(m, Window);
            Assert.IsTrue(r.Ok, r.ReasonTr);
        }

        // Tek aday (160,160): her yer su, yalniz ayak izi kadar kara. Kuzey ve guney yol parcalari (3 hucre)
        // ayak izine d hucre uzakliktadir (d=1 hemen bitisik hucre).
        static CityMap IslandMap(int roadDistance)
        {
            var m = NewMap(CellType.Water);
            var f = Footprint(new Vector2Int(160, 160));
            Fill(m, f.xMin, f.yMin, f.xMax - 1, f.yMax - 1, CellType.Ground);
            Fill(m, 158, f.yMin - roadDistance, 160, f.yMin - roadDistance, CellType.Road);
            Fill(m, 158, f.yMax - 1 + roadDistance, 160, f.yMax - 1 + roadDistance, CellType.Road);
            return m;
        }

        [Test]
        public void Site_RoadStripBounds()
        {
            Assert.IsFalse(DefenseSiteSelector.Select(IslandMap(2), Window).HasValue, "2 hucre uzak yol sayilmaz");
            Assert.IsFalse(DefenseSiteSelector.Select(IslandMap(9), Window).HasValue, "9 hucre uzak yol sayilmaz");
            Assert.IsTrue(DefenseSiteSelector.Select(IslandMap(3), Window).HasValue, "3 hucre uzak yol sayilir");
            Assert.IsTrue(DefenseSiteSelector.Select(IslandMap(8), Window).HasValue, "8 hucre uzak yol sayilir");
        }

        [Test]
        public void Suitability_EightConnectivity()
        {
            // Dama tahtasi: yurunebilir (yol) hucreler yalniz capraz komsu. 4-komsulukla ulasilamazdi.
            var m = NewMap(CellType.Building);
            for (int z = 0; z < Size; z++)
                for (int x = 0; x < Size; x++)
                    if ((x + z) % 2 == 0) m.Cells[m.Index(x, z)] = (byte)CellType.Road;
            for (int i = 0; i < 30; i++) AddBuilding(m, 100 + i * 4, 100, 2, 2);
            var r = MapSuitability.Check(m, Window);
            Assert.IsTrue(r.Ok, r.ReasonTr);
            Assert.Greater(r.Reachable, 0.9f);
        }

        // Ada dogu tarafta, ayak izinin dogu kenarindan gap hucre su ile ayrilir. Kale meydani (ayak izi + 3)
        // ayak izine 3 hucre icindeki suyu Ground'a cevirir; daha genis bosluk asilamaz.
        static SuitabilityResult CheckWithGap(int gap)
        {
            var m = IslandMap(3);
            var f = Footprint(new Vector2Int(160, 160));
            Fill(m, f.xMax - 1 + gap + 1, 80, 239, 239, CellType.Ground);
            for (int i = 0; i < 30; i++) AddBuilding(m, 100 + i * 4, 100, 2, 2);
            return MapSuitability.Check(m, Window);
        }

        [Test]
        public void Suitability_PlazaBridgesGapUpToThreeCells()
        {
            var r = CheckWithGap(3);
            Assert.AreEqual(new Vector2Int(160, 160), r.Site);
            Assert.IsTrue(r.Ok, r.ReasonTr);
            Assert.Greater(r.Reachable, 0.9f);
        }

        [Test]
        public void Suitability_PlazaDoesNotBridgeFiveCellGap()
        {
            var r = CheckWithGap(5);
            Assert.AreEqual(new Vector2Int(160, 160), r.Site);
            Assert.IsFalse(r.Ok);
            StringAssert.Contains("yürüyerek", r.ReasonTr);
        }

        [Test]
        public void Suitability_Kadikoy_Ok()
        {
            var k = BundledMaps.List().First(e => e.Id == "kadikoy");
            var data = OsmParser.Parse(BundledMaps.LoadJson("kadikoy"));
            var map = MapRasterizer.Rasterize(data, k.Lat, k.Lon);
            var r = MapSuitability.Check(map, Window);
            var f = Footprint(r.Site);
            int water = 0;
            for (int z = f.yMin; z < f.yMax; z++)
                for (int x = f.xMin; x < f.xMax; x++)
                    if (map.Get(x, z) == CellType.Water) water++;
            Debug.Log("[MapReport] KADIKOY_SITE reachable=" + r.Reachable.ToString(CultureInfo.InvariantCulture) + " " + r.Site + " ok=" + r.Ok + " reason=" + r.ReasonTr + " water=" + water + "/" + f.width * f.height);
            Assert.IsTrue(r.Ok, r.ReasonTr);
            Assert.AreEqual(0, water, "ayak izinde su olmamali");
            Assert.AreNotEqual(CellType.Water, map.Get(r.Site.x, r.Site.y));
        }
    }
}
