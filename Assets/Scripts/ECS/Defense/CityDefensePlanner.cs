using System.Collections.Generic;
using HordeSimulator.Map;
using Unity.Entities;
using Unity.Mathematics;

namespace HordeSimulator.ECS
{
    /// <summary>One structure the AI builds from the city (cells are window grid indices).</summary>
    public sealed class PlannedStructure
    {
        public SegmentKind Kind;
        public readonly List<int> Cells = new List<int>();
        public int BuildingId = -1;
        public int Archers;
        public float HeightMeters;
        public int2 Min, Max;      // bounding box (inclusive)
        public float2 Center;
    }

    /// <summary>The AI's defense for one wave plus short, human-readable reasons (Turkish).</summary>
    public sealed class DefensePlan
    {
        public readonly List<PlannedStructure> Structures = new List<PlannedStructure>();
        public readonly List<string> Reasons = new List<string>();
        /// <summary>The fortified district (window cells, max exclusive). Its border is sealed by barricades.</summary>
        public RectIntLite District;
        /// <summary>Building ids inside the district (shelters included); views tint them.</summary>
        public readonly HashSet<int> DistrictBuildings = new HashSet<int>();
        public float Budget;
        public float BudgetUsed;
        public float Score;
        public int SafeZones;
        public bool IsEmpty => SafeZones == 0;
    }

    /// <summary>Unity-free rectangle (window cells, max exclusive).</summary>
    public struct RectIntLite
    {
        public int XMin, ZMin, XMax, ZMax;
        public int Width => XMax - XMin;
        public int Height => ZMax - ZMin;
        public float2 Center => new float2((XMin + XMax) * 0.5f, (ZMin + ZMax) * 0.5f);
        public bool Contains(int x, int z) => x >= XMin && z >= ZMin && x < XMax && z < ZMax;
        public bool OnBorder(int x, int z) => Contains(x, z) && (x == XMin || z == ZMin || x == XMax - 1 || z == ZMax - 1);
    }

    /// <summary>
    /// City defense AI (Docs/specs/2026-11-20-sehir-savunmasi-tasarim.md, "puanlama + yol analizi",
    /// revised: the safe zone is a fortified district, not a single building).
    /// 1) score square districts (≈110 m and growing per wave): many / big / tall buildings, central,
    ///    few and narrow entrances;
    /// 2) seal the district: every street crossing its border gets a barricade (so it can't be bypassed);
    ///    its biggest buildings are the shelters (objectives);
    /// 3) trace shortest paths from 24 window-edge entries (weighted by the horde's past directions) →
    ///    per-cell traffic; garrison archers in buildings near the district that see the most of it;
    /// 4) pick among the best few plans with a seeded, score-weighted random choice (a new run on the
    ///    same city defends somewhere else; seed 0 = always the best plan).
    /// Plain managed C#, once per wave (≈0.5 s on 320²).
    /// </summary>
    public static class CityDefensePlanner
    {
        public const int EntryCount = 24;
        public const int CandidateCount = 6;
        public const int RandomPool = 4;
        public const int MaxGarrisons = 20;
        public const int MaxBarricadeLength = 8;
        public const int MinDistrictBuildings = 5;
        private const int StraightCost = 10, DiagonalCost = 14, BarricadePenalty = 150;

        public static readonly string[] DirectionNames =
            { "doğu", "kuzeydoğu", "kuzey", "kuzeybatı", "batı", "güneybatı", "güney", "güneydoğu" };

        /// <summary>The plan the castle was built from this wave (null on the empty field). Read by the HUD / views.</summary>
        public static DefensePlan LastPlan;

        /// <summary>Half-size (cells) of the fortified district: 26 (≈130 m wide) in wave 1, +3 per wave, at most 40 (200 m).</summary>
        public static int DistrictHalfSize(int wave) => math.min(40, 26 + 3 * math.max(0, wave - 1));

