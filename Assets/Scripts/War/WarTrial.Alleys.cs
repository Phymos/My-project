using System.Collections.Generic;
using HordeSimulator.Map;
using HordeSimulator.Presentation;
using UnityEngine;

namespace HordeSimulator.War
{
    /// <summary>
    /// The town's narrowest alleys are made a little wider for the battle (2026-12-05, Yavuz: "epik savaş yerine
    /// klastrofobi"). An alley one or two cells wide (up to 5 m) gets the houses along it cut back by a cell on its
    /// side: it becomes three or four cells wide, room for a small regiment. The houses are cut, not moved: their
    /// drawn footprint is clipped by a line along the alley, the cells behind that line are theirs as before. A house
    /// that would keep less than MinKept of itself is taken away. Main streets, squares and the country are as
    /// they were; the city map is restored when the battle ends.
    /// </summary>
    public partial class WarTrial
    {
        /// <summary>Alleys this wide (cells) or narrower get wider.</summary>
        private const int NarrowAlley = 2;
        /// <summary>A house keeping less than this share of its footprint is taken away instead.</summary>
        private const float MinKept = 0.4f;

        /// <summary>Footprints changed for the battle, to put back after it.</summary>
        private readonly Dictionary<int, List<Vector2[]>> _shapesBefore = new Dictionary<int, List<Vector2[]>>();

        /// <summary>
        /// Cuts the houses back along the town's narrow alleys; returns the cells opened (null if none). `walk` is
        /// the battle's ground before it.
        /// </summary>
        private bool[] WidenAlleys(bool[] walk)
        {
            if (_city.Fort == null || _city.BuildingByCell == null) return null;
            int n = _w * _w;
            var inside = Inside();
            // distance (8-neighbour steps) to the nearest cell one cannot walk on, up to 3
            var clear = new byte[n];
            var q = new Queue<int>();
            for (int i = 0; i < n; i++)
            {
                if (walk[i]) clear[i] = 255;
                else q.Enqueue(i);
            }
            while (q.Count > 0)
            {
                int c = q.Dequeue();
                int d = clear[c] + 1;
                if (d > 3) continue;
                int x = c % _w, z = c / _w;
                for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = x + dx, nz = z + dz;
                    if (nx < 0 || nz < 0 || nx >= _w || nz >= _w) continue;
                    int nc = nz * _w + nx;
                    if (clear[nc] <= d) continue;
                    clear[nc] = (byte)d;
                    q.Enqueue(nc);
                }
            }
            // a narrow alley cell: in the town, and nothing around it is farther than a cell from a house
            // (a street three cells wide has its middle two away)
            var narrow = new bool[n];
            for (int z = 1; z < _w - 1; z++)
            for (int x = 1; x < _w - 1; x++)
            {
                int c = z * _w + x;
                if (!walk[c] || !inside[c]) continue;
                int most = 0;
                for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int nc = (z + dz) * _w + x + dx;
                    if (walk[nc]) most = Mathf.Max(most, clear[nc]);
                }
                narrow[c] = most * 2 - 1 <= NarrowAlley;
            }
            // each house beside one: the directions (of 8) its narrow alleys lie in, from the house's cells
            int count = _city.Buildings.Count;
            var dirs = new Dictionary<int, int[]>();
            for (int z = 1; z < _w - 1; z++)
            for (int x = 1; x < _w - 1; x++)
            {
                int c = z * _w + x;
                int b = _city.BuildingByCell[c];
                if (b < 0 || b >= count || walk[c] || !inside[c]) continue;
                var info = _city.Buildings[b];
                if (info.Fortification != Fortification.None || CityView.Hidden.Contains(b)) continue;
                for (int k = 0; k < 4; k++)
                {
                    int dx = k == 0 ? 1 : k == 1 ? -1 : 0, dz = k == 2 ? 1 : k == 3 ? -1 : 0;
                    if (!narrow[(z + dz) * _w + x + dx]) continue;
                    if (!dirs.TryGetValue(b, out var votes)) dirs[b] = votes = new int[4];
                    votes[k]++;
                }
            }
            if (dirs.Count == 0) return null;

