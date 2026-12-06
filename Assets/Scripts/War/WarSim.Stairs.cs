using System.Collections.Generic;
using HordeSimulator.Map;
using Unity.Collections;
using Unity.Mathematics;

namespace HordeSimulator.War
{
    /// <summary>
    /// Stairs up the walls (2026-12-06, Yavuz: "put stairs along the walls every so often, the men go up them and
    /// line the wall like in a real game; now they seem to teleport"). Stone flights against the town side of the
    /// curtain walls, one every StairEvery cells. A regiment sent to a wall marches to the foot of the flight
    /// nearest the spot and its men go up one after another (StairGap apart, ClimbTime each), then walk along the
    /// wall walk to their places (round towers and over gates by the wall graph); the first up go farthest. Sent
    /// elsewhere, they walk to the nearest flight and come down it the same way. The enemy uses the flights too
    /// (they are inside the walls: once in the town, any wall can be climbed). Deterministic.
    /// </summary>
    public partial class WarSim
    {
        public struct Stair
        {
            public float2 Foot;    // on the ground, where the flight starts
            public float2 Landing; // its top end: the ground cell against the wall (the man is up at wall height)
            public float2 Top;     // the wall cell he steps onto
            public int Struct;     // the wall it climbs
            public int Lanes;      // men abreast on it (3 where there is room beside it, else 1)
        }

        /// <summary>Most men abreast on a flight (2026-12-06, Yavuz: "make the stairs a bit bigger, two or three abreast").</summary>
        private const int MaxLanes = 3;

        /// <summary>A lane of a flight: off its middle line, away from the wall.</summary>
        private static float2 LaneOffset(Stair s, int lane)
        {
            if (s.Lanes <= 1) return 0f;
            var outward = math.normalizesafe(s.Landing - s.Top);
            return outward * (0.25f + (lane - (s.Lanes - 1) * 0.5f) * 0.45f);
        }

        /// <summary>A lane of the flight free for the next man now (-1 none).</summary>
        private int FreeLane(int stair)
        {
            for (int l = 0; l < Stairs[stair].Lanes; l++) if (_stairFree[stair * MaxLanes + l] <= Time) return l;
            return -1;
        }

        /// <summary>The flights up the walls (built with the walls; drawn by WarTrial).</summary>
        public readonly List<Stair> Stairs = new List<Stair>();

        /// <summary>Cells between two flights (at least), and the cells a flight runs along its wall.</summary>
        private const int StairEvery = 16, StairRun = 3;
        /// <summary>Seconds between two men setting foot on a flight, and to go up (or down) it.</summary>
        public float StairGap = 0.35f, ClimbTime = 2f;
        /// <summary>A man of the regiment this near the foot of its flight may take it.</summary>
        private const float StairReach = 3.5f;

        private float[] _stairFree;      // per flight and lane: battle time it takes the next man
        private int[] _flightLane;
        private int[] _flight;           // per man: the flight he is on (-1 none)
        private bool[] _flightUp;
        private float[] _flightT;        // 0..1 up (or down) the flight
        private int[] _flightPlace;      // going up: the place he goes to on the wall (structure << 16 | place)
        private int[] _downStair;        // per man up on the wall, leaving it: the flight he goes down (-1 none)
        private readonly List<int> _onFlight = new List<int>();
        private readonly List<int> _descending = new List<int>();
        /// <summary>A regiment going up one flight: the wall places still to be taken by it (the farthest first).</summary>
        private class FlightQueue
        {
            public int Stair;
            public readonly List<int> Places = new List<int>();
            public float Since; // battle time of the last man onto it (a flight nobody reaches is given up)
            public int Waiting; // men of the regiment waiting at its foot (this step)
        }

        /// <summary>Per regiment going up: its flights (its own first, then up to two more along its stretch).</summary>
        private readonly Dictionary<int, List<FlightQueue>> _upQueue = new Dictionary<int, List<FlightQueue>>();
        private int[] _manStair; // per man below: the other flight of his regiment he is to go up (-1: its own)
        private float2[] _waitAt; // and where he waits at its foot
        /// <summary>Flights a regiment goes up by at once, at most (2026-12-06, Yavuz: 90 s for 250 men was too long).</summary>
        private const int MaxFlights = 3;
        /// <summary>A flight none of its men has reached for this long is given up (its places to the regiment's own).</summary>
        private const float FlightGiveUp = 15f;

