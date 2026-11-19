using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using HordeSimulator.Map;
using NUnit.Framework;

namespace HordeSimulator.Tests
{
    public class OsmClientTests
    {
        class FakeHandler : HttpMessageHandler
        {
            public int Calls;
            public Func<int, HttpResponseMessage> Respond;

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            {
                return Task.FromResult(Respond(Calls++));
            }
        }

        static HttpResponseMessage Resp(HttpStatusCode code, string body)
        {
            return new HttpResponseMessage(code) { Content = new StringContent(body) };
        }

        static readonly string[] TwoEndpoints = { "http://fake.test/a", "http://fake.test/b" };

        static OsmClient Client(FakeHandler h)
        {
            return new OsmClient(h, TimeSpan.FromMilliseconds(1), TwoEndpoints);
        }

        // Not: ThrowsAsync ana iş parçacığını bloklayıp Unity senkronizasyon bağlamında kilitlenir; try/catch kullanılır.
        static async Task AssertFails(OsmClient c)
        {
            try
            {
                await c.FetchAsync("q", CancellationToken.None);
            }
            catch (HttpRequestException)
            {
                return;
            }
            Assert.Fail("HttpRequestException bekleniyordu");
        }

        const string OkJson = "{\"elements\":[]}";
        const string RemarkJson = "{\"elements\":[],\"remark\":\"runtime error: Query timed out\"}";

        [Test]
        public async Task OsmClient_502ThenOk_ReturnsBody()
        {
            var h = new FakeHandler { Respond = n => n == 0 ? Resp(HttpStatusCode.BadGateway, "<html>502</html>") : Resp(HttpStatusCode.OK, OkJson) };
            string body = await Client(h).FetchAsync("q", CancellationToken.None);
            Assert.AreEqual(OkJson, body);
            Assert.AreEqual(2, h.Calls);
        }

        [Test]
        public async Task OsmClient_RemarkRuntimeError_IsFailure()
        {
            var h = new FakeHandler { Respond = n => Resp(HttpStatusCode.OK, RemarkJson) };
            await AssertFails(Client(h));
            Assert.AreEqual(4, h.Calls); // 2 uç nokta x 2 deneme
        }

        [Test]
        public async Task OsmClient_HtmlBodyWith200_IsFailure()
        {
            var h = new FakeHandler { Respond = n => Resp(HttpStatusCode.OK, "<html>hata</html>") };
            await AssertFails(Client(h));
        }

        [Test]
        public async Task Service_RemarkRuntimeError_IsNotCached_AndReturnsError()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "horde-cache-test-" + Guid.NewGuid().ToString("N"));
            try
            {
                var h = new FakeHandler { Respond = n => Resp(HttpStatusCode.OK, RemarkJson) };
                var cache = new GeoCache(tmp);
                var svc = new CityMapService(Client(h), cache);
                var r = await svc.LoadAsync(new MapRequest { Lat = 41.03, Lon = 28.98 }, null, CancellationToken.None);
                Assert.IsFalse(r.Ok);
                StringAssert.Contains("Hazır şehir", r.ErrorTr);
                string json;
                Assert.IsFalse(cache.TryLoad(GeoCache.KeyFor(41.03, 28.98, 320), out json));
            }
            finally
            {
                if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
            }
        }

        [Test]
        public async Task Geocoder_UsesHandler_AndParses()
        {
            var h = new FakeHandler { Respond = n => Resp(HttpStatusCode.OK, "[{\"display_name\":\"X\",\"lat\":\"1.5\",\"lon\":\"2.5\"}]") };
            var g = new Geocoder(new HttpClient(h));
            var l = await g.SearchAsync("x", CancellationToken.None);
            Assert.AreEqual(1, l.Count);
            Assert.AreEqual(1.5, l[0].Lat, 1e-9);
        }
    }
}
