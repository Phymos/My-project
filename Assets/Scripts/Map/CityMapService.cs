using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace HordeSimulator.Map
{
    public class MapRequest
    {
        public string BundledId;
        public double Lat, Lon;
    }

    public class CityMapLoadResult
    {
        public CityMap Map;
        public bool Ok;
        public string ErrorTr;
        public bool FromCache;
    }

    /// <summary>Haritayı sırayla hazır şehirden, önbellekten, ağdan yükler. İstisna dışarı sızmaz.</summary>
    public class CityMapService
    {
        public const int MapSize = 320;
        public const float MetersPerCell = 2.5f;
        public const double HalfSizeMeters = MapSize * MetersPerCell / 2.0;

        public const string NetworkErrorTr = "Harita indirilemedi (sunucu yanıt vermedi). Hazır şehirlerden birini deneyebilirsin.";
        const string GenericErrorTr = "Harita hazırlanamadı. Hazır şehirlerden birini deneyebilirsin.";
        const string CancelledTr = "Harita yükleme iptal edildi.";

        readonly IOsmSource _source;
        readonly GeoCache _cache;

        public CityMapService(IOsmSource source, GeoCache cache)
        {
            _source = source;
            _cache = cache;
        }

        public async Task<CityMapLoadResult> LoadAsync(MapRequest req, IProgress<string> progress, CancellationToken ct)
        {
            try
            {
                double lat = req.Lat, lon = req.Lon;

                if (!string.IsNullOrEmpty(req.BundledId))
                {
                    string dir = BundledMaps.Directory; // Unity API'si: çağıran (ana) iş parçacığında alınır
                    string id = req.BundledId;
                    progress?.Report("Hazır şehir yükleniyor...");
                    var map = await Task.Run(() =>
                    {
                        var entry = BundledMaps.List(dir).FirstOrDefault(e => e.Id == id);
                        double clat = entry != null ? entry.Lat : lat;
                        double clon = entry != null ? entry.Lon : lon;
                        int size = entry != null ? entry.Size : MapSize;
                        return Build(BundledMaps.LoadJson(dir, id), clat, clon, size);
                    }, ct).ConfigureAwait(false);
                    return new CityMapLoadResult { Map = map, Ok = true };
                }

                string key = GeoCache.KeyFor(lat, lon, MapSize);
                string cached;
                if (_cache != null && _cache.TryLoad(key, out cached))
                {
                    progress?.Report("Önbellekteki harita okunuyor...");
                    try
                    {
                        var map = await Task.Run(() => Build(cached, lat, lon), ct).ConfigureAwait(false);
                        return new CityMapLoadResult { Map = map, Ok = true, FromCache = true };
                    }
                    catch (OsmParseException e)
                    {
                        UnityEngine.Debug.LogWarning("Bozuk önbellek, indirilecek: " + e);
                    }
                }

                progress?.Report("Harita indiriliyor...");
                string json;
                try
                {
                    json = await _source.FetchAsync(OverpassQuery.Build(lat, lon, HalfSizeMeters), ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception e)
                {
                    UnityEngine.Debug.LogWarning("Harita indirilemedi: " + e);
                    return Fail(NetworkErrorTr);
                }

                progress?.Report("Harita hazırlanıyor...");
                var built = await Task.Run(() => Build(json, lat, lon), ct).ConfigureAwait(false);
                if (_cache != null) _cache.Save(key, json); // yalnız geçerli veri kaydedilir
                return new CityMapLoadResult { Map = built, Ok = true };
            }
            catch (OperationCanceledException)
            {
                return Fail(CancelledTr);
            }
            catch (OsmParseException e)
            {
                UnityEngine.Debug.LogWarning("Harita ayrıştırılamadı: " + e);
                return Fail(e.Message);
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogWarning("Harita hazırlanamadı: " + e);
                return Fail(GenericErrorTr);
            }
        }

        static CityMap Build(string json, double lat, double lon, int size = MapSize)
        {
            var data = OsmParser.Parse(json);
            return MapRasterizer.Rasterize(data, lat, lon, size, MetersPerCell, detailScale: 4);
        }

        static CityMapLoadResult Fail(string msg)
        {
            return new CityMapLoadResult { Ok = false, ErrorTr = msg };
        }
    }
}