        /// <summary>Shelter buildings (objectives) inside the district.</summary>
        public static int ShelterCount(int wave) => math.min(5, 3 + math.max(0, wave - 1) / 2);

        public static float Budget(in GameConfig cfg, int wave) =>
            cfg.DefenseBudgetBase + cfg.DefenseBudgetPerWave * math.max(0, wave - 1);

        /// <summary>Octant (0 = east, counter-clockwise) of <paramref name="p"/> seen from <paramref name="center"/>.</summary>
        public static int Direction(float2 center, float2 p) => SpawnRules.Octant(center, p);

        /// <summary>Plan seed for the n-th run (1-based) on a map with seed <paramref name="mapSeed"/> (0 stays 0 = deterministic).</summary>
        public static int RunSeed(int mapSeed, int runOnMap) => mapSeed == 0 ? 0 : mapSeed + runOnMap * 7919;

        private sealed class Building
        {
            public int Id;
            public readonly List<int> Cells = new List<int>();
            public int2 Min = new int2(int.MaxValue), Max = new int2(int.MinValue);
            public float Height;
            public float2 Center => new float2((Min.x + Max.x + 1) * 0.5f, (Min.y + Max.y + 1) * 0.5f);
        }

        private sealed class District
        {
            public RectIntLite Rect;
            public readonly List<Building> Buildings = new List<Building>();
            public readonly List<List<int>> Entrances = new List<List<int>>();
            public int EntranceCells;
            public float Score;
        }

        /// <param name="terrain">window cell types (<see cref="CellType"/>)</param>
        /// <param name="buildingIds">window building id per cell (-1 none)</param>
        /// <param name="heights">height (m) per building id; may be null</param>
        /// <param name="dirMemory">8 counters: how often the horde came from each direction (may be null)</param>
        /// <param name="seed">0 = always the best plan; otherwise a score-weighted pick among the best few</param>
        public static DefensePlan Plan(byte[] terrain, int[] buildingIds, float[] heights, int width, int height,
            int wave, in GameConfig cfg, int[] dirMemory, int seed = 0)
        {
            var ctx = new Ctx(terrain, buildingIds, heights, width, height, cfg, dirMemory);
            float budget = Budget(cfg, wave);

            var plans = new List<DefensePlan>();
            for (int h = DistrictHalfSize(wave); h >= 12 && plans.Count == 0; h -= 6)
            {
                var candidates = ctx.Districts(h, budget);
                for (int c = 0; c < math.min(CandidateCount, candidates.Count); c++)
                    plans.Add(ctx.Build(candidates[c], wave, budget));
            }
            if (plans.Count == 0) return new DefensePlan { Budget = budget };

            plans.Sort((a, b) => b.Score.CompareTo(a.Score));
            if (seed == 0 || plans.Count == 1) return plans[0];

            // score-weighted random pick among the best few: never a bad place, not always the same place
            int pool = math.min(RandomPool, plans.Count);
            float best = plans[0].Score, t = math.max(3f, math.abs(best) * 0.25f);
            var weights = new float[pool];
            float sum = 0f;
            for (int i = 0; i < pool; i++) { weights[i] = math.exp((plans[i].Score - best) / t); sum += weights[i]; }
            var rng = new System.Random(seed);
            float roll = (float)rng.NextDouble() * sum;
            for (int i = 0; i < pool; i++)
            {
                roll -= weights[i];
                if (roll <= 0f) return plans[i];
            }
            return plans[pool - 1];
        }

        // ------------------------------------------------------------------ implementation

        private sealed class Ctx
        {
            private readonly byte[] _terrain;
            private readonly int _w, _h;
            private readonly GameConfig _cfg;
            private readonly float[] _entryWeight = new float[8];
            private readonly int[] _memory;
            private readonly List<Building> _buildings = new List<Building>();
            private readonly Dictionary<int, Building> _byId = new Dictionary<int, Building>();
            private readonly bool[] _walkable;

