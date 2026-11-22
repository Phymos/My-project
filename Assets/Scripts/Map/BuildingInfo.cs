using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace HordeSimulator.Map
{
    public enum BuildingKind : byte { Residential, Commercial, Religious, School, Hospital, Industrial, Other }

    /// <summary>Medieval defences mapped in OSM (city walls, their towers and gates); None for ordinary buildings.</summary>
    public enum Fortification : byte { None, Wall, Tower, Gate }

    /// <summary>One city wall stretch, tower or gate (see <see cref="CityMap.Fort"/>).</summary>
    public class FortInfo
    {
        public int Id;
        public long OsmId;
        public Fortification Kind;
        public string Name;
        public float HeightMeters;
        public int CellCount;
    }

    public class BuildingInfo
    {
        public int Id;
        public long OsmId;
        /// <summary>Hücre sınırları (Min dahil, Max dahil değil).</summary>
        public RectInt Bounds;
        public int CellCount;
        public float HeightMeters;
        public BuildingKind Kind;
        /// <summary>En yakın Road hücresi; 40 hücre içinde yol yoksa (-1,-1).</summary>
        public Vector2Int NearestRoadCell = new Vector2Int(-1, -1);
        /// <summary>
        /// Real footprint (OSM rings in map cell units, first ring outer). Used only for drawing smooth
        /// buildings; gameplay uses the cells. Null if unknown.
        /// </summary>
        public List<Vector2[]> Shape;
        /// <summary>OSM name (null if none): shown when the player clicks the building.</summary>
        public string Name;
        /// <summary>"street housenumber" from addr:* tags, null if none.</summary>
        public string Address;
        /// <summary>building:levels, 0 if unknown.</summary>
        public int Levels;
        /// <summary>Raw OSM building=* value (house, apartments, church, yes …).</summary>
        public string TypeTag;
        /// <summary>City wall / defensive tower / city gate (siege warfare), from barrier / historic / man_made tags.</summary>
        public Fortification Fortification;
    }

    public static class BuildingKinds
    {
        public const float DefaultHeight = 6f;
        public const float MetersPerLevel = 3f;

        public static Fortification FortificationFromTags(Dictionary<string, string> tags)
        {
            tags.TryGetValue("historic", out var historic);
            tags.TryGetValue("barrier", out var barrier);
            tags.TryGetValue("man_made", out var manMade);
            tags.TryGetValue("tower:type", out var towerType);
            tags.TryGetValue("building", out var building);
            if (historic == "city_gate" || barrier == "city_gate" || building == "gatehouse") return Fortification.Gate;
            if (towerType == "defensive" || (historic == "tower" && manMade == "tower")) return Fortification.Tower;
            if (barrier == "city_wall" || historic == "citywalls" || building == "wall") return Fortification.Wall;
            return Fortification.None;
        }

        public static BuildingKind FromTags(Dictionary<string, string> tags)
        {
            string b;
            tags.TryGetValue("building", out b);
            string amenity;
            tags.TryGetValue("amenity", out amenity);
            if (amenity == "place_of_worship") return BuildingKind.Religious;
            switch (b)
            {
                case "house": case "residential": case "apartments": case "detached":
                    return BuildingKind.Residential;
                case "commercial": case "retail": case "office":
                    return BuildingKind.Commercial;
                case "church": case "mosque": case "cathedral": case "chapel": case "temple": case "synagogue":
                    return BuildingKind.Religious;
                case "school": case "university":
                    return BuildingKind.School;
                case "hospital":
                    return BuildingKind.Hospital;
                case "industrial": case "warehouse":
                    return BuildingKind.Industrial;
                default:
                    return BuildingKind.Other;
            }
        }

        /// <summary>height etiketi, yoksa building:levels * 3 m, yoksa 6 m. Geçersiz değer sonraki kurala düşer.</summary>
        public static float HeightFromTags(Dictionary<string, string> tags)
        {
            string s;
            float v;
            if (tags.TryGetValue("height", out s) && TryParseNumber(s, out v) && v > 0f) return v;
            if (tags.TryGetValue("building:levels", out s) && TryParseNumber(s, out v) && v > 0f) return v * MetersPerLevel;
            return DefaultHeight;
        }

        public static string AddressFromTags(Dictionary<string, string> tags)
        {
            tags.TryGetValue("addr:street", out var street);
            tags.TryGetValue("addr:housenumber", out var number);
            if (string.IsNullOrEmpty(street)) return string.IsNullOrEmpty(number) ? null : "No " + number;
            return string.IsNullOrEmpty(number) ? street : street + " " + number;
        }

        public static int LevelsFromTags(Dictionary<string, string> tags)
        {
            return tags.TryGetValue("building:levels", out var s) && TryParseNumber(s, out var v) && v > 0f
                ? Mathf.RoundToInt(v) : 0;
        }

        static bool TryParseNumber(string s, out float v)
        {
            v = 0f;
            if (string.IsNullOrEmpty(s)) return false;
            s = s.Trim();
            if (s.EndsWith("m", System.StringComparison.Ordinal)) s = s.Substring(0, s.Length - 1).Trim();
            s = s.Replace(',', '.');
            return float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v)
                && !float.IsNaN(v) && !float.IsInfinity(v);
        }
    }
}
