using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace HordeSimulator.Map
{
    public record GeocodeResult(string DisplayName, double Lat, double Lon);

    /// <summary>Nominatim ile yer arama. Saniyede en fazla 1 istek.</summary>
    public class Geocoder
    {
        const string BaseUrl = "https://nominatim.openstreetmap.org/search?format=json&limit=5&q=";
        static readonly TimeSpan MinInterval = TimeSpan.FromSeconds(1.05);

        // Nominatim sınırı tüm örnekler için ortaktır.
        static readonly SemaphoreSlim _gate = new SemaphoreSlim(1, 1);
        static DateTime _lastRequestUtc = DateTime.MinValue;

        readonly HttpClient _http;

        public Geocoder() : this(OsmClient.Http) { }

        internal Geocoder(HttpClient http) { _http = http; }

        public async Task<List<GeocodeResult>> SearchAsync(string text, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(text)) return new List<GeocodeResult>();
            await _gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var wait = _lastRequestUtc + MinInterval - DateTime.UtcNow;
                if (wait > TimeSpan.Zero) await Task.Delay(wait, ct).ConfigureAwait(false);
                _lastRequestUtc = DateTime.UtcNow;

                string url = BaseUrl + Uri.EscapeDataString(text.Trim());
                using (var resp = await _http.GetAsync(url, ct).ConfigureAwait(false))
                {
                    if (resp.StatusCode != System.Net.HttpStatusCode.OK)
                        throw new HttpRequestException("HTTP " + (int)resp.StatusCode);
                    string body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    return ParseResults(body);
                }
            }
            finally
            {
                _gate.Release();
            }
        }

        public static List<GeocodeResult> ParseResults(string json)
        {
            var list = new List<GeocodeResult>();
            if (string.IsNullOrWhiteSpace(json)) return list;
            var arr = JArray.Parse(json);
            foreach (var e in arr)
            {
                string name = (string)e["display_name"];
                string lat = (string)e["lat"];
                string lon = (string)e["lon"];
                if (name == null || lat == null || lon == null) continue;
                double la, lo;
                if (!double.TryParse(lat, NumberStyles.Float, CultureInfo.InvariantCulture, out la)) continue;
                if (!double.TryParse(lon, NumberStyles.Float, CultureInfo.InvariantCulture, out lo)) continue;
                list.Add(new GeocodeResult(name, la, lo));
            }
            return list;
        }
    }
}
