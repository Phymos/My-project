using System.Collections.Generic;
using UnityEngine;

namespace HordeSimulator.Map
{
    public static class MapRasterizer
    {
        /// <summary>Boyama sırası: Ground → Green → Water → Building → Road → Bridge (sonraki öncekini ezer).</summary>
        public static CityMap Rasterize(OsmData data, double centerLat, double centerLon, int size = 320, float metersPerCell = 2.5f,
            int detailScale = 0)
        {
            var map = RasterizeCore(data, centerLat, centerLon, size, metersPerCell, cellsOnly: false);
            if (detailScale > 1)
            {
                // fine terrain for drawing (roads / water / parks without stair steps)
                var fine = RasterizeCore(data, centerLat, centerLon, size * detailScale, metersPerCell / detailScale, cellsOnly: true);
                map.Detail = fine.Cells;
                map.DetailScale = detailScale;
            }
            return map;
        }

        static CityMap RasterizeCore(OsmData data, double centerLat, double centerLon, int size, float metersPerCell, bool cellsOnly)
        {
            var map = new CityMap(size, metersPerCell, centerLat, centerLon);
            var proj = new GeoProjection(centerLat, centerLon, metersPerCell, size);
            var cells = map.Cells;

            // Çokgen alanlar: her biri halka listesi (dış + iç halkalar birlikte çift-tek ile doldurulur).
            var green = new List<List<List<Vector2>>>();
            var water = new List<List<List<Vector2>>>();
            var buildings = new List<List<List<Vector2>>>();
            var buildingOsmIds = new List<long>();
            var buildingTags = new List<Dictionary<string, string>>();

            foreach (var w in data.Ways)
            {
                if (!w.IsClosed) continue;
                var rings = new List<List<Vector2>> { Project(w.Geometry, proj) };
                Classify(w.Tags, rings, w.Id, green, water, buildings, buildingOsmIds, buildingTags);
            }
            foreach (var r in data.Relations)
            {
                if (Tag(r.Tags, "type") != "multipolygon") continue;
                var outer = new List<List<GeoPoint>>();
                var inner = new List<List<GeoPoint>>();
                foreach (var m in r.Members)
                {
                    if (m.Role == "inner") inner.Add(m.Geometry);
                    else outer.Add(m.Geometry);
                }
                var outerRings = RingAssembler.Join(outer);
                if (outerRings.Count == 0) continue; // dış halka yoksa yalnız delikler dolmasın
                var rings = new List<List<Vector2>>();
                foreach (var ring in outerRings) rings.Add(Project(ring, proj));
                foreach (var ring in RingAssembler.Join(inner)) rings.Add(Project(ring, proj));
                Classify(r.Tags, rings, r.Id, green, water, buildings, buildingOsmIds, buildingTags);
            }

            // 1) Green
            foreach (var rings in green)
                CellPainter.FillPolygon(rings, size, i => cells[i] = (byte)CellType.Green);

            // 2) Water: çokgenler, nehir/kanal çizgileri, deniz
            foreach (var rings in water)
                CellPainter.FillPolygon(rings, size, i => cells[i] = (byte)CellType.Water);
            foreach (var w in data.Ways)
            {
                float width = WaterLineWidth(w.Tags);
                if (width <= 0f || IsTunnel(w.Tags)) continue;
                DrawWay(w, width, proj, size, i => cells[i] = (byte)CellType.Water);
            }
            PaintSea(data, proj, size, cells);

            // 3) Building
            var buildingIdByCell = new int[size * size];
            for (int i = 0; i < buildingIdByCell.Length; i++) buildingIdByCell[i] = -1;
            // Walls a building shares with a neighbour (same two nodes) stay put; its free walls are pulled in by
            // AlleyInset so real narrow gaps between buildings (3–5 m alleys) survive the 2.5 m grid.
            var wallCount = new Dictionary<(long, long, long, long), int>();
            foreach (var rings in buildings)
                foreach (var ring in rings)
                    for (int k = 0; k + 1 < ring.Count; k++)
                    {
                        var key = WallKey(ring[k], ring[k + 1]);
                        wallCount[key] = wallCount.TryGetValue(key, out int c) ? c + 1 : 1;
                    }
            var free = new List<(Vector2 a, Vector2 b)>();
            for (int b = 0; b < buildings.Count; b++)
            {
                int id = b;
                free.Clear();
                foreach (var ring in buildings[b])
                    for (int k = 0; k + 1 < ring.Count; k++)
                        if (wallCount[WallKey(ring[k], ring[k + 1])] == 1) free.Add((ring[k], ring[k + 1]));
                var freeWalls = free.ToArray();
                CellPainter.FillPolygon(buildings[b], size, i =>
                {
                    var center = new Vector2(i % size + 0.5f, i / size + 0.5f);
                    foreach (var w in freeWalls)
                        if (DistanceToSegment(center, w.a, w.b) < AlleyInset) return;
                    cells[i] = (byte)CellType.Building;
                    buildingIdByCell[i] = id;
                });
            }

            // 4) Road, 5) Bridge
            foreach (var w in data.Ways)
            {
                float width = RoadWidth(w.Tags);
                if (width <= 0f || IsTunnel(w.Tags) || IsBridge(w.Tags)) continue;
                DrawWay(w, width, proj, size, i => cells[i] = (byte)CellType.Road);
            }
            foreach (var w in data.Ways)
            {
                float width = RoadWidth(w.Tags);
                if (width <= 0f || IsTunnel(w.Tags) || !IsBridge(w.Tags)) continue;
                DrawWay(w, width, proj, size, i => cells[i] = (byte)CellType.Bridge);
            }

            if (cellsOnly) return map;
            FinalizeBuildings(map, buildingIdByCell, buildingOsmIds, buildingTags, buildings);
            ComputeNearestRoads(map);
            return map;
        }

