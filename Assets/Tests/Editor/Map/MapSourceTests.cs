using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using HordeSimulator.Map;
using NUnit.Framework;

namespace HordeSimulator.Tests
{
    public class MapSourceTests
    {
        class FakeSource : IOsmSource
        {
            public int Calls;
            public Exception Throw;
            public string Json = "{\"elements\":[]}";

            public Task<string> FetchAsync(string query, CancellationToken ct)
            {
                Calls++;
                if (Throw != null) throw Throw;
                return Task.FromResult(Json);
            }
        }

        string _tmp;

        [SetUp]
        public void SetUp()
        {
            _tmp = Path.Combine(Path.GetTempPath(), "horde-cache-test-" + Guid.NewGuid().ToString("N"));
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_tmp)) Directory.Delete(_tmp, true);
        }

        [Test]
        public void Query_ContainsBboxAndTags()
        {
            string q = OverpassQuery.Build(41.0, 29.0, 400);
            StringAssert.Contains("building", q);
            StringAssert.Contains("highway", q);
            StringAssert.Contains("waterway", q);
            StringAssert.Contains("coastline", q);
            StringAssert.Contains("out geom", q);
            StringAssert.Contains("[out:json][timeout:60]", q);
            StringAssert.Contains("relation", q);

            int open = q.IndexOf("(4", StringComparison.Ordinal);
            Assert.GreaterOrEqual(open, 0);
            string first = q.Substring(open + 1, q.IndexOf(',', open) - open - 1);
            double south = double.Parse(first, CultureInfo.InvariantCulture);
            Assert.AreEqual(41.0 - 420.0 / 110540.0, south, 1e-4);
        }

        [Test]
        public void Cache_RoundTrip()
        {
            var cache = new GeoCache(_tmp);
            string key = GeoCache.KeyFor(41.03, 28.98, 320);
            string loaded;
            Assert.IsFalse(cache.TryLoad(key, out loaded));
            cache.Save(key, "{\"a\":1}");
            Assert.IsTrue(cache.TryLoad(key, out loaded));
            Assert.AreEqual("{\"a\":1}", loaded);
            Assert.AreEqual(GeoCache.KeyFor(41.03, 28.98, 320), GeoCache.KeyFor(41.03001, 28.98001, 320));
        }

        [Test]
        public void Cache_Key_IsCultureInvariant()
        {
            var old = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = new CultureInfo("tr-TR");
                string key = GeoCache.KeyFor(41.03, 28.98, 320);
                StringAssert.DoesNotContain(",", key);
            }
            finally
            {
                CultureInfo.CurrentCulture = old;
            }
        }

        [Test]
        public void Bundled_ListHasFour_AndKadikoyParses()
        {
            var list = BundledMaps.List();
            Assert.AreEqual(4, list.Count);
            var k = list.First(e => e.Id == "kadikoy");
            var data = OsmParser.Parse(BundledMaps.LoadJson("kadikoy"));
            var map = MapRasterizer.Rasterize(data, k.Lat, k.Lon);
            int buildings = map.Cells.Count(c => c == (byte)CellType.Building);
            int water = map.Cells.Count(c => c == (byte)CellType.Water);
            UnityEngine.Debug.Log("KadikoyCounts building=" + buildings + " water=" + water);
            Assert.Greater(buildings, 500);
            Assert.Greater(water, 500);
        }

        [Test]
        public async Task Service_UsesCache_WithoutNetwork()
        {
            var cache = new GeoCache(_tmp);
            cache.Save(GeoCache.KeyFor(41.03, 28.98, 320), "{\"elements\":[]}");
            var fake = new FakeSource();
            var svc = new CityMapService(fake, cache);
            var r = await svc.LoadAsync(new MapRequest { Lat = 41.03, Lon = 28.98 }, null, CancellationToken.None);
            Assert.IsTrue(r.Ok, r.ErrorTr);
            Assert.IsTrue(r.FromCache);
            Assert.AreEqual(0, fake.Calls);
            Assert.AreEqual(320, r.Map.Size);
        }

        [Test]
        public async Task Service_SavesToCache_AfterNetworkFetch()
        {
            var cache = new GeoCache(_tmp);
            var fake = new FakeSource();
            var svc = new CityMapService(fake, cache);
            var r = await svc.LoadAsync(new MapRequest { Lat = 41.03, Lon = 28.98 }, null, CancellationToken.None);
            Assert.IsTrue(r.Ok, r.ErrorTr);
            Assert.IsFalse(r.FromCache);
            Assert.AreEqual(1, fake.Calls);
            string json;
            Assert.IsTrue(cache.TryLoad(GeoCache.KeyFor(41.03, 28.98, 320), out json));
        }

        [Test]
        public async Task Service_FallsBackWithMessage_OnNetworkFailure()
        {
            var fake = new FakeSource { Throw = new InvalidOperationException("boom") };
            var svc = new CityMapService(fake, new GeoCache(_tmp));
            var r = await svc.LoadAsync(new MapRequest { Lat = 41.03, Lon = 28.98 }, null, CancellationToken.None);
            Assert.IsFalse(r.Ok);
            StringAssert.Contains("Hazır şehir", r.ErrorTr);
            Assert.IsNull(r.Map);
        }

        [Test]
        public async Task Service_BadJson_ReturnsErrorWithoutThrowing()
        {
            var fake = new FakeSource { Json = "{ bozuk" };
            var svc = new CityMapService(fake, new GeoCache(_tmp));
            var r = await svc.LoadAsync(new MapRequest { Lat = 41.03, Lon = 28.98 }, null, CancellationToken.None);
            Assert.IsFalse(r.Ok);
            Assert.IsFalse(string.IsNullOrEmpty(r.ErrorTr));
        }

        [Test]
        public void Geocoder_ParsesEmptyResult()
        {
            Assert.AreEqual(0, Geocoder.ParseResults("[]").Count);
        }

        [Test]
        public void Geocoder_ParsesResults()
        {
            var l = Geocoder.ParseResults("[{\"display_name\":\"Kadıköy, İstanbul\",\"lat\":\"40.99\",\"lon\":\"29.03\"}]");
            Assert.AreEqual(1, l.Count);
            Assert.AreEqual(40.99, l[0].Lat, 1e-9);
            Assert.AreEqual(29.03, l[0].Lon, 1e-9);
        }
    }
}
