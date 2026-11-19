using System;
using System.Collections.Generic;
using HordeSimulator.Map;

namespace HordeSimulator.Tests
{
    /// <summary>Test için merkezden metre ofsetiyle OsmData nesneleri kurar.</summary>
    public static class OsmTestData
    {
        public const double CenterLat = 41.0;
        public const double CenterLon = 29.0;

        public static GeoPoint Pt(double eastM, double northM)
        {
            return new GeoPoint(
                CenterLat + northM / 110540.0,
                CenterLon + eastM / (Math.Cos(CenterLat * Math.PI / 180.0) * 111320.0));
        }

        public static List<GeoPoint> Line(params double[] eastNorthPairs)
        {
            var l = new List<GeoPoint>();
            for (int i = 0; i + 1 < eastNorthPairs.Length; i += 2)
                l.Add(Pt(eastNorthPairs[i], eastNorthPairs[i + 1]));
            return l;
        }

        public static List<GeoPoint> Square(double cx, double cy, double half)
        {
            return Line(cx - half, cy - half, cx + half, cy - half, cx + half, cy + half,
                cx - half, cy + half, cx - half, cy - half);
        }

        public static OsmWay Way(List<GeoPoint> geometry, params string[] tags)
        {
            var w = new OsmWay { Id = 1, Geometry = geometry };
            foreach (var t in tags)
            {
                int i = t.IndexOf('=');
                w.Tags[t.Substring(0, i)] = t.Substring(i + 1);
            }
            return w;
        }

        public static OsmMember Member(string role, List<GeoPoint> geometry)
        {
            return new OsmMember { Role = role, Geometry = geometry };
        }

        public static OsmData Data(params OsmWay[] ways)
        {
            var d = new OsmData();
            d.Ways.AddRange(ways);
            return d;
        }
    }
}