        /// <summary>Free (not shared) building walls are pulled in by this many cells (0.3 × 2.5 m = 0.75 m).</summary>
        public const float AlleyInset = 0.3f;

        static (long, long, long, long) WallKey(Vector2 p, Vector2 q)
        {
            long ax = (long)Mathf.Round(p.x * 1000f), az = (long)Mathf.Round(p.y * 1000f);
            long bx = (long)Mathf.Round(q.x * 1000f), bz = (long)Mathf.Round(q.y * 1000f);
            return ax < bx || (ax == bx && az <= bz) ? (ax, az, bx, bz) : (bx, bz, ax, az);
        }

        static float DistanceToSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            var ab = b - a;
            float len2 = ab.sqrMagnitude;
            float t = len2 > 1e-9f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / len2) : 0f;
            return Vector2.Distance(p, a + ab * t);
        }

        static List<Vector2> Project(List<GeoPoint> pts, GeoProjection proj)
        {
            var l = new List<Vector2>(pts.Count);
            foreach (var p in pts) l.Add(proj.ToCell(p));
            return l;
        }

        static string Tag(Dictionary<string, string> tags, string key)
        {
            string v;
            return tags.TryGetValue(key, out v) ? v : null;
        }

        static void Classify(Dictionary<string, string> tags, List<List<Vector2>> rings, long osmId,
            List<List<List<Vector2>>> green, List<List<List<Vector2>>> water,
            List<List<List<Vector2>>> buildings, List<long> buildingOsmIds, List<Dictionary<string, string>> buildingTags)
        {
            string building = Tag(tags, "building");
            if (building != null && building != "no")
            {
                buildings.Add(rings);
                buildingOsmIds.Add(osmId);
                buildingTags.Add(tags);
            }

            string landuse = Tag(tags, "landuse");
            string natural = Tag(tags, "natural");
            if (Tag(tags, "leisure") == "park" || landuse == "grass" || landuse == "forest" || natural == "wood")
                green.Add(rings);

            if (natural == "water" || Tag(tags, "waterway") == "riverbank" || landuse == "reservoir" || (Tag(tags, "water") != null && Tag(tags, "water") != "no"))
                water.Add(rings);
        }

        static bool IsTunnel(Dictionary<string, string> tags)
        {
            string v = Tag(tags, "tunnel");
            return v != null && v != "no";
        }

        static bool IsBridge(Dictionary<string, string> tags)
        {
            string v = Tag(tags, "bridge");
            return v != null && v != "no";
        }

        /// <summary>Yol genişliği (hücre); highway değilse 0.</summary>
        static float RoadWidth(Dictionary<string, string> tags)
        {
            string h = Tag(tags, "highway");
            if (h == null) return 0f;
            switch (h)
            {
                case "motorway": case "motorway_link": case "trunk": case "trunk_link":
                case "primary": case "primary_link":
                    return 4f;
                case "secondary": case "secondary_link": case "tertiary": case "tertiary_link":
                    return 3f;
                case "residential": case "unclassified": case "service": case "living_street":
                    return 2f;
                case "proposed": case "construction": case "platform": case "elevator":
                    return 0f;
                default: // footway, path, pedestrian, cycleway, steps ve diğer bilinmeyenler
                    return 1f;
            }
        }

        static float WaterLineWidth(Dictionary<string, string> tags)
        {
            switch (Tag(tags, "waterway"))
            {
                case "river": return 6f;
                case "canal": return 3f;
                case "stream": case "ditch": case "drain": return 1f;
                default: return 0f;
            }
        }

        static void DrawWay(OsmWay w, float width, GeoProjection proj, int size, System.Action<int> paint)
        {
            if (w.Geometry.Count == 0) return;
            if (w.Geometry.Count == 1)
            {
                var p = proj.ToCell(w.Geometry[0]);
                CellPainter.DrawLine(p, p, width, size, paint);
                return;
            }
            var prev = proj.ToCell(w.Geometry[0]);
            for (int i = 1; i < w.Geometry.Count; i++)
            {
                var cur = proj.ToCell(w.Geometry[i]);
                CellPainter.DrawLine(prev, cur, width, size, paint);
                prev = cur;
            }
        }

        /// <summary>Kıyı çizgisi maskesi çizilir; her segmentin sağına tohum atılır, maskeyi geçmeden taşırılıp Water yazılır.</summary>
        static void PaintSea(OsmData data, GeoProjection proj, int size, byte[] cells)
        {
            var mask = new bool[size * size];
            var seeds = new List<Vector2Int>();
            bool any = false;
            foreach (var w in data.Ways)
            {
                if (Tag(w.Tags, "natural") != "coastline" || w.Geometry.Count < 2) continue;
                any = true;
                var prev = proj.ToCell(w.Geometry[0]);
                for (int i = 1; i < w.Geometry.Count; i++)
                {
                    var cur = proj.ToCell(w.Geometry[i]);
                    CellPainter.DrawLine(prev, cur, 1f, size, k => mask[k] = true);

                    Vector2 a = prev, b = cur;
                    if (CellPainter.ClipSegment(ref a, ref b, size))
                    {
                        Vector2 d = b - a;
                        if (d.sqrMagnitude > 1e-6f)
                        {
                            d.Normalize();
                            var seed = (a + b) * 0.5f + new Vector2(d.y, -d.x) * 1.5f; // sağ dikme (kara solda)
                            seeds.Add(new Vector2Int(Mathf.FloorToInt(seed.x), Mathf.FloorToInt(seed.y)));
                        }
                    }
                    prev = cur;
                }
            }
            if (!any) return;
            var sea = CellPainter.FloodFill(mask, size, seeds);
            for (int i = 0; i < sea.Length; i++)
                if (sea[i]) cells[i] = (byte)CellType.Water;
        }

        /// <summary>Üzerine yol/su boyanan bina hücrelerini temizler, hücresiz binaları eler ve indeksleri sıkıştırır.</summary>
        static void FinalizeBuildings(CityMap map, int[] idByCell, List<long> osmIds, List<Dictionary<string, string>> tags,
            List<List<List<Vector2>>> shapes)
        {
            int size = map.Size;
            var counts = new int[osmIds.Count];
            var minX = new int[osmIds.Count]; var minZ = new int[osmIds.Count];
            var maxX = new int[osmIds.Count]; var maxZ = new int[osmIds.Count];
            for (int b = 0; b < osmIds.Count; b++) { minX[b] = minZ[b] = int.MaxValue; maxX[b] = maxZ[b] = int.MinValue; }

            for (int i = 0; i < idByCell.Length; i++)
            {
                int b = idByCell[i];
                if (b < 0) continue;
                if (map.Cells[i] != (byte)CellType.Building) { idByCell[i] = -1; continue; }
                int x = i % size, z = i / size;
                counts[b]++;
                if (x < minX[b]) minX[b] = x;
                if (x > maxX[b]) maxX[b] = x;
                if (z < minZ[b]) minZ[b] = z;
                if (z > maxZ[b]) maxZ[b] = z;
            }

            var remap = new int[osmIds.Count];
            for (int b = 0; b < osmIds.Count; b++)
            {
                if (counts[b] == 0) { remap[b] = -1; continue; }
                remap[b] = map.Buildings.Count;
                map.Buildings.Add(new BuildingInfo
                {
                    Id = remap[b],
                    OsmId = osmIds[b],
                    CellCount = counts[b],
                    Bounds = new RectInt(minX[b], minZ[b], maxX[b] - minX[b] + 1, maxZ[b] - minZ[b] + 1),
                    HeightMeters = BuildingKinds.HeightFromTags(tags[b]),
                    Kind = BuildingKinds.FromTags(tags[b]),
                    Shape = shapes[b].ConvertAll(r => r.ToArray())
                });
            }
            for (int i = 0; i < idByCell.Length; i++)
                map.BuildingByCell[i] = idByCell[i] < 0 ? -1 : remap[idByCell[i]];
        }

        const int NearestRoadRadius = 40;

        /// <summary>Her bina için sınır kutusunun merkezine en yakın Road hücresi (40 hücre yarıçap, yoksa (-1,-1)).</summary>
        static void ComputeNearestRoads(CityMap map)
        {
            int size = map.Size;
            foreach (var b in map.Buildings)
            {
                int cx = b.Bounds.x + b.Bounds.width / 2;
                int cz = b.Bounds.y + b.Bounds.height / 2;
                int x0 = Mathf.Max(0, b.Bounds.xMin - NearestRoadRadius), x1 = Mathf.Min(size - 1, b.Bounds.xMax - 1 + NearestRoadRadius);
                int z0 = Mathf.Max(0, b.Bounds.yMin - NearestRoadRadius), z1 = Mathf.Min(size - 1, b.Bounds.yMax - 1 + NearestRoadRadius);
                long best = long.MaxValue;
                var bestCell = new Vector2Int(-1, -1);
                for (int z = z0; z <= z1; z++)
                {
                    for (int x = x0; x <= x1; x++)
                    {
                        if (map.Cells[z * size + x] != (byte)CellType.Road) continue;
                        // Bina kenarına uzaklık (bina içindeyse 0), yarıçap kutusu dışını ele.
                        int dx = Mathf.Max(b.Bounds.xMin - x, 0, x - (b.Bounds.xMax - 1));
                        int dz = Mathf.Max(b.Bounds.yMin - z, 0, z - (b.Bounds.yMax - 1));
                        if (dx > NearestRoadRadius || dz > NearestRoadRadius) continue;
                        long d = (long)dx * dx + (long)dz * dz;
                        long dc = (long)(x - cx) * (x - cx) + (long)(z - cz) * (z - cz);
                        long key = d * 1000000L + dc; // önce kenar uzaklığı, eşitlikte merkez uzaklığı
                        if (key < best) { best = key; bestCell = new Vector2Int(x, z); }
                    }
                }
                b.NearestRoadCell = bestCell;
            }
        }
    }
}