        // the wall graph: which structure touches which on the wall walk, the next one on the way between any two,
        // and where two neighbours meet (MoveJob: a man up there walks round a tower instead of into its corner)
        private NativeArray<int> _cellStruct;  // per cell: the structure whose top it is (-1 none)
        private NativeArray<int> _wallNext;    // [a * S + b]: the neighbour of a on the way to b (-1 no way, b if a == b)
        private NativeArray<float2> _wallJoint; // [a * S + n]: where neighbours a and n meet
        private bool _wallGraphDirty = true;

        /// <summary>The man is on a flight: how high (for drawing), else -1.</summary>
        public float FlightHeight(int i)
        {
            if (_flight == null || _flight[i] < 0) return -1f;
            float t = math.saturate(_flightT[i]);
            float h = Structures[Stairs[_flight[i]].Struct].Height;
            return h * (_flightUp[i] ? t : 1f - t);
        }

        /// <summary>The way a man on a flight faces (up it or down it).</summary>
        public float2 FlightFacing(int i)
        {
            var s = Stairs[_flight[i]];
            var d = math.normalizesafe(s.Landing - s.Foot, new float2(0f, 1f));
            return _flightUp[i] ? d : -d;
        }

        private bool OnFlight(int i) => _flight != null && _flight[i] >= 0;

        /// <summary>Below, on his way to (or waiting at) another flight of his regiment: out of its ranks.</summary>
        private bool ToOtherFlight(int i) => _manStair != null && _manStair[i] >= 0;

        private void BuildStairs()
        {
            int n = Count;
            _flight = new int[n];
            _flightUp = new bool[n];
            _flightT = new float[n];
            _flightPlace = new int[n];
            _flightLane = new int[n];
            _downStair = new int[n];
            _manStair = new int[n];
            _waitAt = new float2[n];
            for (int i = 0; i < n; i++) _flight[i] = _downStair[i] = _manStair[i] = -1;
            Stairs.Clear();
            // the candidates: a wall cell with open ground (inside the town) beside it, the ground running on
            // along the wall for the flight. Roomy feet first (a regiment waits there), away from the gates
            var good = new List<Stair>();
            var tight = new List<Stair>();
            foreach (var st in Structures)
            {
                if (st.Kind != Fortification.Wall) continue;
                foreach (int c in st.Cells)
                {
                    int x = c % W, z = c / W;
                    for (int d = 0; d < 4; d++)
                    {
                        var nrm = d == 0 ? new int2(1, 0) : d == 1 ? new int2(-1, 0) : d == 2 ? new int2(0, 1) : new int2(0, -1);
                        int gx = x + nrm.x, gz = z + nrm.y;
                        if (!StairGround(gx, gz)) continue;
                        for (int s = -1; s <= 1; s += 2)
                        {
                            var a = new int2(-nrm.y, nrm.x) * s;
                            bool ok = true;
                            for (int k = 1; k <= StairRun && ok; k++)
                            {
                                ok = StairGround(gx + a.x * k, gz + a.y * k);
                                int wx = x + a.x * k, wz = z + a.y * k;
                                if (k < StairRun) ok &= wx >= 0 && wz >= 0 && wx < W && wz < H && _wallWalk[wz * W + wx] == 1;
                            }
                            if (!ok) continue;
                            var foot = new float2(gx + a.x * StairRun + 0.5f, gz + a.y * StairRun + 0.5f);
                            var stair = new Stair
                            {
                                Foot = foot, Landing = new float2(gx + 0.5f, gz + 0.5f), Top = new float2(x + 0.5f, z + 0.5f), Struct = st.Id
                            };
                            bool nearGate = false;
                            foreach (var g in Structures)
                                if (g.Kind == Fortification.Gate && math.distancesq(g.Center, stair.Top) < 8f * 8f) nearGate = true;
                            if (nearGate) continue;
                            // room for a wide flight: a second row of open ground beside the first
                            bool wide = true;
                            for (int k = 0; k <= StairRun && wide; k++)
                                wide = StairGround(gx + nrm.x + a.x * k, gz + nrm.y + a.y * k);
                            stair.Lanes = wide ? MaxLanes : 1;
                            bool roomy = wide;
                            for (int dz = -1; dz <= 1 && roomy; dz++)
                            for (int dx = -1; dx <= 1 && roomy; dx++)
                                roomy = StairGround((int)foot.x + dx, (int)foot.y + dz);
                            (roomy ? good : tight).Add(stair);
                        }
                    }
                }
            }
            foreach (var list in new[] { good, tight })
            foreach (var c in list)
            {
                bool far = true;
                foreach (var s in Stairs)
                    if (math.distancesq(s.Top, c.Top) < StairEvery * StairEvery) { far = false; break; }
                if (far) Stairs.Add(c);
            }
            _stairFree = new float[Stairs.Count * MaxLanes];
        }

