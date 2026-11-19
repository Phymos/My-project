using HordeSimulator.Map;
using NUnit.Framework;
using static HordeSimulator.Tests.OsmTestData;

namespace HordeSimulator.Tests
{
    public class BuildingInfoTests
    {
        static CityMap Raster(OsmData d)
        {
            return MapRasterizer.Rasterize(d, CenterLat, CenterLon, 64, 2.5f);
        }

        static CityMap OneBuilding(params string[] tags)
        {
            return Raster(Data(Way(Square(0, 0, 10), tags)));
        }

        [Test]
        public void Height_FromLevels()
        {
            var m = OneBuilding("building=yes", "building:levels=4");
            Assert.AreEqual(12f, m.Buildings[0].HeightMeters, 0.001f);
        }

        [Test]
        public void Height_FromHeightTag()
        {
            var m = OneBuilding("building=yes", "height=21.5");
            Assert.AreEqual(21.5f, m.Buildings[0].HeightMeters, 0.001f);
        }

        [Test]
        public void Height_Default()
        {
            var m = OneBuilding("building=yes");
            Assert.AreEqual(6f, m.Buildings[0].HeightMeters, 0.001f);
        }

        [Test]
        public void Height_MetersSuffixAndCommaDecimal()
        {
            var m = OneBuilding("building=yes", "height=12,5 m");
            Assert.AreEqual(12.5f, m.Buildings[0].HeightMeters, 0.001f);
        }

        [Test]
        public void Height_InvalidHeightFallsBackToLevels()
        {
            var m = OneBuilding("building=yes", "height=tall", "building:levels=2");
            Assert.AreEqual(6f, m.Buildings[0].HeightMeters, 0.001f);
        }

        [Test]
        public void Kind_Mosque()
        {
            var m = OneBuilding("building=mosque");
            Assert.AreEqual(BuildingKind.Religious, m.Buildings[0].Kind);
        }

        [Test]
        public void Kind_AmenityWorship()
        {
            var m = OneBuilding("building=yes", "amenity=place_of_worship");
            Assert.AreEqual(BuildingKind.Religious, m.Buildings[0].Kind);
        }

        [Test]
        public void Kind_Mappings()
        {
            Assert.AreEqual(BuildingKind.Residential, KindOf("building=apartments"));
            Assert.AreEqual(BuildingKind.Commercial, KindOf("building=retail"));
            Assert.AreEqual(BuildingKind.School, KindOf("building=university"));
            Assert.AreEqual(BuildingKind.Hospital, KindOf("building=hospital"));
            Assert.AreEqual(BuildingKind.Industrial, KindOf("building=warehouse"));
            Assert.AreEqual(BuildingKind.Other, KindOf("building=yes"));
        }

        static BuildingKind KindOf(string tag)
        {
            return OneBuilding(tag).Buildings[0].Kind;
        }

        [Test]
        public void Bounds_AndCellCount_MatchPaintedCells()
        {
            var m = OneBuilding("building=yes");
            var b = m.Buildings[0];
            int count = 0;
            for (int i = 0; i < m.BuildingByCell.Length; i++)
                if (m.BuildingByCell[i] == b.Id) count++;
            Assert.Greater(count, 0);
            Assert.AreEqual(count, b.CellCount);
            Assert.AreEqual(8, b.Bounds.width);
        }

        [Test]
        public void NearestRoad_IsRoadCell()
        {
            // Bina z=-10..10 m; yol 5 hücre (12.5 m) güneyinde bina kenarından.
            var m = Raster(Data(
                Way(Square(0, 0, 10), "building=yes"),
                Way(Line(-60, -22.5, 60, -22.5), "highway=residential")));
            var r = m.Buildings[0].NearestRoadCell;
            Assert.AreNotEqual(-1, r.x);
            Assert.AreEqual(CellType.Road, m.Get(r.x, r.y));
            // Yol z=23 civarında (iki hücre geniş); x bina kapsamında (28..35) ± yol yarı genişliği.
            Assert.That(r.y, Is.InRange(21, 24));
            Assert.That(r.x, Is.InRange(26, 37));
        }

        [Test]
        public void NearestRoad_BeyondRadius_IsMinusOne()
        {
            // 128 hücre, merkez 64; bina güney kenarı z=60, yol z~13-14 (>40 hücre uzakta).
            var d = Data(
                Way(Square(0, 0, 10), "building=yes"),
                Way(Line(-100, -127.5, 100, -127.5), "highway=residential"));
            var m = MapRasterizer.Rasterize(d, CenterLat, CenterLon, 128, 2.5f);
            Assert.AreEqual(1, m.Buildings.Count);
            Assert.AreEqual(-1, m.Buildings[0].NearestRoadCell.x);
            Assert.AreEqual(-1, m.Buildings[0].NearestRoadCell.y);
        }

        [Test]
        public void NearestRoad_AfterDroppedBuilding_StaysAligned()
        {
            // İlk bina tamamen yolla ezilip elenir; ikinci bina kendi konumuna göre en yakın yolu bulmalı.
            var m = Raster(Data(
                Way(Square(0, 0, 2), "building=yes"),
                Way(Square(40, 0, 5), "building=yes"),
                Way(Line(-20, 0, 5, 0), "highway=primary")));
            Assert.AreEqual(1, m.Buildings.Count);
            var b = m.Buildings[0];
            Assert.Greater(b.Bounds.xMin, 40);
            var r = b.NearestRoadCell;
            Assert.AreEqual(CellType.Road, m.Get(r.x, r.y));
            Assert.That(r.y, Is.InRange(30, 34));
            Assert.That(r.x, Is.InRange(33, 40)); // yolun doğu ucu, ilk binanın değil ikincinin yakını
        }

        [Test]
        public void NearestRoad_None_IsMinusOne()
        {
            var m = OneBuilding("building=yes");
            Assert.AreEqual(-1, m.Buildings[0].NearestRoadCell.x);
            Assert.AreEqual(-1, m.Buildings[0].NearestRoadCell.y);
        }
    }
}