            public Ctx(byte[] terrain, int[] ids, float[] heights, int w, int h, in GameConfig cfg, int[] memory)
            {
                _terrain = terrain;
                _w = w;
                _h = h;
                _cfg = cfg;
                _memory = memory;
                _walkable = new bool[w * h];
                for (int i = 0; i < w * h; i++)
                {
                    var t = (CellType)terrain[i];
                    _walkable[i] = CellTypes.IsWalkable(t);
                    int id = ids != null && i < ids.Length ? ids[i] : -1;
                    if (t != CellType.Building || id < 0) continue;
                    if (!_byId.TryGetValue(id, out var b))
                    {
                        b = new Building { Id = id, Height = heights != null && id < heights.Length ? heights[id] : 6f };
                        _byId.Add(id, b);
                        _buildings.Add(b);
                    }
                    b.Cells.Add(i);
                    int2 c = new int2(i % w, i / w);
                    b.Min = math.min(b.Min, c);
                    b.Max = math.max(b.Max, c);
                }
                int total = 0;
                if (memory != null) for (int d = 0; d < 8 && d < memory.Length; d++) total += memory[d];
                for (int d = 0; d < 8; d++)
                    _entryWeight[d] = 1f + (total > 0 && memory != null && d < memory.Length ? 3f * memory[d] / total : 0f);
            }

            private bool In(int x, int z) => x >= 0 && z >= 0 && x < _w && z < _h;

            /// <summary>Square districts of half-size <paramref name="half"/>, best first (centers ≥ half apart).</summary>
            public List<District> Districts(int half, float budget)
            {
                var center = new float2(_w * 0.5f, _h * 0.5f);
                int margin = 4;
                var all = new List<District>();
                for (int cz = half + margin; cz <= _h - half - margin; cz += 6)
                for (int cx = half + margin; cx <= _w - half - margin; cx += 6)
                {
                    var d = new District { Rect = new RectIntLite { XMin = cx - half, ZMin = cz - half, XMax = cx + half, ZMax = cz + half } };
                    var r = d.Rect;
                    float cells = 0f, heightSum = 0f;
                    foreach (var b in _buildings)
                    {
                        var bc = b.Center;
                        if (!r.Contains((int)bc.x, (int)bc.y) || b.Cells.Count < 3) continue;
                        int inside = 0;
                        foreach (int i in b.Cells) if (r.Contains(i % _w, i / _w)) inside++;
                        if (inside * 10 < b.Cells.Count * 6) continue;
                        d.Buildings.Add(b);
                        cells += b.Cells.Count;
                        heightSum += b.Height;
                    }
                    if (d.Buildings.Count < MinDistrictBuildings) continue;

                    FindEntrances(d);
                    float sealCost = _cfg.SafeZoneCost + d.EntranceCells * _cfg.BarricadeCellCost;
                    if (sealCost > budget * 0.8f) continue;

                    d.Score = 3f * d.Buildings.Count + cells / 30f + 0.5f * heightSum / d.Buildings.Count
                              - 0.12f * math.distance(r.Center, center)
                              - 2f * d.Entrances.Count - 0.3f * d.EntranceCells;
                    all.Add(d);
                }
                all.Sort((a, b) => b.Score.CompareTo(a.Score));
                var picked = new List<District>();
                foreach (var d in all)
                {
                    bool far = true;
                    foreach (var p in picked) far &= math.distance(p.Rect.Center, d.Rect.Center) >= half;
                    if (far) picked.Add(d);
                    if (picked.Count >= CandidateCount) break;
                }
                return picked;
            }