        private bool StairGround(int x, int z)
        {
            if (x < 0 || z < 0 || x >= W || z >= H) return false;
            int c = z * W + x;
            return _walk[c] == 1 && _wallWalk[c] == 0 && (TownSide == null || TownSide[c]);
        }

        private void DisposeStairs()
        {
            if (_cellStruct.IsCreated) _cellStruct.Dispose();
            if (_wallNext.IsCreated) _wallNext.Dispose();
            if (_wallJoint.IsCreated) _wallJoint.Dispose();
        }

        /// <summary>Which structure touches which on the wall walk now (again when a stretch is knocked down).</summary>
        private void BuildWallGraph()
        {
            _wallGraphDirty = false;
            _reserve.Clear(); // the ground by the feet may have changed (rubble)
            int S = math.max(1, Structures.Count);
            if (!_cellStruct.IsCreated)
            {
                _cellStruct = new NativeArray<int>(W * H, Allocator.Persistent);
                _wallNext = new NativeArray<int>(S * S, Allocator.Persistent);
                _wallJoint = new NativeArray<float2>(S * S, Allocator.Persistent);
                for (int c = 0; c < _cellStruct.Length; c++) _cellStruct[c] = -1;
                foreach (var st in Structures) foreach (int c in st.Cells) _cellStruct[c] = st.Id;
            }
            var sum = new float2[S * S];
            var cnt = new int[S * S];
            var lo = new float2[S * S];
            var hi = new float2[S * S];
            foreach (var st in Structures)
            foreach (int c in st.Cells)
            {
                if (_wallWalk[c] == 0) continue;
                int x = c % W, z = c / W;
                for (int d = 0; d < 4; d++)
                {
                    int nx = x + (d == 0 ? 1 : d == 1 ? -1 : 0), nz = z + (d == 2 ? 1 : d == 3 ? -1 : 0);
                    if (nx < 0 || nz < 0 || nx >= W || nz >= H) continue;
                    int nc = nz * W + nx;
                    int t = _cellStruct[nc];
                    if (t < 0 || t == st.Id || _wallWalk[nc] == 0) continue;
                    var at = new float2((x + nx) * 0.5f + 0.5f, (z + nz) * 0.5f + 0.5f);
                    int e = st.Id * S + t;
                    if (cnt[e] == 0) lo[e] = hi[e] = at;
                    lo[e] = math.min(lo[e], at);
                    hi[e] = math.max(hi[e], at);
                    sum[e] += at;
                    cnt[e]++;
                }
            }
            var adj = new List<int>[S];
            for (int a = 0; a < S; a++)
            {
                adj[a] = new List<int>();
                for (int b = 0; b < S; b++)
                {
                    int e = a * S + b;
                    if (cnt[e] == 0) continue;
                    adj[a].Add(b);
                    // touching in two places (a wall on both sides of a gate): no one meeting point (-1: straight on)
                    _wallJoint[e] = math.cmax(hi[e] - lo[e]) > 3f ? new float2(-1f) : sum[e] / cnt[e];
                }
            }
            // from every structure b outwards: each one reached learns its step towards b
            var queue = new Queue<int>();
            for (int b = 0; b < S; b++)
            {
                for (int a = 0; a < S; a++) _wallNext[a * S + b] = -1;
                _wallNext[b * S + b] = b;
                queue.Enqueue(b);
                while (queue.Count > 0)
                {
                    int v = queue.Dequeue();
                    foreach (int u in adj[v])
                    {
                        if (_wallNext[u * S + b] >= 0) continue;
                        _wallNext[u * S + b] = v;
                        queue.Enqueue(u);
                    }
                }
            }
        }

