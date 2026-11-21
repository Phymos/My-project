using System.Collections.Generic;
using UnityEngine;

namespace HordeSimulator.Presentation
{
    /// <summary>
    /// Extrudes a building footprint (map cell units) into a prism: an ear-clipped flat roof and one wall per
    /// edge, flat normals. Footprints may have several outer rings and courtyards (OSM multipolygons): rings
    /// inside an odd number of other rings are holes, each joined to its outer ring by a bridge edge before
    /// ear clipping. Used to draw buildings with their real shape instead of grid cells.
    /// </summary>
    public static class PolygonMesh
    {
        /// <summary>One simple ring (no holes).</summary>
        public static bool AddPrism(List<Vector3> verts, List<Vector3> normals, List<int> indices,
            Vector2[] ring, float height, Vector2 offset) =>
            AddPrism(verts, normals, indices, new List<Vector2[]> { ring }, height, offset);

        /// <summary>
        /// Appends the prism of <paramref name="rings"/> (height <paramref name="height"/>, shifted by
        /// <paramref name="offset"/>). Returns false (and adds nothing) only when no ring has three distinct
        /// points; a self-intersecting ring still gets a roof (best effort), so callers rarely need cell boxes.
        /// </summary>
        public static bool AddPrism(List<Vector3> verts, List<Vector3> normals, List<int> indices,
            List<Vector2[]> rings, float height, Vector2 offset)
        {
            if (rings == null) return false;
            var clean = new List<List<Vector2>>();
            foreach (var r in rings)
            {
                if (r == null) continue;
                var c = Clean(r);
                if (c.Count >= 3 && Mathf.Abs(SignedArea(c)) > 1e-4f) clean.Add(c);
            }
            if (clean.Count == 0) return false;

            // even nesting depth = outer (counter-clockwise), odd = hole (clockwise) of the smallest outer around it
            var depth = new int[clean.Count];
            for (int i = 0; i < clean.Count; i++)
                for (int j = 0; j < clean.Count; j++)
                    if (i != j && Contains(clean[j], clean[i][0])) depth[i]++;
            var outers = new List<int>();
            for (int i = 0; i < clean.Count; i++)
            {
                bool hole = (depth[i] & 1) == 1;
                float area = SignedArea(clean[i]);
                if (hole ? area > 0f : area < 0f) clean[i].Reverse();
                if (!hole) outers.Add(i);
            }
            var holesOf = new Dictionary<int, List<List<Vector2>>>();
            foreach (int o in outers) holesOf[o] = new List<List<Vector2>>();
            for (int i = 0; i < clean.Count; i++)
            {
                if ((depth[i] & 1) == 0) continue;
                int best = -1;
                float bestArea = float.MaxValue;
                foreach (int o in outers)
                {
                    float a = Mathf.Abs(SignedArea(clean[o]));
                    if (a < bestArea && Contains(clean[o], clean[i][0])) { best = o; bestArea = a; }
                }
                if (best >= 0) holesOf[best].Add(clean[i]);
            }

            foreach (int o in outers)
            {
                // roof
                var poly = Bridge(clean[o], holesOf[o]);
                var tris = new List<int>();
                EarClip(poly, tris);
                int roof = verts.Count;
                foreach (var p in poly)
                {
                    verts.Add(new Vector3(p.x + offset.x, height, p.y + offset.y));
                    normals.Add(Vector3.up);
                }
                for (int t = 0; t < tris.Count; t += 3)
                {
                    indices.Add(roof + tris[t]);
                    indices.Add(roof + tris[t + 2]);
                    indices.Add(roof + tris[t + 1]);
                }
                // walls: outer CCW and holes CW both keep the building on their left, so (d.y, -d.x) faces out
                AddWalls(verts, normals, indices, clean[o], height, offset);
                foreach (var h in holesOf[o]) AddWalls(verts, normals, indices, h, height, offset);
            }
            return true;
        }

        public static int VertexCount(Vector2[] ring) => ring.Length * 5;

        public static int VertexCount(List<Vector2[]> rings)
        {
            int n = 0;
            if (rings != null) foreach (var r in rings) if (r != null) n += r.Length * 5 + 2;
            return n;
        }

