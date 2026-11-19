using System;
using System.Collections.Generic;

namespace HordeSimulator.Map
{
    public struct GeoPoint
    {
        public double Lat, Lon;
        public GeoPoint(double lat, double lon) { Lat = lat; Lon = lon; }
    }

    public class OsmWay
    {
        public long Id;
        public Dictionary<string, string> Tags = new Dictionary<string, string>();
        public List<GeoPoint> Geometry = new List<GeoPoint>();

        public bool IsClosed
        {
            get
            {
                if (Geometry.Count < 4) return false;
                var a = Geometry[0];
                var b = Geometry[Geometry.Count - 1];
                return a.Lat == b.Lat && a.Lon == b.Lon;
            }
        }
    }

    public class OsmMember
    {
        public string Role;
        public List<GeoPoint> Geometry = new List<GeoPoint>();
    }

    public class OsmRelation
    {
        public long Id;
        public Dictionary<string, string> Tags = new Dictionary<string, string>();
        public List<OsmMember> Members = new List<OsmMember>();
    }

    public class OsmData
    {
        public List<OsmWay> Ways = new List<OsmWay>();
        public List<OsmRelation> Relations = new List<OsmRelation>();
    }

    public class OsmParseException : Exception
    {
        public OsmParseException(string message, Exception inner = null) : base(message, inner) { }
    }
}