        /// <summary>One can walk on the wall walk from structure a to b.</summary>
        private bool WallLinked(int a, int b) => a >= 0 && b >= 0 && (a == b || _wallNext[a * Structures.Count + b] >= 0);

        /// <summary>
        /// The flight to go up to `st` near `near`: the shortest walk to its foot plus twice the way along the wall
        /// from its top to the spot. -1 if none (no flights on this map, or none near).
        /// </summary>
        private int PickStair(Regiment r, Structure st, float2 near, bool insideOnly, out int steps)
        {
            steps = int.MaxValue;
            int best = -1;
            float bestScore = float.MaxValue;
            for (int k = 0; k < Stairs.Count; k++)
            {
                var s = Stairs[k];
                if (_wallWalk[CellOf(s.Top)] == 0 || !WallLinked(s.Struct, st.Id)) continue;
                float toSpot = math.distance(s.Top, near);
                if (toSpot > 40f) continue;
                int foot = CellOf(s.Foot);
                if (insideOnly && !TownSide[foot]) continue;
                int f = _form[r.Id * W * H + foot];
                if (f == int.MaxValue) continue;
                float score = f + toSpot * 2f;
                if (score < bestScore) { bestScore = score; best = k; steps = f; }
            }
            return best;
        }

        /// <summary>
        /// At the foot of its flight: the places on the wall are the regiment's (the nearest the spot), its men
        /// go up one by one (StepStairs). Men of it already up (coming down, or moved along the wall) take the
        /// nearest places at once.
        /// </summary>
        private void ClimbByStair(Regiment r)
        {
            var stair = Stairs[r.Stair];
            var free = new List<(int s, int k, float d)>();
            foreach (var s in Structures)
            {
                if (s.Kind == Fortification.Gate || !WallLinked(stair.Struct, s.Id)) continue;
                for (int k = 0; k < s.Slots.Length; k++)
                {
                    if (s.SlotOwner[k] >= 0 || _wallWalk[CellOf(s.Slots[k])] == 0) continue;
                    float d = math.distance(s.Slots[k], r.WallAt);
                    if (d < 70f) free.Add((s.Id, k, d)); // (a big regiment lines a long stretch)
                }
            }
            free.Sort((a, b) => a.d != b.d ? a.d.CompareTo(b.d) : (a.s * 65536 + a.k).CompareTo(b.s * 65536 + b.k));
            var up = new List<int>();
            int men = 0;
            foreach (int i in r.Members)
            {
                if (Alive[i] == 0) continue;
                men++;
                if (OnWall[i] == 1) { up.Add(i); _downStair[i] = -1; }
            }
            int want = math.min(free.Count, men);
            var places = new List<int>(want);
            for (int q = 0; q < want; q++)
            {
                var (s, k, _) = free[q];
                Structures[s].SlotOwner[k] = r.Id;
                places.Add(s << 16 | k);
            }
            // the men up there already: the nearest place each
            foreach (int i in up)
            {
                int best = -1;
                float bd = float.MaxValue;
                for (int q = 0; q < places.Count; q++)
                {
                    float d = math.distancesq(PlaceAt(places[q]), Pos[i]);
                    if (d < bd) { bd = d; best = q; }
                }
                if (best < 0) { Slot[i] = Pos[i]; continue; }
                Slot[i] = PlaceAt(places[best]);
                places.RemoveAt(best);
            }
            // the flights along its stretch: its own, and up to two more whose tops are among its places (a
            // regiment lines a long stretch of wall: it goes up all the stairs on it, not one)
            var queues = new List<FlightQueue> { new FlightQueue { Stair = r.Stair, Since = Time } };
            bool inTown = TownSide != null && TownSide[CellOf(stair.Foot)];
            var near = new List<(int k, float d)>();
            for (int k = 0; k < Stairs.Count && places.Count > 0; k++)
            {
                if (k == r.Stair) continue;
                var s = Stairs[k];
                if (_wallWalk[CellOf(s.Top)] == 0 || !WallLinked(stair.Struct, s.Struct)) continue;
                if (TownSide != null && TownSide[CellOf(s.Foot)] != inTown) continue;
                float amid = float.MaxValue;
                foreach (int pl in places) amid = math.min(amid, math.distancesq(PlaceAt(pl), s.Top));
                if (amid > 3f * 3f) continue;
                near.Add((k, math.distancesq(s.Top, stair.Top)));
            }
            near.Sort((a, b) => a.d != b.d ? a.d.CompareTo(b.d) : a.k.CompareTo(b.k));
            for (int q = 0; q < near.Count && queues.Count < MaxFlights; q++) queues.Add(new FlightQueue { Stair = near[q].k, Since = Time });
            // each place to the flight nearest it; on each, the farthest from it first (the first up walk on
            // past the places of those behind)
            // (shared out evenly: the nearest flight that has not had its share yet, the places nearest a flight first)
            int share = (places.Count + queues.Count - 1) / queues.Count + 2;
            var order = new List<(int pl, float d)>();
            foreach (int pl in places)
            {
                float fd = float.MaxValue;
                foreach (var fq in queues) fd = math.min(fd, math.distancesq(PlaceAt(pl), Stairs[fq.Stair].Top));
                order.Add((pl, fd));
            }
            order.Sort((a, b) => a.d != b.d ? a.d.CompareTo(b.d) : a.pl.CompareTo(b.pl));
            foreach (var (pl, _) in order)
            {
                int fi = 0;
                float fd = float.MaxValue;
                for (int q = 0; q < queues.Count; q++)
                {
                    if (queues[q].Places.Count >= share) continue;
                    float d = math.distancesq(PlaceAt(pl), Stairs[queues[q].Stair].Top);
                    if (d < fd) { fd = d; fi = q; }
                }
                queues[fi].Places.Add(pl);
            }
            foreach (var fq in queues) SortFarFirst(fq);
            // the men below: as many as each other flight has places walk over to it, the nearest to it
            foreach (int i in r.Members) _manStair[i] = -1;
            for (int q = 1; q < queues.Count; q++)
            {
                var fq = queues[q];
                var foot = Stairs[fq.Stair].Foot;
                for (int n = 0; n < fq.Places.Count; n++)
                {
                    int best = -1;
                    float bd = float.MaxValue;
                    foreach (int i in r.Members)
                    {
                        if (Alive[i] == 0 || OnWall[i] == 1 || _flight[i] >= 0 || _manStair[i] >= 0) continue;
                        float d = math.distancesq(Pos[i], foot);
                        if (d < bd && WalksOver(i, fq.Stair, n)) { bd = d; best = i; }
                    }
                    if (best < 0) break;
                    _manStair[best] = fq.Stair;
                    _waitAt[best] = Slot[best] = WaitSpot(fq.Stair, n);
                }
            }
            _upQueue[r.Id] = queues;
            r.Climbed = true;
            r.Facing = r.TargetFacing = Outward(r.WallAt, stair.Foot, r.Facing);
        }