            /// <summary>Walkable cells on the district border, grouped into entrances (runs of ≤ MaxBarricadeLength).</summary>
            private void FindEntrances(District d)
            {
                var r = d.Rect;
                // border walked clockwise as one ring so runs that turn a corner stay together
                var ring = new List<int>();
                for (int x = r.XMin; x < r.XMax; x++) ring.Add(r.ZMin * _w + x);
                for (int z = r.ZMin + 1; z < r.ZMax; z++) ring.Add(z * _w + r.XMax - 1);
                for (int x = r.XMax - 2; x >= r.XMin; x--) ring.Add((r.ZMax - 1) * _w + x);
                for (int z = r.ZMax - 2; z > r.ZMin; z--) ring.Add(z * _w + r.XMin);

                int start = 0;
                while (start < ring.Count && _walkable[ring[start]]) start++;
                if (start == ring.Count) start = 0; // fully open border (park): runs are cut by length only
                List<int> run = null;
                for (int k = 0; k < ring.Count; k++)
                {
                    int i = ring[(start + k) % ring.Count];
                    if (_walkable[i])
                    {
                        if (run == null || run.Count >= MaxBarricadeLength) { run = new List<int>(); d.Entrances.Add(run); }
                        run.Add(i);
                        d.EntranceCells++;
                    }
                    else run = null;
                }
            }

            public DefensePlan Build(District d, int wave, float budget)
            {
                var plan = new DefensePlan { Budget = budget, District = d.Rect };
                foreach (var b in d.Buildings) plan.DistrictBuildings.Add(b.Id);

                // shelters: the biggest buildings of the district
                var byBulk = new List<Building>(d.Buildings);
                byBulk.Sort((a, b) => (b.Cells.Count * (1f + b.Height / 20f)).CompareTo(a.Cells.Count * (1f + a.Height / 20f)));
                int shelters = math.min(ShelterCount(wave), byBulk.Count);
                var shelterIds = new HashSet<int>();
                for (int i = 0; i < shelters; i++)
                {
                    shelterIds.Add(byBulk[i].Id);
                    plan.Structures.Add(Structure(SegmentKind.SafeZone, byBulk[i], archers: 0));
                }
                plan.SafeZones = shelters;
                plan.BudgetUsed += _cfg.SafeZoneCost;

                // seal the border
                var barricade = new bool[_w * _h];
                foreach (var run in d.Entrances)
                {
                    var st = new PlannedStructure { Kind = SegmentKind.Barricade };
                    foreach (int c in run) { barricade[c] = true; st.Cells.Add(c); }
                    Bounds(st);
                    plan.Structures.Add(st);
                    plan.BudgetUsed += run.Count * _cfg.BarricadeCellCost;
                }

                // traffic towards the district (through its barricades)
                Trace(d.Rect, barricade, out _, out var traffic);

                // garrisons near the district that see the most traffic
                var hot = new List<int>();
                for (int i = 0; i < traffic.Length; i++) if (traffic[i] > 0f) hot.Add(i);
                var weight = new float[hot.Count];
                for (int i = 0; i < hot.Count; i++) weight[i] = traffic[hot[i]];
                float r = _cfg.TowerRange, r2 = r * r;
                const int Bin = 16;
                int bw = (_w + Bin - 1) / Bin, bh = (_h + Bin - 1) / Bin;
                var bins = new List<int>[bw * bh];
                for (int i = 0; i < hot.Count; i++)
                {
                    int k = (hot[i] / _w / Bin) * bw + (hot[i] % _w) / Bin;
                    (bins[k] ??= new List<int>()).Add(i);
                }
                var near = new RectIntLite { XMin = d.Rect.XMin - 10, ZMin = d.Rect.ZMin - 10, XMax = d.Rect.XMax + 10, ZMax = d.Rect.ZMax + 10 };
                var sees = new Dictionary<int, List<int>>();
                foreach (var b in _buildings)
                {
                    var c = b.Center;
                    if (shelterIds.Contains(b.Id) || b.Cells.Count < 4 || !near.Contains((int)c.x, (int)c.y)) continue;
                    List<int> list = null;
                    int bx0 = math.max(0, (int)((c.x - r) / Bin)), bx1 = math.min(bw - 1, (int)((c.x + r) / Bin));
                    int bz0 = math.max(0, (int)((c.y - r) / Bin)), bz1 = math.min(bh - 1, (int)((c.y + r) / Bin));
                    for (int bz = bz0; bz <= bz1; bz++)
                    for (int bx = bx0; bx <= bx1; bx++)
                    {
                        var bin = bins[bz * bw + bx];
                        if (bin == null) continue;
                        foreach (int i in bin)
                        {
                            float dx = hot[i] % _w + 0.5f - c.x, dz = hot[i] / _w + 0.5f - c.y;
                            if (dx * dx + dz * dz <= r2) (list ??= new List<int>()).Add(i);
                        }
                    }
                    if (list != null) sees[b.Id] = list;
                }

                var used = new HashSet<int>(shelterIds);
                float covered = 0f;
                for (int g = 0; g < MaxGarrisons; g++)
                {
                    Building pick = null;
                    float pickGain = 0f, pickValue = 0f;
                    int pickArchers = 0;
                    foreach (var b in _buildings)
                    {
                        if (used.Contains(b.Id) || !sees.TryGetValue(b.Id, out var seen)) continue;
                        int archers = math.clamp((int)math.round(b.Cells.Count / 8f + b.Height / 8f), 2, 8);
                        float cost = _cfg.GarrisonCost + _cfg.ArcherCost * archers;
                        if (plan.BudgetUsed + cost > budget) continue;
                        float gain = 0f;
                        foreach (int i in seen) gain += weight[i];
                        // inside / on the district edge: archers behind the barricades are preferred
                        if (plan.DistrictBuildings.Contains(b.Id)) gain *= 1.3f;
                        float value = gain * (0.5f + archers / 8f) / cost;
                        if (value > pickValue) { pick = b; pickValue = value; pickGain = gain; pickArchers = archers; }
                    }
                    if (pick == null || pickGain < 1f) break;
                    used.Add(pick.Id);
                    plan.Structures.Add(Structure(SegmentKind.Garrison, pick, pickArchers));
                    plan.BudgetUsed += _cfg.GarrisonCost + _cfg.ArcherCost * pickArchers;
                    covered += pickGain;
                    foreach (int i in sees[pick.Id]) weight[i] *= 0.5f;
                }

                plan.Score = d.Score + covered / 20f;
                Explain(plan, d, shelters);
                return plan;
            }

