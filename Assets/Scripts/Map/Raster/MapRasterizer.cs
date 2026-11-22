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
                var fine = RasterizeCore(data, centerLat, centerLon, size * detailScale, metersPerCell / detailScale, cellsOnly: true,
                    widthScale: detailScale); // way widths are in game cells: keep their real width
                map.Detail = fine.Cells;
                map.DetailScale = detailScale;
            }
            return map;
        }

        static CityMap RasterizeCore(OsmData data, double centerLat, double centerLon, int size, float metersPerCell, bool cellsOnly,
            float widthScale = 1f)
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
                float width = WaterLineWidth(w.Tags) * widthScale;
                if (width <= 0f || IsTunnel(w.Tags)) continue;
                DrawWay(w, width, proj, size, i => cells[i] = (byte)CellType.Water);
            }
            PaintSea(data, proj, size, cells);

            // drawing only (the detail raster): pedestrian squares are filled areas, not a ring of path
            if (cellsOnly)
                foreach (var w in data.Ways)
                {
                    if (!w.IsClosed || !IsPedestrianArea(w.Tags)) continue;
                    CellPainter.FillPolygon(new List<List<Vector2>> { Project(w.Geometry, proj) }, size, i =>
                    {
                        if (cells[i] != (byte)CellType.Water) cells[i] = (byte)CellType.Road;
                    });
                }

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
            // the footprint itself shrinks (free walls only): the same shape is rasterized AND drawn, so every
            // gap the player sees between two buildings is a gap the horde can walk through. Exception: where the
            // inset folds a curved facade over itself, the drawing gets an unfolded version (a folded ring can't
            // be roofed) while the cells keep the old inset, so alleys and balance stay exactly as they were.
            float inset = FreeWallInsetMeters / metersPerCell;
            var drawn = new List<List<List<Vector2>>>(buildings.Count);
            for (int b = 0; b < buildings.Count; b++)
            {
                var d = new List<List<Vector2>>(buildings[b].Count);
                for (int r = 0; r < buildings[b].Count; r++)
                {
                    var raster = InsetFreeWalls(buildings[b][r], inset, wallCount, 3f);
                    d.Add(SelfIntersects(raster) ? InsetForDrawing(buildings[b][r], inset, wallCount) : raster);
                    buildings[b][r] = raster;
                }
                drawn.Add(d);
            }
            for (int b = 0; b < buildings.Count; b++)
            {
                int id = b;
                CellPainter.FillPolygon(buildings[b], size, i =>
                {
                    cells[i] = (byte)CellType.Building;
                    buildingIdByCell[i] = id;
                });
            }

            // 4) Road, 5) Bridge
            foreach (var w in data.Ways)
            {
                float width = RoadWidth(w.Tags) * widthScale;
                if (width <= 0f || IsTunnel(w.Tags) || IsBridge(w.Tags)) continue;
                if (cellsOnly && NotDrawnAsRoad(w)) continue;
                DrawWay(w, width, proj, size, i => cells[i] = (byte)CellType.Road);
            }
            foreach (var w in data.Ways)
            {
                float width = RoadWidth(w.Tags) * widthScale;
                if (width <= 0f || IsTunnel(w.Tags) || !IsBridge(w.Tags)) continue;
                if (cellsOnly && NotDrawnAsRoad(w)) continue;
                DrawWay(w, width, proj, size, i => cells[i] = (byte)CellType.Bridge);
            }

            if (cellsOnly)
            {
                // a dual carriageway is two parallel ways: drawn, a thin sliver of paper ran down the middle of
                // the street. Close gaps up to ~4 m wide that have road on both sides (drawing only).
                CloseRoadGaps(cells, size, Mathf.Max(1, Mathf.RoundToInt(widthScale * 0.75f)));
                return map;
            }
            FinalizeBuildings(map, buildingIdByCell, buildingOsmIds, buildingTags, drawn);
            ComputeNearestRoads(map);
            RasterizeForts(data, proj, map);
            return map;
        }

        /// <summary>
        /// Walls, towers and gates at their real thickness into <see cref="CityMap.Fort"/>: areas are filled and
        /// their outline drawn ~1.2 cells wide, lines (a wall mapped as a way) drawn 1.4 cells wide, so a wall
        /// never has the pinholes the 2.5 m grid would leave. Gates are painted last: they win where they meet.
        /// </summary>
        static void RasterizeForts(OsmData data, GeoProjection proj, CityMap map)
        {
            int size = map.Size;
            map.Fort = new byte[size * size];
            map.FortId = new int[size * size];
            for (int i = 0; i < map.FortId.Length; i++) map.FortId[i] = -1;
            var items = new List<(Fortification kind, List<List<Vector2>> rings, bool closed, Dictionary<string, string> tags, long id)>();
            foreach (var w in data.Ways)
            {
                var kind = BuildingKinds.FortificationFromTags(w.Tags);
                if (kind == Fortification.None || w.Geometry.Count < 2) continue;
                items.Add((kind, new List<List<Vector2>> { Project(w.Geometry, proj) }, w.IsClosed, w.Tags, w.Id));
            }
            foreach (var r in data.Relations)
            {
                var kind = BuildingKinds.FortificationFromTags(r.Tags);
                if (kind == Fortification.None || Tag(r.Tags, "type") != "multipolygon") continue;
                var outer = new List<List<GeoPoint>>();
                foreach (var m in r.Members) if (m.Role != "inner") outer.Add(m.Geometry);
                var rings = new List<List<Vector2>>();
                foreach (var ring in RingAssembler.Join(outer)) rings.Add(Project(ring, proj));
                if (rings.Count > 0) items.Add((kind, rings, true, r.Tags, r.Id));
            }
            // walls first, then towers, then gates on top
            foreach (var order in new[] { Fortification.Wall, Fortification.Tower, Fortification.Gate })
                foreach (var it in items)
                {
                    if (it.kind != order) continue;
                    var info = new FortInfo
                    {
                        Id = map.Forts.Count, OsmId = it.id, Kind = it.kind, Name = Tag(it.tags, "name"),
                        HeightMeters = BuildingKinds.HeightFromTags(it.tags)
                    };
                    map.Forts.Add(info);
                    System.Action<int> paint = i =>
                    {
                        if (map.Fort[i] > (byte)it.kind) return;
                        if (map.Fort[i] == 0 || map.FortId[i] != info.Id) info.CellCount++;
                        map.Fort[i] = (byte)it.kind;
                        map.FortId[i] = info.Id;
                    };
                    if (it.closed) CellPainter.FillPolygon(it.rings, size, paint);
                    float width = it.closed ? 1.2f : 1.4f;
                    foreach (var ring in it.rings)
                        for (int k = 0; k + 1 < ring.Count; k++)
                            CellPainter.DrawLine(ring[k], ring[k + 1], width, size, paint);
                }
            OpenGatePassages(data, proj, map);
        }

        /// <summary>
        /// A gate is mapped as its tower; the wall line is often drawn straight through the road behind (or in
        /// front of) it, so breaking the door would open nothing. The road's own cells that cross wall or tower
        /// within a few cells of a gate become part of that gate: the passage runs right through.
        /// </summary>
        static void OpenGatePassages(OsmData data, GeoProjection proj, CityMap map)
        {
            int size = map.Size;
            bool anyGate = false;
            foreach (var f in map.Forts) if (f.Kind == Fortification.Gate) { anyGate = true; break; }
            if (!anyGate) return;
            var road = new bool[size * size];
            foreach (var w in data.Ways)
            {
                if (string.IsNullOrEmpty(Tag(w.Tags, "highway")) || w.Geometry.Count < 2) continue;
                var line = Project(w.Geometry, proj);
                for (int k = 0; k + 1 < line.Count; k++)
                    CellPainter.DrawLine(line[k], line[k + 1], 1.4f, size, i => road[i] = true);
            }
            // flood from every gate cell along road cells that are wall or tower, up to 5 cells out
            var dist = new Dictionary<int, int>();
            var q = new Queue<int>();
            for (int i = 0; i < map.Fort.Length; i++)
                if (map.Fort[i] == (byte)Fortification.Gate) { dist[i] = 0; q.Enqueue(i); }
            while (q.Count > 0)
            {
                int c = q.Dequeue();
                int d = dist[c];
                if (d >= 5) continue;
                int x = c % size, z = c / size;
                if (x > 0) Take(c, c - 1, d);
                if (x < size - 1) Take(c, c + 1, d);
                if (z > 0) Take(c, c - size, d);
                if (z < size - 1) Take(c, c + size, d);
            }

            void Take(int from, int c, int d)
            {
                if (dist.ContainsKey(c) || !road[c]) return;
                byte f = map.Fort[c];
                if (f != (byte)Fortification.Wall && f != (byte)Fortification.Tower) return;
                int gate = map.FortId[from];
                if (map.FortId[c] >= 0) map.Forts[map.FortId[c]].CellCount--;
                map.Fort[c] = (byte)Fortification.Gate;
                map.FortId[c] = gate;
                map.Forts[gate].CellCount++;
                dist[c] = d + 1;
                q.Enqueue(c);
            }
        }

        /// <summary>
        /// Free (not shared) building walls move inwards by this many meters: a 1 m real gap becomes a ~3 m
        /// walkable alley, row houses stay joined at their shared walls. Gameplay and drawing use the same shape.
        /// </summary>
        public const float FreeWallInsetMeters = 1.0f;

        /// <summary>
        /// Offsets the free edges of a ring inwards by <paramref name="d"/> (cell units); shared edges stay.
        /// Each vertex moves to the intersection of its two (possibly offset) edge lines, miter clamped.
        /// Falls back to the original ring when the result degenerates (tiny buildings).
        /// </summary>
        /// <summary>Drawing shape when the normal inset folds: a tighter miter, else the real footprint.</summary>
        static List<Vector2> InsetForDrawing(List<Vector2> ring, float d, Dictionary<(long, long, long, long), int> wallCount)
        {
            var r = InsetFreeWalls(ring, d, wallCount, 1f);
            return SelfIntersects(r) ? ring : r;
        }

        /// <summary>True if two non-adjacent edges of the ring cross.</summary>
        static bool SelfIntersects(List<Vector2> ring)
        {
            int n = ring.Count;
            if (n > 1 && (ring[0] - ring[n - 1]).sqrMagnitude < 1e-8f) n--;
            if (n < 4) return false;
            for (int i = 0; i < n; i++)
            {
                var a = ring[i]; var b = ring[(i + 1) % n];
                float minX = Mathf.Min(a.x, b.x), maxX = Mathf.Max(a.x, b.x), minY = Mathf.Min(a.y, b.y), maxY = Mathf.Max(a.y, b.y);
                for (int j = i + 2; j < n; j++)
                {
                    if (i == 0 && j == n - 1) continue;
                    var c = ring[j]; var e = ring[(j + 1) % n];
                    if (Mathf.Max(c.x, e.x) < minX || Mathf.Min(c.x, e.x) > maxX || Mathf.Max(c.y, e.y) < minY || Mathf.Min(c.y, e.y) > maxY) continue;
                    float d1 = Cross(b - a, c - a), d2 = Cross(b - a, e - a), d3 = Cross(e - c, a - c), d4 = Cross(e - c, b - c);
                    if (((d1 > 0f && d2 < 0f) || (d1 < 0f && d2 > 0f)) && ((d3 > 0f && d4 < 0f) || (d3 < 0f && d4 > 0f))) return true;
                }
            }
            return false;
        }

        static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;

        static List<Vector2> InsetFreeWalls(List<Vector2> ring, float d, Dictionary<(long, long, long, long), int> wallCount, float miter)
        {
            int n = ring.Count;
            bool closed = n > 1 && (ring[0] - ring[n - 1]).sqrMagnitude < 1e-8f;
            int m = closed ? n - 1 : n;
            if (m < 3 || d <= 0f) return ring;

            float area = 0f;
            for (int i = 0; i < m; i++) { var u = ring[i]; var v = ring[(i + 1) % m]; area += u.x * v.y - v.x * u.y; }
            float sign = area >= 0f ? 1f : -1f; // CCW: interior on the left

            var normal = new Vector2[m];
            var offset = new float[m];
            for (int e = 0; e < m; e++)
            {
                var a = ring[e]; var b = ring[(e + 1) % m];
                var dir = b - a;
                float len = dir.magnitude;
                normal[e] = len > 1e-6f ? new Vector2(-dir.y, dir.x) / len * sign : Vector2.zero;
                offset[e] = wallCount.TryGetValue(WallKey(a, b), out int c) && c > 1 ? 0f : d;
            }

            var result = new List<Vector2>(n);
            for (int i = 0; i < m; i++)
            {
                int ep = (i - 1 + m) % m, en = i;
                var p = ring[i];
                var a1 = ring[ep] + normal[ep] * offset[ep];
                var d1 = p - ring[ep];
                var a2 = p + normal[en] * offset[en];
                var d2 = ring[(i + 1) % m] - p;
                float cross = d1.x * d2.y - d1.y * d2.x;
                Vector2 q;
                if (Mathf.Abs(cross) < 1e-6f) q = p + (normal[ep] * offset[ep] + normal[en] * offset[en]) * 0.5f;
                else
                {
                    var w = a2 - a1;
                    float t = (w.x * d2.y - w.y * d2.x) / cross;
                    q = a1 + d1 * t;
                }
                var move = q - p;
                float limit = miter * d;
                if (move.sqrMagnitude > limit * limit) q = p + move.normalized * limit; // sharp corners
                result.Add(q);
            }
            if (closed) result.Add(result[0]);

            float newArea = 0f;
            for (int i = 0; i < m; i++) { var u = result[i]; var v = result[(i + 1) % m]; newArea += u.x * v.y - v.x * u.y; }
            if (newArea * area <= 0f || Mathf.Abs(newArea) < Mathf.Abs(area) * 0.25f) return ring; // collapsed
            return result;
        }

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

        /// <summary>
        /// Ways the drawing leaves out although the game walks them: OSM maps sidewalks, crossings and cycle
        /// tracks as separate lines beside the street (drawn, a street became three parallel strips tied together
        /// by crossings), plus steps and indoor corridors; a pedestrian area's outline is filled instead.
        /// The gameplay raster keeps all of them, so movement and balance do not change.
        /// </summary>
        static bool NotDrawnAsRoad(OsmWay w)
        {
            var tags = w.Tags;
            if (w.IsClosed && IsPedestrianArea(tags)) return true;
            switch (Tag(tags, "highway"))
            {
                case "steps": case "corridor": case "elevator": case "cycleway": return true;
            }
            switch (Tag(tags, "footway"))
            {
                case "sidewalk": case "crossing": case "traffic_island": case "link": return true;
            }
            switch (Tag(tags, "service"))
            {
                case "parking_aisle": case "driveway": return true;
            }
            string indoor = Tag(tags, "indoor");
            if (indoor != null && indoor != "no") return true;
            // short footpath stubs (a sidewalk's link to a door, a missing crossing tag): with the sidewalks gone
            // they were left as lone pale blobs and dead ends
            string h = Tag(tags, "highway");
            return (h == "footway" || h == "path" || h == "pedestrian") && LengthMeters(w) < 20.0;
        }

        /// <summary>Morphological closing (square, radius r) of the road mask; only plain ground turns into road.</summary>
        static void CloseRoadGaps(byte[] cells, int size, int r)
        {
            int n = size * size;
            var road = new bool[n];
            for (int i = 0; i < n; i++) road[i] = cells[i] == (byte)CellType.Road || cells[i] == (byte)CellType.Bridge;
            var grown = Dilate(road, size, r);
            // erosion = complement of the dilated complement
            for (int i = 0; i < n; i++) grown[i] = !grown[i];
            var closed = Dilate(grown, size, r);
            for (int i = 0; i < n; i++)
                if (!closed[i] && cells[i] == (byte)CellType.Ground) cells[i] = (byte)CellType.Road;
        }

        /// <summary>Separable square max filter: a running count over each row, then each column.</summary>
        static bool[] Dilate(bool[] src, int size, int r)
        {
            var tmp = new bool[src.Length];
            var dst = new bool[src.Length];
            for (int z = 0; z < size; z++)
            {
                int row = z * size, count = 0;
                for (int x = 0; x < System.Math.Min(r, size); x++) if (src[row + x]) count++;
                for (int x = 0; x < size; x++)
                {
                    int add = x + r, rem = x - r - 1;
                    if (add < size && src[row + add]) count++;
                    if (rem >= 0 && src[row + rem]) count--;
                    tmp[row + x] = count > 0;
                }
            }
            for (int x = 0; x < size; x++)
            {
                int count = 0;
                for (int z = 0; z < System.Math.Min(r, size); z++) if (tmp[z * size + x]) count++;
                for (int z = 0; z < size; z++)
                {
                    int add = z + r, rem = z - r - 1;
                    if (add < size && tmp[add * size + x]) count++;
                    if (rem >= 0 && tmp[rem * size + x]) count--;
                    dst[z * size + x] = count > 0;
                }
            }
            return dst;
        }

        static double LengthMeters(OsmWay w)
        {
            double len = 0;
            var g = w.Geometry;
            for (int i = 1; i < g.Count; i++)
            {
                double dy = (g[i].Lat - g[i - 1].Lat) * 111320.0;
                double dx = (g[i].Lon - g[i - 1].Lon) * 111320.0 * System.Math.Cos(g[i].Lat * System.Math.PI / 180.0);
                len += System.Math.Sqrt(dx * dx + dy * dy);
            }
            return len;
        }

        static bool IsPedestrianArea(Dictionary<string, string> tags)
        {
            string h = Tag(tags, "highway");
            return (h == "pedestrian" || h == "footway" || h == "path" || h == "service") && Tag(tags, "area") == "yes";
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
                    Shape = shapes[b].ConvertAll(r => r.ToArray()),
                    Name = Tag(tags[b], "name"),
                    Address = BuildingKinds.AddressFromTags(tags[b]),
                    Levels = BuildingKinds.LevelsFromTags(tags[b]),
                    TypeTag = Tag(tags[b], "building"),
                    Fortification = BuildingKinds.FortificationFromTags(tags[b])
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
