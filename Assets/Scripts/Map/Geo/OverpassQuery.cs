using System.Globalization;
using System.Text;

namespace HordeSimulator.Map
{
    public static class OverpassQuery
    {
        /// <summary>Kutu yarı boyutuna eklenen pay (metre).</summary>
        public const double MarginMeters = 20.0;
        public const double MetersPerDegreeLat = 110540.0;
        public const double MetersPerDegreeLonEquator = 111320.0;

        /// <summary>Merkez noktası etrafında (halfSizeMeters + pay) yarı boyutlu kutuyu kapsayan Overpass sorgusu.</summary>
        public static string Build(double lat, double lon, double halfSizeMeters)
        {
            double half = halfSizeMeters + MarginMeters;
            double dLat = half / MetersPerDegreeLat;
            double cos = System.Math.Cos(lat * System.Math.PI / 180.0);
            if (cos < 0.01) cos = 0.01;
            double dLon = half / (MetersPerDegreeLonEquator * cos);

            var ci = CultureInfo.InvariantCulture;
            string bbox = "(" + (lat - dLat).ToString("F6", ci) + "," + (lon - dLon).ToString("F6", ci) + ","
                        + (lat + dLat).ToString("F6", ci) + "," + (lon + dLon).ToString("F6", ci) + ")";

            // Tools/fetch-bundled-maps.sh aynı filtre listesini kullanır; ikisini birlikte güncelle.
            string[] wayFilters =
            {
                "[\"building\"]",
                "[\"highway\"]",
                "[\"waterway\"]",
                "[\"natural\"~\"^(water|wood|coastline)$\"]",
                "[\"water\"]",
                "[\"landuse\"~\"^(grass|forest|reservoir)$\"]",
                "[\"leisure\"=\"park\"]",
                // fortifications that are not tagged as buildings (most city walls are plain barrier ways)
                "[\"barrier\"~\"^(city_wall|city_gate)$\"]",
                "[\"historic\"~\"^(citywalls|city_gate)$\"]",
                "[\"tower:type\"=\"defensive\"]"
            };
            // Çok çokgenli ilişkiler yalnızca alan türleri için gerekli (yol/kıyı çizgisi ilişki olarak istenmez).
            string[] relationFilters =
            {
                "[\"building\"]",
                "[\"natural\"~\"^(water|wood)$\"]",
                "[\"water\"]",
                "[\"landuse\"~\"^(grass|forest|reservoir)$\"]",
                "[\"leisure\"=\"park\"]",
                "[\"waterway\"=\"riverbank\"]"
            };

            var sb = new StringBuilder();
            sb.Append("[out:json][timeout:60];\n(\n");
            foreach (var f in wayFilters) sb.Append("  way").Append(f).Append(bbox).Append(";\n");
            foreach (var f in relationFilters) sb.Append("  relation").Append(f).Append(bbox).Append(";\n");
            sb.Append(");\nout geom;");
            return sb.ToString();
        }
    }
}
