using System.Collections.Generic;

namespace HordeSimulator.Map
{
    public static class RingAssembler
    {
        static bool Same(GeoPoint a, GeoPoint b) { return a.Lat == b.Lat && a.Lon == b.Lon; }

        static bool IsRing(List<GeoPoint> l) { return l.Count >= 4 && Same(l[0], l[l.Count - 1]); }

        /// <summary>Uç noktaları eşleşen parçaları (ters yön dahil) kapalı halkalara birleştirir; kapanmayanlar atılır.</summary>
        public static List<List<GeoPoint>> Join(IEnumerable<List<GeoPoint>> parts)
        {
            var rings = new List<List<GeoPoint>>();
            var pool = new List<List<GeoPoint>>();
            foreach (var p in parts)
            {
                if (p == null || p.Count < 2) continue;
                if (IsRing(p)) rings.Add(new List<GeoPoint>(p));
                else pool.Add(p);
            }

            var used = new bool[pool.Count];
            for (int s = 0; s < pool.Count; s++)
            {
                if (used[s]) continue;
                used[s] = true;
                var cur = new List<GeoPoint>(pool[s]);
                bool reversedOnce = false;
                while (!Same(cur[0], cur[cur.Count - 1]))
                {
                    var end = cur[cur.Count - 1];
                    bool extended = false;
                    for (int i = 0; i < pool.Count && !extended; i++)
                    {
                        if (used[i]) continue;
                        var c = pool[i];
                        if (Same(c[0], end))
                        {
                            for (int k = 1; k < c.Count; k++) cur.Add(c[k]);
                            extended = true;
                        }
                        else if (Same(c[c.Count - 1], end))
                        {
                            for (int k = c.Count - 2; k >= 0; k--) cur.Add(c[k]);
                            extended = true;
                        }
                        if (extended) used[i] = true;
                    }
                    if (extended) continue;
                    if (reversedOnce) break;
                    cur.Reverse(); // uçtan bağlanamadı, baş taraftan dene
                    reversedOnce = true;
                }
                if (IsRing(cur)) rings.Add(cur);
            }
            return rings;
        }
    }
}
