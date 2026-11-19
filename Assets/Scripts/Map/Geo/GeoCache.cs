using System;
using System.Globalization;
using System.IO;

namespace HordeSimulator.Map
{
    /// <summary>İndirilen ham Overpass JSON'unu diske kaydeder.</summary>
    public class GeoCache
    {
        readonly string _dir;

        public GeoCache(string directory) { _dir = directory; }

        public static string KeyFor(double lat, double lon, int size)
        {
            var ci = CultureInfo.InvariantCulture;
            return Math.Round(lat, 4).ToString("F4", ci) + "_" + Math.Round(lon, 4).ToString("F4", ci) + "_" + size.ToString(ci);
        }

        string PathFor(string key) { return Path.Combine(_dir, key + ".json"); }

        public bool TryLoad(string key, out string json)
        {
            json = null;
            try
            {
                string p = PathFor(key);
                if (!File.Exists(p)) return false;
                json = File.ReadAllText(p);
                return !string.IsNullOrEmpty(json);
            }
            catch (Exception)
            {
                json = null;
                return false;
            }
        }

        public void Save(string key, string json)
        {
            try
            {
                Directory.CreateDirectory(_dir);
                string p = PathFor(key);
                string tmp = p + ".tmp";
                File.WriteAllText(tmp, json);
                if (File.Exists(p)) File.Delete(p);
                File.Move(tmp, p);
            }
            catch (Exception)
            {
                // Önbellek yazılamazsa harita yine de kullanılır.
            }
        }
    }
}
