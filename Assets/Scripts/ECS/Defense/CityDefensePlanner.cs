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
        public float Budget;
        public float BudgetUsed;
        public float Score;
        public int SafeZones;
        public bool IsEmpty => SafeZones == 0;
    }

    /// <summary>
    /// City defense AI (design: Docs/specs/2026-11-20-sehir-savunmasi-tasarim.md, "puanlama + yol analizi").
    /// 1) score buildings as safe-zone candidates (size, height, centrality, ≥2 sides with road access);
    /// 2) for each candidate plan trace shortest paths from 24 window-edge entries to the safe zones
    ///    (entries weighted by where the horde came from before) → per-cell "traffic";
    /// 3) barricade the busiest narrow streets (≤5 cells), re-tracing after each one;
    /// 4) garrison archers in buildings that see the most traffic (greedy, diminishing returns);
    /// the plan that covers the most traffic wins. Plain managed C#, runs once per wave (&lt;1 s on 320²).
    /// </summary>
    public static class CityDefensePlanner
    {
        public const int EntryCount = 24;
        public const int CandidateCount = 4;
        public const int MaxBarricades = 6;
        public const int MaxBarricadeWidth = 5;
        public const int MaxGarrisons = 20;
        public const float BarricadeBudgetShare = 0.4f;   // of what is left after the safe zones
        private const int StraightCost = 10, DiagonalCost = 14, BarricadePenalty = 150;

        public static readonly string[] DirectionNames =
            { "doğu", "kuzeydoğu", "kuzey", "kuzeybatı", "batı", "güneybatı", "güney", "güneydoğu" };

        /// <summary>The plan the castle was built from this wave (null on the empty field). Read by the HUD / views.</summary>
        public static DefensePlan LastPlan;

        public static int SafeZoneCount(int wave) => wave >= 5 ? 3 : wave >= 3 ? 2 : 1;

        public static float Budget(in GameConfig cfg, int wave) =>
            cfg.DefenseBudgetBase + cfg.DefenseBudgetPerWave * math.max(0, wave - 1);

        /// <summary>Octant (0 = east, counter-clockwise) of <paramref name="p"/> seen from <paramref name="center"/>.</summary>
        public static int Direction(float2 center, float2 p) => SpawnRules.Octant(center, p);

        private sealed class Building
        {
            public int Id;
            public readonly List<int> Cells = new List<int>();
            public int2 Min = new int2(int.MaxValue), Max = new int2(int.MinValue);
            public float Height;
            public float2 Center => new float2((Min.x + Max.x + 1) * 0.5f, (Min.y + Max.y + 1) * 0.5f);
        }

        /// <param name="terrain">window cell types (<see cref="CellType"/>)</param>
        /// <param name="buildingIds">window building id per cell (-1 none)</param>
        /// <param name="heights">height (m) per building id; may be null</param>
        /// <param name="dirMemory">8 counters: how often the horde came from each direction (may be null)</param>
        public static DefensePlan Plan(byte[] terrain, int[] buildingIds, float[] heights, int width, int height,
            int wave, in GameConfig cfg, int[] dirMemory)
        {
            var ctx = new Ctx(terrain, buildingIds, heights, width, height, cfg, dirMemory);
            float budget = Budget(cfg, wave);
            int zones = SafeZoneCount(wave);

            var candidates = ctx.SafeZoneCandidates();
            DefensePlan best = null;
            for (int c = 0; c < math.min(CandidateCount, candidates.Count); c++)
            {
                var chosen = new List<Building> { candidates[c] };
                for (int o = 0; o < candidates.Count && chosen.Count < zones; o++)
                {
                    if (chosen.Contains(candidates[o])) continue;
                    bool far = true;
                    foreach (var b in chosen) far &= math.distance(b.Center, candidates[o].Center) >= 25f;
                    if (far) chosen.Add(candidates[o]);
                }
                var plan = ctx.Build(chosen, budget);
                if (best == null || plan.Score > best.Score) best = plan;
            }
            return best ?? new DefensePlan { Budget = budget };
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
            private readonly bool[] _walkable;

            public Ctx(byte[] terrain, int[] ids, float[] heights, int w, int h, in GameConfig cfg, int[] memory)
            {
                _terrain = terrain;
                _w = w;
                _h = h;
                _cfg = cfg;
                _memory = memory;
                _walkable = new bool[w * h];
                var byId = new Dictionary<int, Building>();
                for (int i = 0; i < w * h; i++)
                {
                    var t = (CellType)terrain[i];
                    _walkable[i] = CellTypes.IsWalkable(t);
                    int id = ids != null && i < ids.Length ? ids[i] : -1;
                    if (t != CellType.Building || id < 0) continue;
                    if (!byId.TryGetValue(id, out var b))
                    {
                        b = new Building { Id = id, Height = heights != null && id < heights.Length ? heights[id] : 6f };
                        byId.Add(id, b);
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
            private bool IsRoad(int x, int z) => In(x, z) &&
                ((CellType)_terrain[z * _w + x] == CellType.Road || (CellType)_terrain[z * _w + x] == CellType.Bridge);

            /// <summary>Sides (of 4) whose 1–3 cell outer strip holds ≥2 road cells.</summary>
            private int RoadSides(Building b)
            {
                int sides = 0;
                for (int s = 0; s < 4; s++)
                {
                    int roads = 0;
                    for (int d = 1; d <= 3; d++)
                    {
                        if (s < 2)
                            for (int x = b.Min.x; x <= b.Max.x; x++)
                                roads += IsRoad(x, s == 0 ? b.Min.y - d : b.Max.y + d) ? 1 : 0;
                        else
                            for (int z = b.Min.y; z <= b.Max.y; z++)
                                roads += IsRoad(s == 2 ? b.Min.x - d : b.Max.x + d, z) ? 1 : 0;
                    }
                    if (roads >= 2) sides++;
                }
                return sides;
            }

            public List<Building> SafeZoneCandidates()
            {
                var center = new float2(_w * 0.5f, _h * 0.5f);
                float margin = math.min(_w, _h) * 0.2f;
                var scored = new List<(Building b, float s)>();
                for (int pass = 0; pass < 2 && scored.Count == 0; pass++)
                {
                    foreach (var b in _buildings)
                    {
                        var c = b.Center;
                        bool inner = c.x >= margin && c.y >= margin && c.x <= _w - margin && c.y <= _h - margin;
                        if (pass == 0 && (!inner || b.Cells.Count < 10 || RoadSides(b) < 2)) continue;
                        if (pass == 1 && (b.Cells.Count < 4 || RoadSides(b) < 1)) continue;
                        float s = 10f * math.log(b.Cells.Count) + 0.5f * b.Height - 0.15f * math.distance(c, center);
                        scored.Add((b, s));
                    }
                }
                scored.Sort((a, b) => b.s.CompareTo(a.s));
                var list = new List<Building>();
                foreach (var e in scored) list.Add(e.b);
                return list;
            }

            public DefensePlan Build(List<Building> safe, float budget)
            {
                var plan = new DefensePlan { Budget = budget, SafeZones = safe.Count };
                var safeIds = new HashSet<int>();
                foreach (var b in safe)
                {
                    safeIds.Add(b.Id);
                    plan.Structures.Add(Structure(SegmentKind.SafeZone, b, archers: 3));
                    plan.BudgetUsed += _cfg.SafeZoneCost;
                }

                // ---- barricades on the busiest narrow streets ----
                var barricade = new bool[_w * _h];
                float barricadeBudget = math.max(0f, budget - plan.BudgetUsed) * BarricadeBudgetShare;
                var blockedCenters = new List<int2>();
                float blocked = 0f;
                int[] dist = null;
                float[] traffic = null;
                for (int n = 0; n < MaxBarricades; n++)
                {
                    Trace(safe, barricade, out dist, out traffic);
                    if (!BestChoke(dist, traffic, barricade, blockedCenters, out var cells, out var choke, out float score)) break;
                    float cost = cells.Count * _cfg.BarricadeCellCost;
                    if (cost > barricadeBudget || score < 2f) break;
                    barricadeBudget -= cost;
                    plan.BudgetUsed += cost;
                    blocked += score;
                    blockedCenters.Add(choke);
                    var st = new PlannedStructure { Kind = SegmentKind.Barricade };
                    foreach (int c in cells) { barricade[c] = true; st.Cells.Add(c); }
                    Bounds(st);
                    plan.Structures.Add(st);
                }
                Trace(safe, barricade, out dist, out traffic);

                // ---- garrisons: buildings that see the most traffic ----
                var hot = new List<int>();
                for (int i = 0; i < traffic.Length; i++) if (traffic[i] > 0f) hot.Add(i);
                var weight = new float[hot.Count];
                for (int i = 0; i < hot.Count; i++) weight[i] = traffic[hot[i]];
                float r = _cfg.TowerRange, r2 = r * r;
                // which hot cells each building sees: computed once through 16-cell bins
                const int Bin = 16;
                int bw = (_w + Bin - 1) / Bin, bh = (_h + Bin - 1) / Bin;
                var bins = new List<int>[bw * bh];
                for (int i = 0; i < hot.Count; i++)
                {
                    int k = (hot[i] / _w / Bin) * bw + (hot[i] % _w) / Bin;
                    (bins[k] ??= new List<int>()).Add(i);
                }
                var sees = new Dictionary<int, List<int>>();
                foreach (var b in _buildings)
                {
                    if (safeIds.Contains(b.Id) || b.Cells.Count < 4) continue;
                    var c = b.Center;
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

                var used = new HashSet<int>(safeIds);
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

                plan.Score = covered + blocked * 2f;
                Explain(plan, safe);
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

            /// <summary>Dijkstra from the walkable ring around the safe zones, then path traffic from the edge entries.</summary>
            private void Trace(List<Building> safe, bool[] barricade, out int[] dist, out float[] traffic)
            {
                int n = _w * _h;
                dist = new int[n];
                for (int i = 0; i < n; i++) dist[i] = int.MaxValue;
                var heap = new MinHeapLong();
                foreach (var b in safe)
                foreach (int i in b.Cells)
                {
                    int x = i % _w, z = i / _w;
                    for (int dz = -1; dz <= 1; dz++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int nx = x + dx, nz = z + dz;
                        if (!In(nx, nz)) continue;
                        int j = nz * _w + nx;
                        if (!_walkable[j] || dist[j] == 0) continue;
                        dist[j] = 0;
                        heap.Push(0, j);
                    }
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

            /// <summary>The busiest street cross-section no wider than <see cref="MaxBarricadeWidth"/> cells.</summary>
            private bool BestChoke(int[] dist, float[] traffic, bool[] barricade, List<int2> taken,
                out List<int> cells, out int2 choke, out float score)
            {
                cells = null;
                choke = default;
                score = 0f;
                for (int i = 0; i < traffic.Length; i++)
                {
                    if (traffic[i] <= score || barricade[i]) continue;
                    int d = dist[i] / StraightCost;
                    if (d < 6 || d > 70) continue;
                    int x = i % _w, z = i / _w;
                    bool near = false;
                    foreach (var t in taken) near |= math.abs(t.x - x) + math.abs(t.y - z) < 8;
                    if (near) continue;

                    // path direction: towards the lowest neighbour
                    int2 dir = int2.zero;
                    int best = dist[i];
                    for (int k = 0; k < 8; k++)
                    {
                        int nx = x + Dx[k], nz = z + Dz[k];
                        if (!In(nx, nz)) continue;
                        int j = nz * _w + nx;
                        if (dist[j] < best) { best = dist[j]; dir = new int2(Dx[k], Dz[k]); }
                    }
                    if (dir.Equals(int2.zero)) continue;
                    var perp = new int2(-dir.y, dir.x);

                    var cross = new List<int> { i };
                    bool closed = true;
                    for (int side = -1; side <= 1 && closed; side += 2)
                    {
                        bool hitWall = false;
                        for (int s = 1; s <= MaxBarricadeWidth; s++)
                        {
                            int cx = x + perp.x * s * side, cz = z + perp.y * s * side;
                            if (!In(cx, cz) || !_walkable[cz * _w + cx]) { hitWall = true; break; }
                            cross.Add(cz * _w + cx);
                        }
                        closed &= hitWall;
                    }
                    if (!closed || cross.Count > MaxBarricadeWidth) continue;

                    // diagonal streets: thicken by one step along the path so units can't slip through corners
                    if (dir.x != 0 && dir.y != 0)
                    {
                        int count = cross.Count;
                        for (int k = 0; k < count; k++)
                        {
                            int cx = cross[k] % _w + dir.x, cz = cross[k] / _w;
                            if (In(cx, cz) && _walkable[cz * _w + cx] && !cross.Contains(cz * _w + cx)) cross.Add(cz * _w + cx);
                        }
                    }

                    float s2 = traffic[i];
                    if (s2 > score) { score = s2; cells = cross; choke = new int2(x, z); }
                }
                return cells != null;
            }

            private void Explain(DefensePlan plan, List<Building> safe)
            {
                var center = new float2(_w * 0.5f, _h * 0.5f);
                int cells = 0;
                foreach (var b in safe) cells += b.Cells.Count;
                plan.Reasons.Add(safe.Count == 1
                    ? $"Sığınak: {DirectionNames[Direction(center, safe[0].Center)]} tarafta büyük bir bina ({cells} hücre)"
                    : $"{safe.Count} sığınak, toplam {cells} hücre: savunma bölündü");

                int barricades = 0, garrisons = 0, archers = 0;
                var dirs = new int[8];
                foreach (var st in plan.Structures)
                {
                    if (st.Kind == SegmentKind.Barricade) { barricades++; dirs[Direction(safe[0].Center, st.Center)]++; }
                    if (st.Kind == SegmentKind.Garrison) { garrisons++; archers += st.Archers; }
                }
                if (barricades > 0)
                {
                    int top = 0;
                    for (int d = 1; d < 8; d++) if (dirs[d] > dirs[top]) top = d;
                    plan.Reasons.Add($"{barricades} barikat: en yoğun yaklaşım yolları kesildi (çoğu {DirectionNames[top]})");
                }
                plan.Reasons.Add($"{garrisons} okçulu bina, toplam {archers} okçu: sürünün geçeceği sokakları görüyor");

                if (_memory != null)
                {
                    int top = -1, max = 0;
                    for (int d = 0; d < 8 && d < _memory.Length; d++) if (_memory[d] > max) { max = _memory[d]; top = d; }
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

        /// <summary>Writes the plan into the castle buffers (segments, their cells, archers).</summary>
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
