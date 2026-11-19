using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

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
        static readonly TimeSpan RetryPause = TimeSpan.FromSeconds(2);

        /// <summary>Tek paylaşılan HttpClient (Geocoder da kullanır).</summary>
        internal static readonly HttpClient Http = CreateClient();

        static HttpClient CreateClient()
        {
            var c = new HttpClient { Timeout = RequestTimeout };
            c.DefaultRequestHeaders.UserAgent.ParseAdd("HordeSimulator/0.1 (prototype)");
            return c;
        }

        public async Task<string> FetchAsync(string query, CancellationToken ct)
        {
            Exception last = null;
            foreach (var endpoint in Endpoints)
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
                            await Task.Delay(RetryPause, ct).ConfigureAwait(false);
                    }
                }
            }
            throw new HttpRequestException("Overpass sunucularından yanıt alınamadı.", last);
        }

        static async Task<string> PostAsync(string endpoint, string query, CancellationToken ct)
        {
            var form = new[] { new KeyValuePair<string, string>("data", query) };
            using (var content = new FormUrlEncodedContent(form))
            using (var resp = await Http.PostAsync(endpoint, content, ct).ConfigureAwait(false))
            {
                if (resp.StatusCode != System.Net.HttpStatusCode.OK)
                    throw new HttpRequestException("HTTP " + (int)resp.StatusCode);
                string body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                if (!LooksLikeJson(body))
                    throw new HttpRequestException("Yanıt JSON değil.");
                return body;
            }
        }

        internal static bool LooksLikeJson(string body)
        {
            return body != null && body.TrimStart().StartsWith("{", StringComparison.Ordinal);
        }
    }
}
