using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace HordeSimulator.Map
{
    public interface IOsmSource
    {
        Task<string> FetchAsync(string query, CancellationToken ct);
    }

    /// <summary>Overpass sunucularından tek istekle ham OSM JSON'u indirir.</summary>
    public class OsmClient : IOsmSource
    {
        public static readonly string[] Endpoints =
        {
            "https://overpass-api.de/api/interpreter",
            "https://overpass.private.coffee/api/interpreter",
            "https://maps.mail.ru/osm/tools/overpass/api/interpreter"
        };

        const int AttemptsPerEndpoint = 2;
        static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(60);
        static readonly TimeSpan DefaultRetryPause = TimeSpan.FromSeconds(2);

        /// <summary>Tek paylaşılan HttpClient (Geocoder da kullanır).</summary>
        internal static readonly HttpClient Http = CreateClient();

        readonly HttpClient _http;
        readonly TimeSpan _retryPause;
        readonly string[] _endpoints;

        public OsmClient() : this(Http, DefaultRetryPause, Endpoints) { }

        /// <summary>Testler için: sahte HttpMessageHandler, kısa bekleme ve uç nokta listesi.</summary>
        internal OsmClient(HttpMessageHandler handler, TimeSpan retryPause, string[] endpoints)
            : this(new HttpClient(handler) { Timeout = RequestTimeout }, retryPause, endpoints) { }

        OsmClient(HttpClient http, TimeSpan retryPause, string[] endpoints)
        {
            _http = http;
            _retryPause = retryPause;
            _endpoints = endpoints;
        }

        static HttpClient CreateClient()
        {
            var c = new HttpClient { Timeout = RequestTimeout };
            c.DefaultRequestHeaders.UserAgent.ParseAdd("HordeSimulator/0.1 (prototype)");
            return c;
        }

        public async Task<string> FetchAsync(string query, CancellationToken ct)
        {
            Exception last = null;
            foreach (var endpoint in _endpoints)
            {
                for (int attempt = 0; attempt < AttemptsPerEndpoint; attempt++)
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        return await PostAsync(endpoint, query, ct).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                    catch (Exception e)
                    {
                        last = e;
                        if (attempt + 1 < AttemptsPerEndpoint)
                            await Task.Delay(_retryPause, ct).ConfigureAwait(false);
                    }
                }
            }
            throw new HttpRequestException("Overpass sunucularından yanıt alınamadı.", last);
        }

        async Task<string> PostAsync(string endpoint, string query, CancellationToken ct)
        {
            var form = new[] { new KeyValuePair<string, string>("data", query) };
            using (var content = new FormUrlEncodedContent(form))
            using (var resp = await _http.PostAsync(endpoint, content, ct).ConfigureAwait(false))
            {
                if (resp.StatusCode != System.Net.HttpStatusCode.OK)
                    throw new HttpRequestException("HTTP " + (int)resp.StatusCode);
                string body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                if (!LooksLikeJson(body))
                    throw new HttpRequestException("Yanıt JSON değil.");
                if (HasRuntimeError(body))
                    throw new HttpRequestException("Overpass kısmi sonuç döndürdü (runtime error).");
                return body;
            }
        }

        internal static bool LooksLikeJson(string body)
        {
            return body != null && body.TrimStart().StartsWith("{", StringComparison.Ordinal);
        }

        /// <summary>Üst düzey "remark" alanı hata bildiriyorsa (zaman aşımı, bellek) sonuç eksiktir.</summary>
        internal static bool HasRuntimeError(string body)
        {
            try
            {
                var root = JObject.Parse(body);
                string remark = (string)root["remark"];
                return remark != null && remark.IndexOf("error", StringComparison.OrdinalIgnoreCase) >= 0;
            }
            catch (Exception)
            {
                return true; // ayrıştırılamayan gövde geçersizdir
            }
        }
    }
}
