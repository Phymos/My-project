using System.Linq;
using HordeSimulator.Map;
using NUnit.Framework;
using static HordeSimulator.Tests.OsmTestData;

namespace HordeSimulator.Tests
{
    public class MapRasterizerTests
    {
        static CityMap Raster(OsmData d)
        {
            return MapRasterizer.Rasterize(d, CenterLat, CenterLon, 64, 2.5f);
        }

        static int Count(CityMap m, CellType t)
        {
            return m.Cells.Count(c => c == (byte)t);
        }

        [Test]
        public void Building_Square_IsBuildingCells()
        {
            var m = Raster(Data(Way(Square(0, 0, 10), "building=yes")));
            Assert.AreEqual(CellType.Building, m.Get(32, 32));
            Assert.GreaterOrEqual(m.BuildingByCell[m.Index(32, 32)], 0);
            Assert.AreEqual(CellType.Ground, m.Get(32 + 7, 32));
            Assert.AreEqual(-1, m.BuildingByCell[m.Index(32 + 7, 32)]);
            Assert.AreEqual(1, m.Buildings.Count);
        }

        [Test]
        public void Road_Residential_IsTwoCellsWide()
        {
            var m = Raster(Data(Way(Line(-60, 0, 60, 0), "highway=residential")));
            int roads = 0;
            for (int z = 0; z < 64; z++) if (m.Get(32, z) == CellType.Road) roads++;
            Assert.AreEqual(2, roads);
        }

        [Test]
        public void Road_Tunnel_IsNotDrawn()
        {
            var m = Raster(Data(Way(Line(-60, 0, 60, 0), "highway=residential", "tunnel=yes")));
            Assert.AreEqual(0, Count(m, CellType.Road));
        }

        [Test]
        public void River_IsWaterSixWide_AndBridgeCrossesIt()
        {
            var m = Raster(Data(
                Way(Line(0, -100, 0, 100), "waterway=river"),
                Way(Line(-30, 0, 30, 0), "highway=primary", "bridge=yes")));
            Assert.AreEqual(CellType.Bridge, m.Get(32, 32));
            Assert.AreEqual(CellType.Water, m.Get(32, 32 + 6));
            Assert.AreEqual(CellType.Water, m.Get(32, 32 - 6));
            int water = 0;
            for (int x = 0; x < 64; x++) if (m.Get(x, 50) == CellType.Water) water++;
            Assert.AreEqual(6, water);
        }

        [Test]
        public void Multipolygon_SplitOuterRing_IsJoinedAndFilled()
        {
            var rel = new OsmRelation();
            rel.Tags["type"] = "multipolygon";
            rel.Tags["building"] = "yes";
            // Dış halka iki parça, ikincisi ters yönde.
            rel.Members.Add(Member("outer", Line(-20, -20, 20, -20, 20, 20)));
            rel.Members.Add(Member("outer", Line(-20, -20, -20, 20, 20, 20)));
            rel.Members.Add(Member("inner", Square(0, 0, 5)));
            var d = new OsmData();
            d.Relations.Add(rel);
            var m = Raster(d);
            Assert.AreEqual(CellType.Ground, m.Get(32, 32), "avlu");
            Assert.AreEqual(CellType.Building, m.Get(32 - 6, 32 + 6), "halka içi");
            Assert.AreEqual(CellType.Building, m.Get(32 + 6, 32 - 6), "halka içi");
        }

        [Test]
        public void Coastline_OpenLine_FillsOnlyRightSide()
        {
            // Güneyden kuzeye: kara solda (batı), deniz sağda (doğu).
            var m = Raster(Data(Way(Line(0, -100, 0, 100), "natural=coastline")));
            int east = 0, westWater = 0;
            for (int z = 0; z < 64; z++)
                for (int x = 0; x < 64; x++)
                {
                    if (x >= 32 && m.Get(x, z) == CellType.Water) east++;
                    if (x < 32 && m.Get(x, z) == CellType.Water) westWater++;
                }
            Assert.GreaterOrEqual(east, (int)(32 * 64 * 0.9));
            Assert.AreEqual(0, westWater);
        }

        [Test]
        public void Park_IsGreen_BuildingOnParkWins()
        {
            var m = Raster(Data(
                Way(Square(0, 0, 40), "leisure=park"),
                Way(Square(0, 0, 10), "building=yes")));
            Assert.AreEqual(CellType.Building, m.Get(32, 32));
            Assert.AreEqual(CellType.Green, m.Get(32 + 10, 32));
            Assert.AreEqual(CellType.Ground, m.Get(32 + 20, 32));
        }

        [Test]
        public void Multipolygon_NoClosedOuter_PaintsNothing()
        {
            var rel = new OsmRelation();
            rel.Tags["type"] = "multipolygon";
            rel.Tags["natural"] = "water";
            rel.Members.Add(Member("outer", Line(-20, -20, 20, -20, 20, 20)));
            rel.Members.Add(Member("inner", Square(0, 0, 5)));
            var d = new OsmData();
            d.Relations.Add(rel);
            Assert.AreEqual(0, Count(Raster(d), CellType.Water));
        }

        [Test]
        public void Relation_NonMultipolygonType_IsIgnored()
        {
            var rel = new OsmRelation();
            rel.Tags["type"] = "route";
            rel.Tags["building"] = "yes";
            rel.Members.Add(Member("outer", Square(0, 0, 10)));
            var d = new OsmData();
            d.Relations.Add(rel);
            Assert.AreEqual(0, Count(Raster(d), CellType.Building));
        }
    }
}
