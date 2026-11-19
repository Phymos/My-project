using System;
using System.Collections.Generic;
using UnityEngine;

namespace HordeSimulator.Map
{
    /// <summary>Hücre ızgarasına geometri çizen düşük seviye yardımcılar. Koordinatlar hücre uzayındadır; hücre (x,z) merkezi (x+0.5, z+0.5).</summary>
    public static class CellPainter
    {
        /// <summary>Tüm halkalar birlikte, hücre merkezlerinde scanline ve çift-tek kuralıyla doldurur (iç halkalar boşluk kalır).</summary>
        public static void FillPolygon(List<List<Vector2>> rings, int size, Action<int> paint)
        {
            float minZ = float.MaxValue, maxZ = float.MinValue;
            foreach (var r in rings)
                foreach (var p in r) { if (p.y < minZ) minZ = p.y; if (p.y > maxZ) maxZ = p.y; }
            if (minZ > maxZ) return;
            int z0 = Mathf.Max(0, Mathf.FloorToInt(minZ));
            int z1 = Mathf.Min(size - 1, Mathf.CeilToInt(maxZ));
            var xs = new List<float>();
            for (int z = z0; z <= z1; z++)
            {
                float zc = z + 0.5f;
                xs.Clear();
                foreach (var r in rings)
                {
                    int n = r.Count;
                    for (int i = 0, j = n - 1; i < n; j = i++)
                    {
                        Vector2 a = r[j], b = r[i];
                        if ((a.y <= zc) == (b.y <= zc)) continue;
                        xs.Add(a.x + (zc - a.y) / (b.y - a.y) * (b.x - a.x));
                    }
                }
                xs.Sort();
                for (int k = 0; k + 1 < xs.Count; k += 2)
                {
                    int xa = Mathf.Max(0, Mathf.CeilToInt(xs[k] - 0.5f));
                    int xb = Mathf.Min(size - 1, Mathf.CeilToInt(xs[k + 1] - 0.5f) - 1);
                    for (int x = xa; x <= xb; x++) paint(z * size + x);
                }
            }
        }

        /// <summary>Segmenti [0,size] kutusuna kırpar (Liang-Barsky). Tamamen dışarıdaysa false.</summary>
        public static bool ClipSegment(ref Vector2 a, ref Vector2 b, int size)
        {
            float t0 = 0, t1 = 1;
            float dx = b.x - a.x, dz = b.y - a.y;
            if (!Clip(-dx, a.x, ref t0, ref t1)) return false;
            if (!Clip(dx, size - a.x, ref t0, ref t1)) return false;
            if (!Clip(-dz, a.y, ref t0, ref t1)) return false;
            if (!Clip(dz, size - a.y, ref t0, ref t1)) return false;
            var na = new Vector2(a.x + t0 * dx, a.y + t0 * dz);
            var nb = new Vector2(a.x + t1 * dx, a.y + t1 * dz);
            a = na; b = nb;
            return true;
        }

        static bool Clip(float p, float q, ref float t0, ref float t1)
        {
            if (p == 0) return q >= 0;
            float r = q / p;
            if (p < 0) { if (r > t1) return false; if (r > t0) t0 = r; }
            else { if (r < t0) return false; if (r < t1) t1 = r; }
            return true;
        }

        /// <summary>Kalınlıklı çizgi: merkezi segmente uzaklığı ≤ width/2 olan hücreler. width ≤ 1 için 8-komşulu Bresenham.</summary>
        public static void DrawLine(Vector2 a, Vector2 b, float widthCells, int size, Action<int> paint)
        {
            if (widthCells <= 1f) { Bresenham(a, b, size, paint); return; }

            float r = widthCells * 0.5f;
            int x0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.x, b.x) - r));
            int x1 = Mathf.Min(size - 1, Mathf.CeilToInt(Mathf.Max(a.x, b.x) + r));
            int z0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.y, b.y) - r));
            int z1 = Mathf.Min(size - 1, Mathf.CeilToInt(Mathf.Max(a.y, b.y) + r));
            Vector2 ab = b - a;
            float len2 = ab.sqrMagnitude;
            float r2 = r * r;
            for (int z = z0; z <= z1; z++)
                for (int x = x0; x <= x1; x++)
                {
                    var c = new Vector2(x + 0.5f, z + 0.5f);
                    float t = len2 > 0 ? Mathf.Clamp01(Vector2.Dot(c - a, ab) / len2) : 0f;
                    if ((c - (a + ab * t)).sqrMagnitude <= r2) paint(z * size + x);
                }
        }

        static void Bresenham(Vector2 a, Vector2 b, int size, Action<int> paint)
        {
            if (!ClipSegment(ref a, ref b, size)) return;
            int x0 = Mathf.Clamp(Mathf.FloorToInt(a.x), 0, size - 1), z0 = Mathf.Clamp(Mathf.FloorToInt(a.y), 0, size - 1);
            int x1 = Mathf.Clamp(Mathf.FloorToInt(b.x), 0, size - 1), z1 = Mathf.Clamp(Mathf.FloorToInt(b.y), 0, size - 1);
            int dx = Math.Abs(x1 - x0), dz = -Math.Abs(z1 - z0);
            int sx = x0 < x1 ? 1 : -1, sz = z0 < z1 ? 1 : -1;
            int err = dx + dz;
            while (true)
            {
                paint(z0 * size + x0);
                if (x0 == x1 && z0 == z1) break;
                int e2 = 2 * err;
                if (e2 >= dz) { err += dz; x0 += sx; }
                if (e2 <= dx) { err += dx; z0 += sz; }
            }
        }

        /// <summary>4-komşulu taşma doldurma. Tohumlardan, barrier olmayan hücrelere yayılır; ulaşılan hücreleri döndürür.</summary>
        public static bool[] FloodFill(bool[] barrier, int size, IEnumerable<Vector2Int> seeds)
        {
            var filled = new bool[size * size];
            var stack = new Stack<int>();
            foreach (var s in seeds)
            {
                if (s.x < 0 || s.y < 0 || s.x >= size || s.y >= size) continue;
                int i = s.y * size + s.x;
                if (barrier[i] || filled[i]) continue;
                filled[i] = true;
                stack.Push(i);
            }
            while (stack.Count > 0)
            {
                int i = stack.Pop();
                int x = i % size, z = i / size;
                if (x > 0) Visit(i - 1, barrier, filled, stack);
                if (x < size - 1) Visit(i + 1, barrier, filled, stack);
                if (z > 0) Visit(i - size, barrier, filled, stack);
                if (z < size - 1) Visit(i + size, barrier, filled, stack);
            }
            return filled;
        }

        static void Visit(int i, bool[] barrier, bool[] filled, Stack<int> stack)
        {
            if (barrier[i] || filled[i]) return;
            filled[i] = true;
            stack.Push(i);
        }
    }
}
