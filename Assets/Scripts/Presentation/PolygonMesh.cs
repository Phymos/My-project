using System.Collections.Generic;
using UnityEngine;

namespace HordeSimulator.Presentation
{
    /// <summary>
    /// Extrudes a simple polygon (one ring, map cell units) into a prism: an ear-clipped roof and one wall per
    /// edge, flat normals. Used to draw buildings with their real OSM footprint instead of grid cells.
    /// </summary>
    public static class PolygonMesh
    {
        /// <summary>
        /// Appends the prism of <paramref name="ring"/> (height <paramref name="height"/>, shifted by
        /// <paramref name="offset"/>) to the lists. Returns false (and adds nothing) if the ring can't be
        /// triangulated (degenerate / self-intersecting); the caller should then fall back to cell boxes.
        /// </summary>
        public static bool AddPrism(List<Vector3> verts, List<Vector3> normals, List<int> indices,
            Vector2[] ring, float height, Vector2 offset)
        {
            var pts = Clean(ring);
            if (pts.Count < 3) return false;
            if (SignedArea(pts) < 0f) pts.Reverse(); // counter-clockwise (x east, z north)

            var tris = new List<int>();
            if (!EarClip(pts, tris)) return false;

            // roof (clockwise seen from above = front face in Unity for this convention)
            int roof = verts.Count;
            foreach (var p in pts)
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

            // walls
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
            return true;
        }

        public static int VertexCount(Vector2[] ring) => ring.Length * 5;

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

        /// <summary>Ear clipping of a counter-clockwise simple polygon; triangles are CCW index triples.</summary>
        private static bool EarClip(List<Vector2> pts, List<int> tris)
        {
            var idx = new List<int>(pts.Count);
            for (int i = 0; i < pts.Count; i++) idx.Add(i);
            int guard = pts.Count * pts.Count + 10;
            while (idx.Count > 3 && guard-- > 0)
            {
                bool clipped = false;
                for (int i = 0; i < idx.Count; i++)
                {
                    int ia = idx[(i - 1 + idx.Count) % idx.Count], ib = idx[i], ic = idx[(i + 1) % idx.Count];
                    var a = pts[ia]; var b = pts[ib]; var c = pts[ic];
                    if (Cross(b - a, c - b) <= 0f) continue; // reflex
                    bool inside = false;
                    for (int j = 0; j < idx.Count && !inside; j++)
                    {
                        int ip = idx[j];
                        if (ip == ia || ip == ib || ip == ic) continue;
                        inside = InTriangle(pts[ip], a, b, c);
                    }
                    if (inside) continue;
                    tris.Add(ia); tris.Add(ib); tris.Add(ic);
                    idx.RemoveAt(i);
                    clipped = true;
                    break;
                }
                if (!clipped) return false;
            }
            if (idx.Count == 3) { tris.Add(idx[0]); tris.Add(idx[1]); tris.Add(idx[2]); }
            return tris.Count >= 3;
        }

        private static bool InTriangle(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
        {
            float d1 = Cross(b - a, p - a), d2 = Cross(c - b, p - b), d3 = Cross(a - c, p - c);
            return d1 >= 0f && d2 >= 0f && d3 >= 0f;
        }
    }
}
