using UnityEngine;

namespace HordeSimulator.Map
{
    /// <summary>Eşdikdörtgen yerel izdüşüm: coğrafi nokta -> hücre koordinatı (kesirli; hücre i, [i, i+1) aralığıdır).</summary>
    public struct GeoProjection
    {
        readonly double _lat0, _lon0, _cosLat0, _metersPerCell;
        readonly double _half;

        public GeoProjection(double centerLat, double centerLon, float metersPerCell, int size)
        {
            _lat0 = centerLat;
            _lon0 = centerLon;
            _cosLat0 = System.Math.Cos(centerLat * System.Math.PI / 180.0);
            _metersPerCell = metersPerCell;
            _half = size / 2.0;
        }

        public Vector2 ToCell(GeoPoint p)
        {
            double xm = (p.Lon - _lon0) * _cosLat0 * 111320.0;
            double zm = (p.Lat - _lat0) * 110540.0;
            return new Vector2((float)(xm / _metersPerCell + _half), (float)(zm / _metersPerCell + _half));
        }
    }
}
