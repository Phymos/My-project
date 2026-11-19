using HordeSimulator.ECS;
using UnityEngine;

namespace HordeSimulator.Map
{
    /// <summary>
    /// Oyuncunun seçtiği şehir alanında kalenin (citadel merkezinin) nereye kurulacağını oyun seçer.
    /// Saf C#; ileride yapay zeka ile değiştirilebilir. Haritayı bir kez integral görüntülere çevirir,
    /// böylece aday başına maliyet sabittir.
    /// </summary>
    public static class DefenseSiteSelector
    {
        public const int CandidateStep = 4;
        public const int CenterRadius = 40;
        public const int WindowMargin = 2;
        public const int RingWidth = 10;
        public const int StripNear = 3, StripFar = 8;
        public const float MaxWaterRatio = 0.10f;
        /// <summary>Ayak izindeki su oranı başına puan cezası: kuru aday benzer uzaklıktaki ıslak adayı yener.</summary>
        public const float WaterPenalty = 200f;
        public const int MinRoadCellsPerEdge = 3;
        public const int MinRoadEdges = 2;

        /// <summary>Tam harita koordinatında citadel merkezini döner; uygun yer yoksa null.</summary>
        public static Vector2Int? Select(CityMap map, int windowSize)
        {
            int size = map.Size;
            int w0 = (size - windowSize) / 2;
            int w1 = w0 + windowSize; // dışlayıcı
            var water = Integral(map, CellType.Water);
            var building = Integral(map, CellType.Building);
            var road = Integral(map, CellType.Road);
            var rel = CastleLayout.FootprintRelative;
            float cx0 = w0 + windowSize / 2f, cz0 = w0 + windowSize / 2f;

            Vector2Int? best = null;
            float bestScore = float.NegativeInfinity;

            for (int pass = 0; pass < 2 && !best.HasValue; pass++)
            {
                for (int z = w0; z < w1; z += CandidateStep)
                for (int x = w0; x < w1; x += CandidateStep)
                {
                    float dx = x - cx0, dz = z - cz0;
                    float dist = Mathf.Sqrt(dx * dx + dz * dz);
                    if (pass == 0 && dist > CenterRadius) continue;

                    var f = new RectInt(x + rel.x, z + rel.y, rel.width, rel.height);
                    if (f.xMin < w0 + WindowMargin || f.yMin < w0 + WindowMargin
                        || f.xMax > w1 - WindowMargin || f.yMax > w1 - WindowMargin) continue;

                    int area = f.width * f.height;
                    int waterCells = Sum(water, size, f.xMin, f.yMin, f.xMax, f.yMax);
                    if (waterCells > MaxWaterRatio * area) continue;
                    if (RoadEdges(road, size, f) < MinRoadEdges) continue;

                    int rx0 = Mathf.Max(0, f.xMin - RingWidth), rz0 = Mathf.Max(0, f.yMin - RingWidth);
                    int rx1 = Mathf.Min(size, f.xMax + RingWidth), rz1 = Mathf.Min(size, f.yMax + RingWidth);
                    int ringArea = (rx1 - rx0) * (rz1 - rz0) - area;
                    int ringBuildings = Sum(building, size, rx0, rz0, rx1, rz1) - Sum(building, size, f.xMin, f.yMin, f.xMax, f.yMax);
                    float ratio = ringArea > 0 ? (float)ringBuildings / ringArea : 0f;

                    float score = 100f * ratio - 0.5f * dist - WaterPenalty * waterCells / area;
                    if (score > bestScore)
                    {
                        bestScore = score;
                        best = new Vector2Int(x, z);
                    }
                }
            }
            return best;
        }

        /// <summary>Ayak izinin 4 kenarından kaçının 3–8 hücre dış şeridinde yeterli yol var.</summary>
        static int RoadEdges(int[] road, int size, RectInt f)
        {
            int n = 0;
            // güney, kuzey, batı, doğu
            if (Sum(road, size, f.xMin, f.yMin - StripFar, f.xMax, f.yMin - StripNear + 1) >= MinRoadCellsPerEdge) n++;
            if (Sum(road, size, f.xMin, f.yMax + StripNear - 1, f.xMax, f.yMax + StripFar) >= MinRoadCellsPerEdge) n++;
            if (Sum(road, size, f.xMin - StripFar, f.yMin, f.xMin - StripNear + 1, f.yMax) >= MinRoadCellsPerEdge) n++;
            if (Sum(road, size, f.xMax + StripNear - 1, f.yMin, f.xMax + StripFar, f.yMax) >= MinRoadCellsPerEdge) n++;
            return n;
        }

        static int[] Integral(CityMap map, CellType t)
        {
            int s = map.Size, w = s + 1;
            var I = new int[w * w];
            byte tb = (byte)t;
            for (int z = 0; z < s; z++)
            {
                int row = 0;
                for (int x = 0; x < s; x++)
                {
                    if (map.Cells[z * s + x] == tb) row++;
                    I[(z + 1) * w + (x + 1)] = I[z * w + (x + 1)] + row;
                }
            }
            return I;
        }

        /// <summary>[x0,x1) × [z0,z1) toplamı; harita dışı kısım yok sayılır.</summary>
        static int Sum(int[] I, int size, int x0, int z0, int x1, int z1)
        {
            x0 = Mathf.Clamp(x0, 0, size); x1 = Mathf.Clamp(x1, 0, size);
            z0 = Mathf.Clamp(z0, 0, size); z1 = Mathf.Clamp(z1, 0, size);
            if (x1 <= x0 || z1 <= z0) return 0;
            int w = size + 1;
            return I[z1 * w + x1] - I[z0 * w + x1] - I[z1 * w + x0] + I[z0 * w + x0];
        }
    }
}