        private void SortFarFirst(FlightQueue fq)
        {
            var top = Stairs[fq.Stair].Top;
            fq.Places.Sort((a, b) =>
            {
                int c = math.distancesq(PlaceAt(b), top).CompareTo(math.distancesq(PlaceAt(a), top));
                return c != 0 ? c : a.CompareTo(b);
            });
        }

        /// <summary>Where the n-th man waiting at the foot of a flight stands: in a small block behind it.</summary>
        private float2 WaitSpot(int stair, int n)
        {
            var s = Stairs[stair];
            var away = math.normalizesafe(s.Foot - s.Landing, new float2(0f, 1f));
            var side = new float2(away.y, -away.x);
            int per = s.Lanes <= 1 ? 3 : 4;
            int row = math.min(n / per, 6);
            var p = s.Foot + LaneOffset(s, 1) + away * (0.6f + row * 0.5f) + side * ((n % per) - (per - 1) * 0.5f) * 0.45f;
            return Walkable(p) ? p : SnapWalkable(p);
        }

        /// <summary>Per flight: places on the ground nearest its foot, the nearest first (four to a cell).</summary>
        private readonly Dictionary<int, List<float2>> _reserve = new Dictionary<int, List<float2>>();

        /// <summary>
        /// Where the n-th man of a regiment left below its flight stands: the open ground nearest its foot, filled
        /// outwards cell by cell (round a house, up an alley: never two men on one spot, wherever the foot is).
        /// </summary>
        private float2 ReserveSpot(int stair, int n)
        {
            if (!_reserve.TryGetValue(stair, out var spots)) _reserve[stair] = spots = new List<float2>();
            if (n >= spots.Count) FillReserve(Stairs[stair], spots, n + 1);
            return spots[math.min(n, spots.Count - 1)];
        }