        private static void AddWalls(List<Vector3> verts, List<Vector3> normals, List<int> indices,
            List<Vector2> pts, float height, Vector2 offset)
        {
            for (int k = 0; k < pts.Count; k++)
            {
                var a = pts[k] + offset;
                var b = pts[(k + 1) % pts.Count] + offset;
                var d = b - a;
                if (d.sqrMagnitude < 1e-8f) continue;
                var n = new Vector3(d.y, 0f, -d.x).normalized;
                int s = verts.Count;
                verts.Add(new Vector3(a.x, 0f, a.y));
                verts.Add(new Vector3(a.x, height, a.y));
                verts.Add(new Vector3(b.x, height, b.y));
                verts.Add(new Vector3(b.x, 0f, b.y));
                for (int q = 0; q < 4; q++) normals.Add(n);
                indices.Add(s); indices.Add(s + 1); indices.Add(s + 2);
                indices.Add(s); indices.Add(s + 2); indices.Add(s + 3);
            }
        }

        private static List<Vector2> Clean(Vector2[] ring)
        {
            var pts = new List<Vector2>(ring.Length);
            foreach (var p in ring)
                if (pts.Count == 0 || (pts[pts.Count - 1] - p).sqrMagnitude > 1e-6f) pts.Add(p);
            if (pts.Count > 1 && (pts[0] - pts[pts.Count - 1]).sqrMagnitude < 1e-6f) pts.RemoveAt(pts.Count - 1);
            // drop collinear points (cleaner roofs, fewer ears to test)
            for (int i = pts.Count - 1; i >= 0 && pts.Count > 3; i--)
            {
                var a = pts[(i - 1 + pts.Count) % pts.Count];
                var b = pts[i];
                var c = pts[(i + 1) % pts.Count];
                if (Mathf.Abs(Cross(b - a, c - b)) < 1e-6f) pts.RemoveAt(i);
            }
            return pts;
        }

        private static float SignedArea(List<Vector2> p)
        {
            float a = 0f;
            for (int i = 0; i < p.Count; i++)
            {
                var u = p[i];
                var v = p[(i + 1) % p.Count];
                a += u.x * v.y - v.x * u.y;
            }
            return a * 0.5f;
        }

        private static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;

        private static bool Contains(List<Vector2> r, Vector2 p)
        {
            bool c = false;
            for (int i = 0, j = r.Count - 1; i < r.Count; j = i++)
                if ((r[i].y > p.y) != (r[j].y > p.y) &&
                    p.x < (r[j].x - r[i].x) * (p.y - r[i].y) / (r[j].y - r[i].y) + r[i].x)
                    c = !c;
            return c;
        }

        /// <summary>
        /// Joins every hole to the outer ring with a two-way bridge edge (rightmost hole first, its rightmost
        /// vertex to the nearest outer vertex that the bridge reaches without crossing any edge).
        /// </summary>
        private static List<Vector2> Bridge(List<Vector2> outer, List<List<Vector2>> holes)
        {
            var poly = new List<Vector2>(outer);
            if (holes.Count == 0) return poly;
            var order = new List<List<Vector2>>(holes);
            order.Sort((a, b) => MaxX(b).CompareTo(MaxX(a)));
            for (int h = 0; h < order.Count; h++)
            {
                var hole = order[h];
                int m = 0;
                for (int i = 1; i < hole.Count; i++) if (hole[i].x > hole[m].x) m = i;
                var mp = hole[m];

                // candidate outer vertices, nearest first
                var cand = new List<int>(poly.Count);
                for (int i = 0; i < poly.Count; i++) cand.Add(i);
                cand.Sort((a, b) => (poly[a] - mp).sqrMagnitude.CompareTo((poly[b] - mp).sqrMagnitude));
                int pick = cand[0];
                foreach (int i in cand)
                {
                    if (Visible(mp, poly[i], poly, order, h)) { pick = i; break; }
                }

                var merged = new List<Vector2>(poly.Count + hole.Count + 2);
                for (int i = 0; i <= pick; i++) merged.Add(poly[i]);
                for (int k = 0; k <= hole.Count; k++) merged.Add(hole[(m + k) % hole.Count]);
                merged.Add(poly[pick]);
                for (int i = pick + 1; i < poly.Count; i++) merged.Add(poly[i]);
                poly = merged;
            }
            return poly;
        }