            private PlannedStructure Structure(SegmentKind kind, Building b, int archers)
            {
                var st = new PlannedStructure { Kind = kind, BuildingId = b.Id, Archers = archers, HeightMeters = b.Height };
                st.Cells.AddRange(b.Cells);
                Bounds(st);
                return st;
            }

            private void Bounds(PlannedStructure st)
            {
                st.Min = new int2(int.MaxValue);
                st.Max = new int2(int.MinValue);
                foreach (int i in st.Cells)
                {
                    var c = new int2(i % _w, i / _w);
                    st.Min = math.min(st.Min, c);
                    st.Max = math.max(st.Max, c);
                }
                st.Center = new float2((st.Min.x + st.Max.x + 1) * 0.5f, (st.Min.y + st.Max.y + 1) * 0.5f);
            }

            /// <summary>Dijkstra from the walkable inside of the district (barricades cost extra), then path traffic from the edge entries.</summary>
            private void Trace(RectIntLite district, bool[] barricade, out int[] dist, out float[] traffic)
            {
                int n = _w * _h;
                dist = new int[n];
                for (int i = 0; i < n; i++) dist[i] = int.MaxValue;
                var heap = new MinHeapLong();
                for (int z = district.ZMin + 1; z < district.ZMax - 1; z++)
                for (int x = district.XMin + 1; x < district.XMax - 1; x++)
                {
                    int j = z * _w + x;
                    if (!_walkable[j]) continue;
                    dist[j] = 0;
                    heap.Push(0, j);
                }
                while (heap.Count > 0)
                {
                    heap.Pop(out long d, out int i);
                    if (d > dist[i]) continue;
                    int x = i % _w, z = i / _w;
                    for (int k = 0; k < 8; k++)
                    {
                        int dx = Dx[k], dz = Dz[k];
                        int nx = x + dx, nz = z + dz;
                        if (!In(nx, nz)) continue;
                        int j = nz * _w + nx;
                        if (!_walkable[j]) continue;
                        if (dx != 0 && dz != 0 && (!_walkable[z * _w + nx] || !_walkable[nz * _w + x])) continue;
                        int nd = dist[i] + (dx != 0 && dz != 0 ? DiagonalCost : StraightCost) + (barricade[j] ? BarricadePenalty : 0);
                        if (nd < dist[j]) { dist[j] = nd; heap.Push(nd, j); }
                    }
                }

                traffic = new float[n];
                var center = new float2(_w * 0.5f, _h * 0.5f);
                int perimeter = 2 * (_w + _h) - 4;
                for (int e = 0; e < EntryCount; e++)
                {
                    int start = EntryCell(e * perimeter / EntryCount, dist);
                    if (start < 0) continue;
                    float wgt = _entryWeight[Direction(center, new float2(start % _w, start / _w))];
                    int cur = start;
                    for (int steps = 0; steps < n && dist[cur] > 0; steps++)
                    {
                        traffic[cur] += wgt;
                        int x = cur % _w, z = cur / _w, next = -1, nd = dist[cur];
                        for (int k = 0; k < 8; k++)
                        {
                            int nx = x + Dx[k], nz = z + Dz[k];
                            if (!In(nx, nz)) continue;
                            int j = nz * _w + nx;
                            if (dist[j] < nd) { nd = dist[j]; next = j; }
                        }
                        if (next < 0) break;
                        cur = next;
                    }
                }
            }