        private void FillReserve(Stair s, List<float2> spots, int want)
        {
            spots.Clear();
            want = math.max(want, 64);
            int start = CellOf(s.Foot);
            bool town = TownSide == null || TownSide[start];
            var seen = new HashSet<int> { start };
            var queue = new Queue<int>();
            queue.Enqueue(start);
            while (queue.Count > 0 && spots.Count < want)
            {
                int c = queue.Dequeue();
                int x = c % W, z = c / W;
                // the landing's row up against the wall stays clear for the men stepping off the flight
                if (c != CellOf(s.Landing))
                    for (int q = 0; q < 4; q++)
                        spots.Add(new float2(x + 0.25f + (q & 1) * 0.5f, z + 0.25f + (q >> 1) * 0.5f));
                for (int d = 0; d < 4; d++)
                {
                    int nx = x + (d == 0 ? 1 : d == 1 ? -1 : 0), nz = z + (d == 2 ? 1 : d == 3 ? -1 : 0);
                    if (nx < 0 || nz < 0 || nx >= W || nz >= H) continue;
                    int nc = nz * W + nx;
                    if (seen.Contains(nc) || !Walkable(nx, nz) || _wallWalk[nc] == 1) continue;
                    if (TownSide != null && TownSide[nc] != town) continue;
                    seen.Add(nc);
                    queue.Enqueue(nc);
                }
            }
            if (spots.Count == 0) spots.Add(s.Foot);
        }

        /// <summary>A straight walk on open ground from a to b (the way MoveJob takes a man to a place he can see).</summary>
        private bool GroundSight(float2 a, float2 b)
        {
            float len = math.distance(a, b);
            var d = (b - a) / math.max(len, 1e-4f);
            for (float t = 0.4f; t < len; t += 0.4f)
                if (!Walkable(a + d * t)) return false;
            return true;
        }

        /// <summary>Whether man i can walk straight over to the n-th waiting spot of a flight (in legs of 16).</summary>
        private bool WalksOver(int i, int stair, int n)
        {
            var to = WaitSpot(stair, n) - Pos[i];
            float l = math.length(to);
            return GroundSight(Pos[i], l > 16f ? Pos[i] + to / l * 16f : Pos[i] + to);
        }

        /// <summary>The regiment is not going up any more: its flights given up, its men below back in its ranks.</summary>
        private void DropUpQueue(Regiment r)
        {
            _upQueue.Remove(r.Id);
            if (_manStair == null) return;
            foreach (int i in r.Members) _manStair[i] = -1;
        }

        private float2 PlaceAt(int place) => Structures[place >> 16].Slots[place & 0xffff];

        /// <summary>A regiment on the wall sent down: each man walks to the nearest flight and goes down it.</summary>
        private bool DescendByStairs(Regiment r)
        {
            if (Stairs.Count == 0) return false;
            DropUpQueue(r);
            foreach (int i in r.Members)
            {
                if (Alive[i] == 0 || OnWall[i] == 0) continue;
                int s = NearestStair(Pos[i]);
                if (s < 0) return false; // cut off up there (both ways knocked down): the old way, at once
            }
            foreach (int i in r.Members)
            {
                if (Alive[i] == 0 || OnWall[i] == 0) continue;
                GoDown(i, NearestStair(Pos[i]));
            }
            return true;
        }