        private static float MaxX(List<Vector2> r)
        {
            float m = float.MinValue;
            foreach (var p in r) m = Mathf.Max(m, p.x);
            return m;
        }

        /// <summary>Segment a-b crosses no edge of the polygon so far nor of the holes still to join.</summary>
        private static bool Visible(Vector2 a, Vector2 b, List<Vector2> poly, List<List<Vector2>> holes, int fromHole)
        {
            if (Crosses(a, b, poly)) return false;
            for (int h = fromHole; h < holes.Count; h++) if (Crosses(a, b, holes[h])) return false;
            return true;
        }

        private static bool Crosses(Vector2 a, Vector2 b, List<Vector2> ring)
        {
            for (int i = 0; i < ring.Count; i++)
            {
                var c = ring[i];
                var d = ring[(i + 1) % ring.Count];
                // edges sharing an end point with the bridge don't count
                if ((c - a).sqrMagnitude < 1e-8f || (c - b).sqrMagnitude < 1e-8f ||
                    (d - a).sqrMagnitude < 1e-8f || (d - b).sqrMagnitude < 1e-8f) continue;
                if (SegmentsCross(a, b, c, d)) return true;
            }
            return false;
        }

        private static bool SegmentsCross(Vector2 p1, Vector2 p2, Vector2 q1, Vector2 q2)
        {
            float d1 = Cross(p2 - p1, q1 - p1), d2 = Cross(p2 - p1, q2 - p1);
            float d3 = Cross(q2 - q1, p1 - q1), d4 = Cross(q2 - q1, p2 - q1);
            return ((d1 > 0f && d2 < 0f) || (d1 < 0f && d2 > 0f)) && ((d3 > 0f && d4 < 0f) || (d3 < 0f && d4 > 0f));
        }

        /// <summary>
        /// Ear clipping of a counter-clockwise polygon (bridged holes allowed: duplicate positions are ignored
        /// in the containment test). When no clean ear is left (self-intersecting input) the next convex vertex
        /// is clipped anyway, so the roof is always complete.
        /// </summary>
        private static void EarClip(List<Vector2> pts, List<int> tris)
        {
            var idx = new List<int>(pts.Count);
            for (int i = 0; i < pts.Count; i++) idx.Add(i);
            var reflex = new List<int>();
            int start = 0;
            while (idx.Count > 3)
            {
                int n = idx.Count;
                reflex.Clear();
                for (int i = 0; i < n; i++)
                {
                    var a = pts[idx[(i - 1 + n) % n]]; var b = pts[idx[i]]; var c = pts[idx[(i + 1) % n]];
                    if (Cross(b - a, c - b) <= 0f) reflex.Add(idx[i]);
                }

                int ear = -1, convex = -1;
                for (int k = 0; k < n && ear < 0; k++)
                {
                    int i = (start + k) % n;
                    int ia = idx[(i - 1 + n) % n], ib = idx[i], ic = idx[(i + 1) % n];
                    var a = pts[ia]; var b = pts[ib]; var c = pts[ic];
                    if (Cross(b - a, c - b) <= 0f) continue; // reflex or flat
                    if (convex < 0) convex = i;
                    bool inside = false;
                    foreach (int ip in reflex)
                    {
                        var p = pts[ip];
                        if (Same(p, a) || Same(p, b) || Same(p, c)) continue;
                        if (InTriangle(p, a, b, c)) { inside = true; break; }
                    }
                    if (!inside) ear = i;
                }
                if (ear < 0) ear = convex >= 0 ? convex : start % n; // degenerate input: keep going

                tris.Add(idx[(ear - 1 + n) % n]); tris.Add(idx[ear]); tris.Add(idx[(ear + 1) % n]);
                idx.RemoveAt(ear);
                start = ear % idx.Count;
            }
            if (idx.Count == 3) { tris.Add(idx[0]); tris.Add(idx[1]); tris.Add(idx[2]); }
        }

        private static bool Same(Vector2 a, Vector2 b) => (a - b).sqrMagnitude < 1e-8f;

        private static bool InTriangle(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
        {
            float d1 = Cross(b - a, p - a), d2 = Cross(c - b, p - b), d3 = Cross(a - c, p - c);
            return d1 >= 0f && d2 >= 0f && d3 >= 0f;
        }
    }
}