            /// <summary>A reachable walkable cell at perimeter position <paramref name="p"/>, searching up to 6 cells inward.</summary>
            private int EntryCell(int p, int[] dist)
            {
                int x, z;
                int2 inward;
                if (p < _w) { x = p; z = 0; inward = new int2(0, 1); }
                else if (p < _w + _h - 1) { x = _w - 1; z = p - _w + 1; inward = new int2(-1, 0); }
                else if (p < 2 * _w + _h - 2) { x = _w - 1 - (p - (_w + _h - 1)) - 1; z = _h - 1; inward = new int2(0, -1); }
                else { x = 0; z = _h - 1 - (p - (2 * _w + _h - 2)) - 1; inward = new int2(1, 0); }
                for (int d = 0; d <= 6; d++)
                {
                    int cx = x + inward.x * d, cz = z + inward.y * d;
                    if (!In(cx, cz)) break;
                    int i = cz * _w + cx;
                    if (_walkable[i] && dist[i] < int.MaxValue) return i;
                }
                return -1;
            }

            private void Explain(DefensePlan plan, District d, int shelters)
            {
                var center = new float2(_w * 0.5f, _h * 0.5f);
                float meters = d.Rect.Width * 2.5f;
                plan.Reasons.Add($"Güvenli bölge: {d.Buildings.Count} binalı mahalle (~{meters:0} m, {DirectionNames[Direction(center, d.Rect.Center)]}), {shelters} sığınak binası");
                plan.Reasons.Add($"{d.Entrances.Count} giriş barikatla kapatıldı ({d.EntranceCells} hücre): bölge etrafından dolaşılamaz");

                int garrisons = 0, archers = 0;
                foreach (var st in plan.Structures)
                    if (st.Kind == SegmentKind.Garrison) { garrisons++; archers += st.Archers; }
                plan.Reasons.Add($"{garrisons} okçulu bina, toplam {archers} okçu: yaklaşım sokaklarını görüyor");

                if (_memory != null)
                {
                    int top = -1, max = 0;
                    for (int k = 0; k < 8 && k < _memory.Length; k++) if (_memory[k] > max) { max = _memory[k]; top = k; }
                    if (top >= 0) plan.Reasons.Add($"Hafıza: sürü daha önce {DirectionNames[top]} yönünden geldi, o yön güçlendirildi");
                }
                plan.Reasons.Add($"Bütçe: {plan.BudgetUsed:0}/{plan.Budget:0}");
            }