        private void GoDown(int i, int stair)
        {
            if (_downStair[i] < 0) _descending.Add(i);
            _downStair[i] = stair;
            Slot[i] = Stairs[stair].Top;
        }

        /// <summary>The flight nearest a man up on the wall that he can walk to (-1 none).</summary>
        private int NearestStair(float2 p)
        {
            int from = _cellStruct[CellOf(p)];
            int best = -1;
            float bd = float.MaxValue;
            for (int k = 0; k < Stairs.Count; k++)
            {
                var s = Stairs[k];
                if (_wallWalk[CellOf(s.Top)] == 0) continue;
                if (from >= 0 && !WallLinked(from, s.Struct)) continue;
                float d = math.distancesq(s.Top, p);
                if (d < bd) { bd = d; best = k; }
            }
            return best;
        }

        /// <summary>The men on the flights, the next ones onto them (up and down).</summary>
        private void StepStairs(float dt)
        {
            if (_flight == null || Stairs.Count == 0) return;
            // on the flights
            for (int q = 0; q < _onFlight.Count; q++)
            {
                int i = _onFlight[q];
                int k = _flight[i];
                var s = Stairs[k];
                bool done = Alive[i] == 0;
                if (!done)
                {
                    _flightT[i] += dt / math.max(0.05f, ClimbTime);
                    float t = math.saturate(_flightT[i]);
                    Pos[i] = (_flightUp[i] ? math.lerp(s.Foot, s.Landing, t) : math.lerp(s.Landing, s.Foot, t)) + LaneOffset(s, _flightLane[i]);
                    Vel[i] = 0f;
                    done = _flightT[i] >= 1f;
                    if (done && _flightUp[i])
                    {
                        OnWall[i] = 1;
                        Pos[i] = s.Top;
                        var r = Regiments[Reg[i]];
                        int pl = _flightPlace[i];
                        if (r.Climbed && Structures[pl >> 16].SlotOwner[pl & 0xffff] == r.Id) Slot[i] = PlaceAt(pl);
                        else GoDown(i, k); // sent elsewhere while he climbed: down again
                    }
                    else if (done)
                    {
                        OnWall[i] = 0;
                        Pos[i] = Slot[i] = s.Foot;
                    }
                }
                if (!done) continue;
                _flight[i] = -1;
                _onFlight.RemoveAt(q--);
            }
            // down: the men at the top of their flight step onto it, one at a time
            for (int q = 0; q < _descending.Count; q++)
            {
                int i = _descending[q];
                int k = _downStair[i];
                if (Alive[i] == 0 || OnWall[i] == 0 || k < 0) { _downStair[i] = -1; _descending.RemoveAt(q--); continue; }
                var s = Stairs[k];
                Slot[i] = s.Top;
                int downLane = FreeLane(k);
                if (downLane < 0 || math.distancesq(Pos[i], s.Top) > 0.8f * 0.8f) continue;
                if (_wallWalk[CellOf(s.Top)] == 0) { int other = NearestStair(Pos[i]); if (other >= 0) _downStair[i] = other; continue; }
                _stairFree[k * MaxLanes + downLane] = Time + StairGap;
                OnWall[i] = 0;
                StartFlight(i, k, false, 0, downLane);
                _downStair[i] = -1;
                _descending.RemoveAt(q--);
            }
            // up: on each flight of each climbing regiment, its man nearest the foot
            foreach (var r in Regiments)
            {
                if (!r.Climbed || r.Stair < 0 || r.Alive == 0 || !_upQueue.TryGetValue(r.Id, out var queues)) continue;
                // the men walking over to another flight: straight along the wall, a stretch at a time (a place far
                // off is otherwise reached by the regiment's road map, which leads back to its own flight)
                // (and the queue at each foot closes up as the men ahead go up)
                for (int f = 0; f < queues.Count; f++) queues[f].Waiting = 0;
                foreach (int i in r.Members)
                {
                    if (Alive[i] == 0 || _manStair[i] < 0 || OnWall[i] == 1 || _flight[i] >= 0) continue;
                    foreach (var fq in queues)
                        if (fq.Stair == _manStair[i]) { _waitAt[i] = WaitSpot(fq.Stair, fq.Waiting++); break; }
                    var to = _waitAt[i] - Pos[i];
                    float l = math.length(to);
                    var leg = l > 16f ? Pos[i] + to / l * 16f : _waitAt[i];
                    // a house or a corner in the way (the regiment's road map would only lead him back to its own
                    // flight, where he would stand in the crowd at its foot): back to the ranks
                    if (!GroundSight(Pos[i], leg)) { _manStair[i] = -1; continue; }
                    Slot[i] = leg;
                }
                for (int f = 0; f < queues.Count; f++)
                {
                    var fq = queues[f];
                    if (fq.Places.Count == 0)
                    {
                        // nothing more up there by this flight: the men still sent to it go back to the ranks
                        foreach (int i in r.Members) if (_manStair[i] == fq.Stair && _flight[i] < 0) _manStair[i] = -1;
                        continue;
                    }
                    if (f > 0 && Time - fq.Since > FlightGiveUp)
                    {
                        // nobody got to this one (houses in the way, the men killed): its places to the regiment's own
                        queues[0].Places.AddRange(fq.Places);
                        fq.Places.Clear();
                        SortFarFirst(queues[0]);
                        foreach (int i in r.Members) if (_manStair[i] == fq.Stair) _manStair[i] = -1;
                        continue;
                    }
                    var s = Stairs[fq.Stair];
                    if (_wallWalk[CellOf(s.Top)] == 0) continue;
                    // a man onto each free lane (two or three abreast)
                    for (int lane = FreeLane(fq.Stair); lane >= 0 && fq.Places.Count > 0; lane = FreeLane(fq.Stair))
                    {
                    int best = -1, called = 0, far = -1;
                    float bd = StairReach * StairReach, fd = float.MaxValue;
                    foreach (int i in r.Members)
                    {
                        if (Alive[i] == 0 || OnWall[i] == 1 || _flight[i] >= 0) continue;
                        // the men of this flight: those sent over to it (and on its own, the ranks)
                        bool mine = _manStair[i] == fq.Stair || (f == 0 && _manStair[i] < 0);
                        if (!mine) continue;
                        if (_manStair[i] == fq.Stair) called++;
                        float d = math.distancesq(Pos[i], s.Foot);
                        if (d < bd) { bd = d; best = i; }
                        if (_manStair[i] < 0 && d < fd && WalksOver(i, fq.Stair, called)) { fd = d; far = i; }
                    }
                    // nobody at the foot: the ranks behind are called up to it (a few at a time)
                    if (best < 0 && far >= 0 && called < 4 * s.Lanes)
                    {
                        _manStair[far] = fq.Stair;
                        _waitAt[far] = Slot[far] = WaitSpot(fq.Stair, called);
                    }
                    if (best < 0) break;
                    _stairFree[fq.Stair * MaxLanes + lane] = Time + StairGap;
                    _manStair[best] = -1;
                    fq.Since = Time;
                    StartFlight(best, fq.Stair, true, fq.Places[0], lane);
                    fq.Places.RemoveAt(0);
                    }
                }
            }
        }

        private void StartFlight(int i, int stair, bool up, int place, int lane)
        {
            _flightLane[i] = lane;
            _flight[i] = stair;
            _flightUp[i] = up;
            _flightT[i] = 0f;
            _flightPlace[i] = place;
            Vel[i] = 0f;
            Free[i] = 0;
            _onFlight.Add(i);
        }

        /// <summary>Men of the regiment still on their way up (the wall's places not all taken yet).</summary>
        private bool StillClimbing(Regiment r)
        {
            if (_upQueue.TryGetValue(r.Id, out var queues))
                foreach (var fq in queues) if (fq.Places.Count > 0) return true;
            foreach (int i in r.Members) if (Alive[i] == 1 && OnFlight(i)) return true;
            return false;
        }
    }
}
