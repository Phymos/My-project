using System;
using System.Collections.Generic;
using System.Globalization;
using Newtonsoft.Json.Linq;

namespace HordeSimulator.Map
{
    public static class OsmParser
    {
        const string BadDataMessage = "Harita verisi okunamadı. Sunucu geçersiz yanıt verdi.";

        public static OsmData Parse(string overpassJson)
        {
            try
            {
                var root = JObject.Parse(overpassJson);
                var data = new OsmData();
                var elements = root["elements"] as JArray;
                if (elements == null) return data;

                foreach (var el in elements)
                {
                    string type = (string)el["type"];
                    if (type == "way")
                    {
                        data.Ways.Add(new OsmWay
                        {
                            Id = ReadId(el),
                            Tags = ReadTags(el["tags"]),
                            Geometry = ReadGeometry(el["geometry"])
                        });
                    }
                    else if (type == "relation")
                    {
                        var rel = new OsmRelation { Id = ReadId(el), Tags = ReadTags(el["tags"]) };
                        if (el["members"] is JArray members)
                        {
                            foreach (var m in members)
                            {
                                if (!(m["geometry"] is JArray)) continue;
                                rel.Members.Add(new OsmMember
                                {
                                    Role = (string)m["role"] ?? "",
                                    Geometry = ReadGeometry(m["geometry"])
                                });
                            }
                        }
                        data.Relations.Add(rel);
                    }
                }
                return data;
            }
            catch (OsmParseException) { throw; }
            catch (Exception e)
            {
                throw new OsmParseException(BadDataMessage, e);
            }
        }

        static long ReadId(JToken el)
        {
            var id = el["id"];
            return id == null ? 0 : id.Value<long>();
        }

        static Dictionary<string, string> ReadTags(JToken tags)
        {
            var d = new Dictionary<string, string>();
            if (tags is JObject o)
                foreach (var p in o.Properties())
                    d[p.Name] = Convert.ToString(p.Value, CultureInfo.InvariantCulture);
            return d;
        }

        static List<GeoPoint> ReadGeometry(JToken geom)
        {
            var list = new List<GeoPoint>();
            if (geom is JArray arr)
                foreach (var p in arr)
                {
                    if (!(p is JObject po)) continue;
                    var lat = po["lat"];
                    var lon = po["lon"];
                    if (lat == null || lon == null || lat.Type == JTokenType.Null || lon.Type == JTokenType.Null) continue;
                    list.Add(new GeoPoint(lat.Value<double>(), lon.Value<double>()));
                }
            return list;
        }
    }
}
