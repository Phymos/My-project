using System.Collections.Generic;
using HordeSimulator.ECS;
using UnityEngine;

namespace HordeSimulator.Map
{
    public struct SuitabilityResult
    {
        public bool Ok;
        public string ReasonTr;
        public Vector2Int Site;
        public float Reachable;
    }

    /// <summary>Seçilen alanın oynanabilir olup olmadığını denetler (Türkçe nedenle).</summary>
    public static class MapSuitability
    {
        public const string NoSiteTr = "Bu alanda savunulacak uygun yer yok.";
        public const string FewBuildingsTr = "Bu alanda yeterli bina yok (en az 30).";
        public const string UnreachableTr = "Bu alanın büyük kısmına yürüyerek ulaşılamıyor.";
        public const int PlazaMargin = 3;

        public static SuitabilityResult Check(CityMap map, int windowSize, int minBuildings = 30, float minReachable = 0.35f)
        {
            var site = DefenseSiteSelector.Select(map, windowSize);
            if (!site.HasValue)
                return new SuitabilityResult { Ok = false, ReasonTr = NoSiteTr };
            var s = site.Value;

            int w0 = (map.Size - windowSize) / 2, w1 = w0 + windowSize;

            int buildings = 0;
            foreach (var b in map.Buildings)
            {
                int cx = b.Bounds.x + b.Bounds.width / 2, cz = b.Bounds.y + b.Bounds.height / 2;
                if (cx >= w0 && cx < w1 && cz >= w0 && cz < w1) buildings++;
            }
            if (buildings < minBuildings)
                return new SuitabilityResult { Ok = false, ReasonTr = FewBuildingsTr, Site = s };

            // Kale meydanı (ayak izi + 3 hücre) Ground'a temizlenmiş sayılır.
            var rel = CastleLayout.FootprintRelative;
            int px0 = s.x + rel.xMin - PlazaMargin, pz0 = s.y + rel.yMin - PlazaMargin;
            int px1 = s.x + rel.xMax + PlazaMargin, pz1 = s.y + rel.yMax + PlazaMargin; // dışlayıcı

            int n = windowSize;
            var walk = new bool[n * n];
            int totalWalkable = 0;
            for (int z = w0; z < w1; z++)
                for (int x = w0; x < w1; x++)
                {
                    bool plaza = x >= px0 && x < px1 && z >= pz0 && z < pz1;
                    bool ok = plaza || CellTypes.IsWalkable(map.Get(x, z));
                    walk[(z - w0) * n + (x - w0)] = ok;
                    if (ok) totalWalkable++;
                }

            int reached = 0;
            int sx = s.x - w0, sz = s.y - w0;
            if (sx >= 0 && sz >= 0 && sx < n && sz < n && walk[sz * n + sx])
            {
                var seen = new bool[n * n];
                var queue = new Queue<int>();
                seen[sz * n + sx] = true;
                queue.Enqueue(sz * n + sx);
                while (queue.Count > 0)
                {
                    int cur = queue.Dequeue();
                    reached++;
                    int cx = cur % n, cz = cur / n;
                    for (int dz = -1; dz <= 1; dz++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            if (dx == 0 && dz == 0) continue;
                            int nx = cx + dx, nz = cz + dz;
                            if (nx < 0 || nz < 0 || nx >= n || nz >= n) continue;
                            int ni = nz * n + nx;
                            if (seen[ni] || !walk[ni]) continue;
                            seen[ni] = true;
                            queue.Enqueue(ni);
                        }
                }
            }

            float frac = totalWalkable > 0 ? (float)reached / totalWalkable : 0f;
            if (frac < minReachable)
                return new SuitabilityResult { Ok = false, ReasonTr = UnreachableTr, Site = s, Reachable = frac };
            return new SuitabilityResult { Ok = true, ReasonTr = string.Empty, Site = s, Reachable = frac };
        }
    }
}