            var opened = new bool[n];
            int cut = 0, gone = 0, cells = 0;
            var mine = new List<int>();
            foreach (var kv in dirs)
            {
                int b = kv.Key;
                var info = _city.Buildings[b];
                mine.Clear();
                var bounds = info.Bounds;
                for (int z = Mathf.Max(0, bounds.yMin); z < Mathf.Min(_w, bounds.yMax); z++)
                for (int x = Mathf.Max(0, bounds.xMin); x < Mathf.Min(_w, bounds.xMax); x++)
                    if (_city.BuildingByCell[z * _w + x] == b && !walk[z * _w + x]) mine.Add(z * _w + x);
                if (mine.Count == 0) continue;
                // the house's side on each alley (two cells of it along the alley at least): one cell of it goes
                var keep = new bool[mine.Count];
                for (int i = 0; i < keep.Length; i++) keep[i] = true;
                var cuts = new List<(Vector2 nrm, float at)>();
                for (int k = 0; k < 4; k++)
                {
                    if (kv.Value[k] < 2) continue;
                    var nrm = k == 0 ? Vector2.right : k == 1 ? Vector2.left : k == 2 ? Vector2.up : Vector2.down;
                    float edge = float.MinValue;
                    foreach (int c in mine) edge = Mathf.Max(edge, Vector2.Dot(new Vector2(c % _w + 0.5f, c / _w + 0.5f), nrm));
                    // the cells of its outer row on that side go; the drawn wall moves in to the next row's edge
                    float line = edge - 0.5f;
                    cuts.Add((nrm, line));
                    for (int i = 0; i < mine.Count; i++)
                    {
                        int c = mine[i];
                        if (Vector2.Dot(new Vector2(c % _w + 0.5f, c / _w + 0.5f), nrm) > line) keep[i] = false;
                    }
                }
                if (cuts.Count == 0) continue;
                int kept = 0;
                foreach (bool k in keep) if (k) kept++;
                bool away = kept < MinKept * mine.Count || info.Shape == null || info.Shape.Count == 0;
                List<Vector2> ring = null;
                if (!away)
                {
                    ring = new List<Vector2>(info.Shape[0]);
                    foreach (var (nrm, line) in cuts) ring = ClipHalf(ring, nrm, line);
                    away = ring.Count < 3 || Area(ring) < MinKept * Area(new List<Vector2>(info.Shape[0]));
                }
                if (away)
                {
                    CityView.Hidden.Add(b);
                    foreach (int c in mine) opened[c] = true;
                    cells += mine.Count;
                    gone++;
                    continue;
                }
                _shapesBefore[b] = info.Shape;
                info.Shape = new List<Vector2[]> { ring.ToArray() }; // courtyards of a cut house are not kept
                for (int i = 0; i < mine.Count; i++)
                    if (!keep[i]) { opened[mine[i]] = true; cells++; }
                cut++;
            }
            Debug.Log($"[WarTrial] Dar sokaklar genişletildi: {cut} ev kırpıldı, {gone} ev kaldırıldı, {cells} hücre açıldı");
            return opened;
        }

        /// <summary>The city's house footprints as they were before the battle.</summary>
        private void RestoreAlleys()
        {
            if (_city != null)
                foreach (var kv in _shapesBefore)
                    if (kv.Key >= 0 && kv.Key < _city.Buildings.Count) _city.Buildings[kv.Key].Shape = kv.Value;
            _shapesBefore.Clear();
        }

        /// <summary>The part of a polygon on the side dot(p, nrm) &lt;= line (Sutherland-Hodgman, one edge).</summary>
        private static List<Vector2> ClipHalf(List<Vector2> poly, Vector2 nrm, float line)
        {
            var o = new List<Vector2>(poly.Count + 2);
            for (int i = 0; i < poly.Count; i++)
            {
                var a = poly[i];
                var b = poly[(i + 1) % poly.Count];
                float da = Vector2.Dot(a, nrm) - line, db = Vector2.Dot(b, nrm) - line;
                if (da <= 0f) o.Add(a);
                if ((da < 0f && db > 0f) || (da > 0f && db < 0f)) o.Add(a + (b - a) * (da / (da - db)));
            }
            return o;
        }

        private static float Area(List<Vector2> p)
        {
            float s = 0f;
            for (int i = 0; i < p.Count; i++)
            {
                var a = p[i];
                var b = p[(i + 1) % p.Count];
                s += a.x * b.y - b.x * a.y;
            }
            return Mathf.Abs(s) * 0.5f;
        }
    }
}