            private static readonly int[] Dx = { 1, -1, 0, 0, 1, 1, -1, -1 };
            private static readonly int[] Dz = { 0, 0, 1, -1, 1, -1, 1, -1 };
        }

        /// <summary>Small array-backed binary min-heap of (priority, index).</summary>
        private sealed class MinHeapLong
        {
            private long[] _keys = new long[1024];
            private int[] _vals = new int[1024];
            public int Count { get; private set; }

            public void Push(long key, int val)
            {
                if (Count == _keys.Length)
                {
                    System.Array.Resize(ref _keys, Count * 2);
                    System.Array.Resize(ref _vals, Count * 2);
                }
                int i = Count++;
                while (i > 0)
                {
                    int p = (i - 1) >> 1;
                    if (_keys[p] <= key) break;
                    _keys[i] = _keys[p];
                    _vals[i] = _vals[p];
                    i = p;
                }
                _keys[i] = key;
                _vals[i] = val;
            }

            public void Pop(out long key, out int val)
            {
                key = _keys[0];
                val = _vals[0];
                long k = _keys[--Count];
                int v = _vals[Count];
                int i = 0;
                while (true)
                {
                    int l = 2 * i + 1;
                    if (l >= Count) break;
                    int m = l + 1 < Count && _keys[l + 1] < _keys[l] ? l + 1 : l;
                    if (_keys[m] >= k) break;
                    _keys[i] = _keys[m];
                    _vals[i] = _vals[m];
                    i = m;
                }
                _keys[i] = k;
                _vals[i] = v;
            }
        }

        // ------------------------------------------------------------------ ECS conversion

        /// <summary>Writes the plan into the castle buffers (segments, their cells, archers). Returns the first shelter.</summary>
        public static int Apply(DefensePlan plan, in GameConfig cfg, int wave, int width,
            DynamicBuffer<WallSegment> segments, DynamicBuffer<SegmentCell> segmentCells, DynamicBuffer<TowerElement> towers)
        {
            segments.Clear();
            segmentCells.Clear();
            towers.Clear();
            float healthMul = 1f + cfg.CastleHealthGrowthPerWave * (wave - 1);
            float towerMul = 1f + cfg.TowerGrowthPerWave * (wave - 1);
            int primary = -1;
            foreach (var st in plan.Structures)
            {
                int n = st.Cells.Count;
                float hp = st.Kind switch
                {
                    SegmentKind.SafeZone => cfg.CitadelHealth / math.max(1, plan.SafeZones) * math.clamp(n / 30f, 0.6f, 1.6f),
                    SegmentKind.Garrison => cfg.TowerSegmentHealth * math.clamp(n / 16f, 0.5f, 2f),
                    _ => cfg.WallSegmentHealth * math.max(0.5f, n / 4f)
                } * healthMul;
                int s = segments.Length;
                segments.Add(new WallSegment
                {
                    Kind = st.Kind,
                    Min = st.Min,
                    Max = st.Max,
                    Side = 4,
                    Health = hp,
                    MaxHealth = hp,
                    CellList = 1
                });
                foreach (int c in st.Cells) segmentCells.Add(new SegmentCell { Segment = s, Index = c });
                if (st.Kind == SegmentKind.SafeZone && primary < 0) primary = s;

                if (st.Archers > 0)
                {
                    towers.Add(new TowerElement
                    {
                        Position = st.Center,
                        Segment = s,
                        Range = cfg.TowerRange,
                        Damage = cfg.TowerDamage * towerMul,
                        Interval = cfg.TowerInterval / math.sqrt(towerMul),
                        Timer = 0.5f + 0.15f * towers.Length,
                        Splash = cfg.TowerSplash,
                        Arrows = math.max(4, (int)(cfg.TowerArrows * towerMul * st.Archers / 6f)),
                        Active = 1
                    });
                }
            }
            return primary;
        }
    }
}
