using System;
using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;

namespace HordeSimulator.War
{
    /// <summary>
    /// The battle (M1): soldiers are bodies that collide and push each other (heavier, braced bodies push
    /// harder), walk to their slot in the regiment's formation, and fight whatever enemy is within reach.
    /// Regiments march their anchor along a distance field over the city's walkable cells; the formation
    /// narrows to fit the street. Archers shoot arrows that land with scatter. A simple AI can drive a team.
    /// Pure simulation, no Unity objects: the WarTrial view drives and draws it, tests can run it headless.
    /// Grid = window cells; position (x, z) is in cells, cell (floor x, floor z).
    /// </summary>
    public partial class WarSim : IDisposable
    {
        public readonly int W, H;
        public readonly List<Regiment> Regiments = new List<Regiment>();
        public float Time { get; private set; }
        public int Count { get; private set; }
        public readonly bool[] AiTeam = new bool[2];

        // soldiers
        public NativeArray<float2> Pos, Vel, Slot;
        public NativeArray<byte> Team, Type, Alive, Free;   // Free = fighting out of formation
        public NativeArray<byte> OnWall;                     // standing on a wall / tower (garrison)

        // ---- fortifications (siege): walls and towers block; gates block until broken
        public readonly List<Structure> Structures = new List<Structure>();
        /// <summary>The most a gate loses to swords and axes in a second (a ram is the way to break one quickly).</summary>
        public const float GateSwordDamagePerSecond = 8f;
        private float[] _gateBank; // per gate: sword blows not yet taken off the door (see the step)
        /// <summary>Gates broken since the last call to <see cref="TakeBrokenGates"/> (for the view's dust and shake).</summary>
        private readonly List<int> _brokenNow = new List<int>();
        private NativeArray<int> _gateAdj;      // per cell: gate structure index if it touches an intact gate, else -1
        private NativeArray<byte> _structTeam;
        private NativeArray<float> _gateDmg;
        public NativeArray<int> Reg;
        public NativeArray<float> Hp, AttackCd, ShootCd;
        private NativeArray<float2> _newPos, _newVel, _regFacing;
        private NativeArray<byte> _regBraced, _regRout;
        private NativeArray<float> _regMight; // how hard its men strike, by morale (WarSim.Morale.Might)
        // cells to the nearest house or wall (capped): in a street friendly regiments filter through each other,
        // in the open they stay solid blocks
        private NativeArray<byte> _clear;
        private NativeArray<int> _rearHits;
        private NativeArray<int> _head, _next, _regContact, _hits;
        private NativeArray<UnitStats> _stats;
        private NativeArray<byte> _walk;
        private NativeArray<int> _fields;      // regiment fields to the march target, Regiments.Count * W * H
        private NativeArray<int> _form;        // regiment fields to the anchor (soldiers rejoin the column by it)
        private NativeArray<int> _queue;       // BFS work queue (W * H)
        private float[] _slotTimer;
        private int[] _formCell;               // anchor cell each formation field was built from
        private float[] _formTimer;
        private int[][] _slotOrder;            // members in slot order (front rank first), re-sorted by position
        private float[] _reorderTimer;
        private NativeList<float2> _deadNow;
        private NativeList<byte> _deadTeam;
        private bool _built;

        /// <summary>A wall stretch, tower or gate on the battle grid.</summary>
        public class Structure
        {
            public int Id;
            public HordeSimulator.Map.Fortification Kind;
            public int[] Cells;
            public float2 Center;
            public float Height;          // cells (for drawing soldiers on top)
            public int Team;              // who holds it (garrisons, gates)
            public float Hp, MaxHp;       // gates
            public bool Broken;
            public bool Open;             // gates: standing open on purpose (walkable), see WarSim.Gates
            public bool Inner;            // gates: of an inner ring of walls (town on both sides): no front, no target
            public bool WantOpen;         // gates: being opened (true) or shut (false)
            public float OpenFrac;        // gates: 0 shut .. 1 open
            public int Garrison = -1;     // regiment standing on it
            public float2[] Slots;        // places on top (three a cell)
            public int[] SlotOwner;       // regiment standing in each place (-1 = free)
        }

        /// <summary>Adds a structure (before Build). Its cells must already be unwalkable in the grid.</summary>
        public Structure AddStructure(HordeSimulator.Map.Fortification kind, int[] cells, int team, float height)
        {
            if (_built) throw new InvalidOperationException("AddStructure after Build");
            float2 c = 0f;
            var slots = new List<float2>();
            foreach (int cell in cells)
            {
                var p = new float2(cell % W + 0.5f, cell / W + 0.5f);
                c += p;
                slots.Add(p + new float2(-0.25f, -0.2f));
                slots.Add(p + new float2(0.25f, -0.2f));
                slots.Add(p + new float2(0f, 0.25f));
            }
            var st = new Structure
            {
                Id = Structures.Count, Kind = kind, Cells = cells, Center = c / math.max(1, cells.Length), Height = height,
                Team = team, Slots = slots.ToArray(),
                MaxHp = kind == HordeSimulator.Map.Fortification.Gate ? 400f + 60f * System.Math.Min(cells.Length, 20) : 0f
            };
            st.Hp = st.MaxHp;
            Structures.Add(st);
            return st;
        }

        public List<int> TakeBrokenGates()
        {
            var l = new List<int>(_brokenNow);
            _brokenNow.Clear();
            return l;
        }

        public Structure StructureAt(int cell)
        {
            if (cell < 0 || cell >= W * H) return null;
            foreach (var st in Structures)
                foreach (int c in st.Cells)
                    if (c == cell) return st;
            return null;
        }

        public readonly List<(float2 pos, byte team)> Corpses = new List<(float2, byte)>();
        public readonly List<Arrow> Arrows = new List<Arrow>();
        public readonly int[] Losses = new int[2];
        public readonly int[] Strength = new int[2];
        /// <summary>Seconds spent: [0] regiments, [1] movement, [2] combat, [3] arrows and the rest.</summary>
        public readonly double[] Prof = new double[4];

        public struct Arrow
        {
            public float2 From, To;
            public float T, Duration;
            public byte Team;
            public float Damage;
            public int Shooter;
        }

        private readonly bool[] _walkManaged;
        private readonly List<(int team, UnitType type, int count, float2 anchor, float2 facing, int files)> _pending =
            new List<(int, UnitType, int, float2, float2, int)>();
        private Unity.Mathematics.Random _rng = new Unity.Mathematics.Random(0x5eed1234u);
        private float _aiTimer;

        public WarSim(bool[] walkable, int w, int h)
        {
            W = w;
            H = h;
            _walkManaged = walkable;
        }

        /// <summary>Debug: regiment field value at a point (int.MaxValue = unreachable).</summary>
        public int FieldAt(int regiment, float2 p)
        {
            int x = (int)math.floor(p.x), z = (int)math.floor(p.y);
            if (x < 0 || z < 0 || x >= W || z >= H) return int.MaxValue;
            return _fields[regiment * W * H + z * W + x];
        }

        public bool Walkable(int x, int z) => x >= 0 && z >= 0 && x < W && z < H && _walkManaged[z * W + x];
        public bool Walkable(float2 p) => Walkable((int)math.floor(p.x), (int)math.floor(p.y));

        // ============================================================ setup

        /// <summary>Queue a regiment (before Build). Anchor = front centre, facing = where the front looks.</summary>
        public void AddRegiment(int team, UnitType type, int count, float2 anchor, float2 facing, int files)
        {
            if (_built) throw new InvalidOperationException("AddRegiment after Build");
            _pending.Add((team, type, count, anchor, math.normalizesafe(facing, new float2(0f, 1f)), files));
        }

        /// <summary>Regiments the battle can hold, detachments included (each one owns two W*H fields).</summary>
        private int _capacity;
        public const int ExtraRegiments = 24;
        public int Capacity => _capacity;

        public void Build()
        {
            int n = 0;
            foreach (var p in _pending) n += p.count;
            int reserveAt = n;
            n += MilitiaReserve; // empty places for townsfolk who take up arms later (WarSim.Militia)
            _capacity = math.max(1, _pending.Count + ExtraRegiments);
            Count = n;
            Pos = new NativeArray<float2>(n, Allocator.Persistent);
            Vel = new NativeArray<float2>(n, Allocator.Persistent);
            Slot = new NativeArray<float2>(n, Allocator.Persistent);
            Team = new NativeArray<byte>(n, Allocator.Persistent);
            Type = new NativeArray<byte>(n, Allocator.Persistent);
            Alive = new NativeArray<byte>(n, Allocator.Persistent);
            Free = new NativeArray<byte>(n, Allocator.Persistent);
            OnWall = new NativeArray<byte>(n, Allocator.Persistent);
            _gateAdj = new NativeArray<int>(W * H, Allocator.Persistent);
            // gates first, then the barricades' places (WarSim.Works): both are hacked at from the cells next to them
            _structTeam = new NativeArray<byte>(Structures.Count + CivilianRules.MaxBarricades, Allocator.Persistent);
            _gateDmg = new NativeArray<float>(Structures.Count + CivilianRules.MaxBarricades, Allocator.Persistent);
            for (int k = 0; k < Structures.Count; k++) _structTeam[k] = (byte)Structures[k].Team;
            Reg = new NativeArray<int>(n, Allocator.Persistent);
            Hp = new NativeArray<float>(n, Allocator.Persistent);
            AttackCd = new NativeArray<float>(n, Allocator.Persistent);
            ShootCd = new NativeArray<float>(n, Allocator.Persistent);
            _newPos = new NativeArray<float2>(n, Allocator.Persistent);
            _newVel = new NativeArray<float2>(n, Allocator.Persistent);
            _regFacing = new NativeArray<float2>(_capacity, Allocator.Persistent);
            _regBraced = new NativeArray<byte>(_capacity, Allocator.Persistent);
            _regRout = new NativeArray<byte>(_capacity, Allocator.Persistent);
            _regMight = new NativeArray<float>(_capacity, Allocator.Persistent);
            _rearHits = new NativeArray<int>(_capacity, Allocator.Persistent);
            _next = new NativeArray<int>(n, Allocator.Persistent);
            _head = new NativeArray<int>(W * H, Allocator.Persistent);
            _walk = new NativeArray<byte>(W * H, Allocator.Persistent);
            for (int i = 0; i < W * H; i++) _walk[i] = (byte)(_walkManaged[i] ? 1 : 0);
            _clear = new NativeArray<byte>(W * H, Allocator.Persistent);
            BuildClearance();
            _regContact = new NativeArray<int>(_capacity, Allocator.Persistent);
            _hits = new NativeArray<int>(_capacity, Allocator.Persistent);
            _fields = new NativeArray<int>(_capacity * W * H, Allocator.Persistent);
            _form = new NativeArray<int>(_capacity * W * H, Allocator.Persistent);
            _queue = new NativeArray<int>(W * H, Allocator.Persistent);
            _slotTimer = new float[_capacity];
            _formCell = new int[_capacity];
            _formTimer = new float[_capacity];
            _slotOrder = new int[_capacity][];
            _reorderTimer = new float[_capacity];
            _deadNow = new NativeList<float2>(64, Allocator.Persistent);
            _deadTeam = new NativeList<byte>(64, Allocator.Persistent);
            _stats = new NativeArray<UnitStats>(UnitStats.Types, Allocator.Persistent);
            for (int t = 0; t < UnitStats.Types; t++) _stats[t] = UnitStats.For((UnitType)t);

            int s = 0;
            foreach (var p in _pending)
            {
                var r = new Regiment
                {
                    Id = Regiments.Count, Team = p.team, Type = p.type, Members = new int[p.count], Alive = p.count,
                    Initial = p.count, Anchor = p.anchor, Facing = p.facing, Files = math.max(2, p.files),
                    FilesNow = math.max(2, p.files), Order = RegimentOrder.Hold, Target = p.anchor,
                    TargetFacing = p.facing, Home = p.anchor - p.facing * 25f
                };
                Regiments.Add(r);
                var st = UnitStats.For(p.type);
                for (int k = 0; k < p.count; k++)
                {
                    int i = s + k;
                    r.Members[k] = i;
                    Team[i] = (byte)p.team;
                    Type[i] = (byte)p.type;
                    Alive[i] = 1;
                    Reg[i] = r.Id;
                    Hp[i] = st.Health;
                    AttackCd[i] = _rng.NextFloat(0f, st.AttackCooldown);
                    ShootCd[i] = _rng.NextFloat(0f, st.ShootCooldown);
                }
                s += p.count;
                _slotOrder[r.Id] = (int[])r.Members.Clone();
                _formCell[r.Id] = -1;
                BuildFormField(r);
                FitFiles(r);
                AssignSlots(r);
                foreach (int i in r.Members)
                {
                    var p0 = Slot[i] + _rng.NextFloat2(-0.05f, 0.05f);
                    if (!Walkable(p0))
                    {
                        p0 = SnapWalkable(p0);
                        var q = p0 + _rng.NextFloat2(-0.3f, 0.3f); // spread a little, but never into a house
                        if (Walkable(q)) p0 = q;
                    }
                    Pos[i] = p0;
                }
                SetFieldTo(r, r.Anchor);
            }
            _pending.Clear();
            ReserveMilitia(reserveAt);
            _built = true;
            BuildWallState();
            BuildStairs();
            BuildWallGraph();
            PlaceWatches();
            BuildSiegeState();
            BuildPeople();
            BuildCivilians();
            BuildWorks();
            BuildGateAdjacency();
            Recount();
        }

        // ============================================================ orders

        /// <summary>
        /// March to `target` and face `facing` there. Unless `exact` (a door, a stair foot), a click on a house or
        /// into a closed yard means the nearest ground the regiment can walk to.
        /// </summary>
        public void OrderMove(Regiment r, float2 target, float2 facing, int files = -1, bool exact = false)
        {
            if (r.Routing) return; // running: deaf to orders until it rallies (WarSim.Morale)
            LeaveWall(r);
            r.BoardTower = -1;
            if (files > 0) r.Files = math.clamp(files, 2, 80);
            r.Order = RegimentOrder.Move;
            r.RamGate = -1;
            if (r.Docked) Undock(r);
            r.SiegeOn = -1;
            r.Bombarding = false;
            r.BombardRegiment = -1;
            r.Target = SnapWalkable(target);
            r.TargetFacing = math.normalizesafe(facing, r.Facing);
            if (!exact)
            {
                // a click on a house or into a closed yard: the nearest ground this regiment can actually walk to
                r.Target = NearestReachable(r, r.Target);
            }
            r.ChargeTarget = -1;
            r.BlockedFor = 0f;
            r.Waypoints.Clear();
            SetFieldTo(r, r.Target);
            foreach (int i in r.Members) Free[i] = 0;
            r.Broken = false;
            PlanRoute(r);
        }

        /// <summary>The open cell nearest to p that this regiment can walk to (p itself if it can).</summary>
        private float2 NearestReachable(Regiment r, float2 p)
        {
            if (Walkable(p) && PathSteps(r, p) != int.MaxValue) return p;
            int cx = (int)math.floor(p.x), cz = (int)math.floor(p.y);
            for (int rad = 1; rad <= 40; rad++)
            {
                float best = float.MaxValue;
                float2 at = p;
                for (int dz = -rad; dz <= rad; dz++)
                for (int dx = -rad; dx <= rad; dx++)
                {
                    if (math.abs(dx) != rad && math.abs(dz) != rad) continue;
                    int x = cx + dx, z = cz + dz;
                    if (!Walkable(x, z)) continue;
                    var q = new float2(x + 0.5f, z + 0.5f);
                    if (PathSteps(r, q) == int.MaxValue) continue;
                    float d = math.distancesq(q, p);
                    if (d < best) { best = d; at = q; }
                }
                if (best < float.MaxValue) return at;
            }
            return p;
        }

        /// <summary>
        /// The way to the target along the streets: down the road map from the anchor, then pulled straight
        /// wherever the way is open and kept off the corners of buildings. The regiment marches point to point.
        /// Nothing to plan if the target is in plain sight.
        /// </summary>
        private void PlanRoute(Regiment r)
        {
            var final = r.Target;
            if (ClearLine(r.Anchor, final)) return;
            int x = (int)math.floor(r.Anchor.x), z = (int)math.floor(r.Anchor.y);
            if (x < 0 || z < 0 || x >= W || z >= H) return;
            int baseIdx = r.Id * W * H;
            if (_fields[baseIdx + z * W + x] == int.MaxValue) return;
            // steepest descent over the field: cell centres from the anchor to the target
            var cells = new List<float2>();
            for (int guard = 0; guard < 6000; guard++)
            {
                int v = _fields[baseIdx + z * W + x];
                if (v == 0) break;
                int bx = -1, bz = -1, best = v;
                for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dz == 0) continue;
                    int nx = x + dx, nz = z + dz;
                    if (nx < 0 || nz < 0 || nx >= W || nz >= H) continue;
                    if (dx != 0 && dz != 0 && (_walk[z * W + nx] == 0 || _walk[nz * W + x] == 0)) continue;
                    int nv = _fields[baseIdx + nz * W + nx];
                    if (nv < best) { best = nv; bx = nx; bz = nz; }
                }
                if (bx < 0) break;
                x = bx;
                z = bz;
                cells.Add(new float2(x + 0.5f, z + 0.5f));
            }
            if (cells.Count == 0) return;
            cells[cells.Count - 1] = final;
            // pull the string: from each corner, on to the farthest point still in plain sight
            var pts = new List<float2>();
            var cur = r.Anchor;
            int i = 0;
            while (i < cells.Count - 1)
            {
                int j = i + 1;
                while (j + 1 < cells.Count && ClearLine(cur, cells[j + 1])) j++;
                cur = cells[j];
                pts.Add(cur);
                i = j;
            }
            if (pts.Count == 0 || math.distancesq(pts[pts.Count - 1], final) > 1e-4f) pts.Add(final);
            // keep the turns off the building corners: each bend moves up to 1.5 cells into the open
            for (int k = 0; k < pts.Count - 1; k++)
            {
                var prev = k == 0 ? r.Anchor : pts[k - 1];
                var next = pts[k + 1];
                var v = pts[k];
                float2 away = 0f;
                for (int a = 0; a < 16; a++)
                {
                    float ang = a * (math.PI / 8f);
                    var d = new float2(math.cos(ang), math.sin(ang));
                    for (float t = 0.5f; t <= 3f; t += 0.5f)
                        if (!Walkable(v + d * t)) { away -= d * (3.5f - t); break; }
                }
                if (math.lengthsq(away) < 1e-4f) continue;
                var dir = math.normalize(away);
                for (float push = 1.5f; push > 0.2f; push -= 0.5f)
                {
                    var c = v + dir * push;
                    if (Walkable(c) && ClearLine(prev, c) && ClearLine(c, next)) { pts[k] = c; break; }
                }
            }
            if (pts.Count < 2) return;
            // march to the first bend; the rest is the route
            r.Target = pts[0];
            SetFieldTo(r, r.Target);
            for (int k = 1; k < pts.Count; k++) r.Waypoints.Add(pts[k]);
        }

        /// <summary>
        /// Several regiments sent to one spot. Where there is room, side by side across the way they face (their
        /// shape kept). In a street (the line would stand in the houses or spill into the next lanes) they queue
        /// instead: the nearest takes the spot, each other one stops behind the one before it, on the way it
        /// came, so the regiments do not each go round a different block and jam at one crossing.
        /// </summary>
        public void OrderGroupMove(List<Regiment> sel, float2 p, float2 face)
        {
            if (sel.Count == 0) return;
            face = math.normalizesafe(face, sel[0].Facing);
            var right = Right(face);
            p = SnapWalkable(p);
            float total = 0f;
            foreach (var r in sel) total += r.Files * UnitStats.For(r.Type).Spacing + 2f;
            float x0 = -total * 0.5f;
            bool room = true;
            foreach (var r in sel)
            {
                float wdt = r.Files * UnitStats.For(r.Type).Spacing + 2f;
                var s = p + right * (x0 + wdt * 0.5f);
                // its place in sight of the spot (not behind a house, in the next lane), both ends on open ground
                var e0 = p + right * (x0 + 2f);
                var e1 = p + right * (x0 + wdt - 2f);
                if (!Walkable(s) || !ClearLine(p, s) || !Walkable(e0) || !Walkable(e1)) { room = false; break; }
                x0 += wdt;
            }
            if (room || sel.Count == 1)
            {
                x0 = -total * 0.5f;
                foreach (var r in sel)
                {
                    float wdt = r.Files * UnitStats.For(r.Type).Spacing + 2f;
                    OrderMove(r, p + right * (x0 + wdt * 0.5f), face);
                    x0 += wdt;
                }
                return;
            }
            // a queue: nearest along the streets first (not as the crow flies: the one further along the way would
            // stand in the street the other has to pass through). The road map to the spot, in the first one's field
            // (its own order rebuilds it)
            var order = new List<Regiment>(sel);
            SetFieldTo(order[0], p);
            int fo = order[0].Id * W * H;
            var steps = new Dictionary<Regiment, int>();
            foreach (var r in order)
            {
                var a = SnapWalkable(r.Anchor);
                int ax = math.clamp((int)math.floor(a.x), 0, W - 1), az = math.clamp((int)math.floor(a.y), 0, H - 1);
                steps[r] = _fields[fo + az * W + ax];
            }
            order.Sort((a, b) => steps[a].CompareTo(steps[b]));
            var lead = order[0];
            OrderMove(lead, p, face);
            // the lead's way back from the spot: Destination, the bends in reverse, its anchor
            var back = new List<float2>();
            for (int k = lead.Waypoints.Count - 1; k >= 0; k--) back.Add(lead.Waypoints[k]);
            back.Add(lead.Target);
            back.Add(lead.Anchor);
            float along = 0f;
            var prev = lead;
            for (int q = 1; q < order.Count; q++)
            {
                var r = order[q];
                // how deep the one in front stands here: as many abreast as the street holds
                var pst = UnitStats.For(prev.Type);
                int files = math.clamp(FitAcross(p, right, prev.Files * pst.Spacing * 0.5f, pst.Spacing), 2, math.max(2, prev.Files));
                along += math.ceil(math.max(1, prev.Alive) / (float)files) * pst.Spacing + 3f;
                // that far back along the way
                float2 at = back[back.Count - 1], dir = face;
                float left = along;
                for (int k = 0; k + 1 < back.Count; k++)
                {
                    float seg = math.distance(back[k], back[k + 1]);
                    if (seg < 1e-4f) continue;
                    dir = (back[k] - back[k + 1]) / seg; // pointing on towards the spot
                    if (left <= seg) { at = back[k] - dir * left; break; }
                    left -= seg;
                }
                OrderMove(r, at, dir);
                prev = r;
            }
        }

        /// <summary>March through the given points in order (the route the player drew), facing `facing` at the end.</summary>
        public void OrderPath(Regiment r, IList<float2> points, float2 facing, int files = -1)
        {
            if (points == null || points.Count == 0) return;
            OrderMove(r, points[0], facing, files);
            // the player's own route: drop the planned bends after the first point and follow the drawing
            var first = r.Destination;
            r.Waypoints.Clear();
            r.Target = first;
            SetFieldTo(r, r.Target);
            for (int k = 1; k < points.Count; k++) r.Waypoints.Add(SnapWalkable(points[k]));
        }

        // ============================================================ gates and garrisons

        private void BuildGateAdjacency()
        {
            for (int i = 0; i < W * H; i++) _gateAdj[i] = -1;
            foreach (var st in Structures)
            {
                if (st.Kind != HordeSimulator.Map.Fortification.Gate || st.Broken || st.Open) continue;
                foreach (int c in st.Cells)
                {
                    int x = c % W, z = c / W;
                    MarkAdj(x + 1, z, st.Id); MarkAdj(x - 1, z, st.Id); MarkAdj(x, z + 1, st.Id); MarkAdj(x, z - 1, st.Id);
                }
            }
            MarkBarricadeAdjacency();
        }

        internal void MarkAdj(int x, int z, int id)
        {
            if (x < 0 || z < 0 || x >= W || z >= H) return;
            int c = z * W + x;
            if (_walk[c] == 1) _gateAdj[c] = id;
        }

        /// <summary>The gate gives way: its passage opens and every route is planned again.</summary>
        private void BreakGate(Structure st)
        {
            WalkVersion++;
            st.Broken = true;
            st.Hp = 0f;
            foreach (int c in st.Cells)
            {
                _walk[c] = 1;
                _walkManaged[c] = true;
            }
            BuildGateAdjacency();
            foreach (var r in Regiments)
            {
                if (r.Alive == 0) continue;
                SetFieldTo(r, r.Target);
                BuildFormField(r);
            }
            _brokenNow.Add(st.Id);
            GateFell(st);
        }

        /// <summary>A walkable cell next to the structure that this regiment can reach (its side of the wall).</summary>
        public float2 AccessPoint(Regiment r, Structure st)
        {
            float2 best = r.Centroid;
            int bestD = int.MaxValue;
            foreach (int c in st.Cells)
            {
                int x = c % W, z = c / W;
                for (int k = 0; k < 4; k++)
                {
                    // side neighbours only: a blow lands on a gate from a cell that shares an edge with it
                    int nx = x + (k == 0 ? 1 : k == 1 ? -1 : 0), nz = z + (k == 2 ? 1 : k == 3 ? -1 : 0);
                    if (nx < 0 || nz < 0 || nx >= W || nz >= H) continue;
                    int n = nz * W + nx;
                    if (_walk[n] == 0) continue;
                    int d = _form[r.Id * W * H + n];
                    if (d < bestD) { bestD = d; best = new float2(nx + 0.5f, nz + 0.5f); }
                }
            }
            return best;
        }

        /// <summary>A ram rolls to the door of an enemy gate and batters it until it breaks. False if it cannot.</summary>
        public bool OrderRam(Regiment r, Structure gate)
        {
            if (r.Type != UnitType.Ram || gate == null || gate.Kind != HordeSimulator.Map.Fortification.Gate ||
                gate.Broken || gate.Team == r.Team) return false;
            var access = AccessPoint(r, gate);
            if (PathSteps(r, access) == int.MaxValue) return false;
            OrderMove(r, access, math.normalizesafe(gate.Center - access, r.Facing), -1, true);
            r.RamGate = gate.Id;
            return true;
        }

        /// <summary>The ram's head is at the door: an open cell next to the gate within a cell of its front.</summary>
        private bool AtDoor(Regiment r, Structure gate)
        {
            int cx = (int)math.floor(r.Anchor.x), cz = (int)math.floor(r.Anchor.y);
            for (int dz = -1; dz <= 1; dz++)
            for (int dx = -1; dx <= 1; dx++)
            {
                int x = cx + dx, z = cz + dz;
                if (x < 0 || z < 0 || x >= W || z >= H) continue;
                if (_gateAdj[z * W + x] == gate.Id) return true;
            }
            return false;
        }

        /// <summary>Rams at their gate swing; the crew's strength sets the pace (half a crew, half the blows).</summary>
        private void Batter(float dt)
        {
            foreach (var r in Regiments)
            {
                r.Ramming = false;
                if (r.Type != UnitType.Ram || r.Alive == 0 || r.RamGate < 0) continue;
                var gate = Structures[r.RamGate];
                if (gate.Broken) { r.RamGate = -1; continue; }
                if (r.Order != RegimentOrder.Hold || !AtDoor(r, gate)) continue;
                r.Ramming = true;
                gate.Hp -= UnitStats.RamDamagePerSecond * math.min(1f, r.Alive / 8f) * dt;
                if (gate.Hp <= 0f) BreakGate(gate);
            }
        }

        // ============================================================ detachments

        /// <summary>
        /// The given soldiers leave their regiment and form a new one where they stand (same type, same
        /// facing, holding). Returns it, or null when nothing would change or there is no room.
        /// </summary>
        public Regiment Detach(Regiment from, IList<int> soldiers) => Detach(from, soldiers, false);

        /// <summary>
        /// As Detach; `attached`: the detachment still belongs to the regiment it came from (to its own parent if
        /// that is a detachment too) and goes back into it when the regiment gets its next order (see Rejoin).
        /// </summary>
        public Regiment Detach(Regiment from, IList<int> soldiers, bool attached)
        {
            if (from == null || Regiments.Count >= _capacity) return null;
            var take = new HashSet<int>();
            foreach (int i in soldiers)
                if (i >= 0 && i < Count && Alive[i] == 1 && Reg[i] == from.Id) take.Add(i);
            int aliveFrom = 0;
            foreach (int i in from.Members) if (Alive[i] == 1) aliveFrom++;
            if (take.Count == 0 || take.Count >= aliveFrom) return null;

            var keep = new List<int>();
            var moved = new List<int>();
            foreach (int i in from.Members)
            {
                if (take.Contains(i)) moved.Add(i);
                else keep.Add(i);
            }
            from.Members = keep.ToArray();
            _slotOrder[from.Id] = (int[])from.Members.Clone();

            float2 c = 0f;
            foreach (int i in moved) c += Pos[i];
            c /= moved.Count;
            var st = UnitStats.For(from.Type);
            int files = math.clamp((int)math.round(math.sqrt(moved.Count * 2f)), 2, from.Files);
            var r = new Regiment
            {
                Id = Regiments.Count, Team = from.Team, Type = from.Type, Members = moved.ToArray(), Alive = moved.Count,
                Initial = moved.Count, Facing = from.Facing, TargetFacing = from.Facing, Files = files, FilesNow = files,
                Home = from.Home, Order = RegimentOrder.Hold,
                Parent = attached ? (from.Parent >= 0 ? from.Parent : from.Id) : -1
            };
            // the new formation's front is in front of the group's centre
            int ranks = (moved.Count + files - 1) / files;
            // (in the open from the group: not snapped onto the far side of a wall or house)
            var mid = SnapWalkable(c);
            var front = SnapWalkable(c + from.Facing * (ranks * st.Spacing * 0.5f));
            r.Anchor = ClearLine(mid, front) ? front : mid;
            r.Target = r.Anchor;
            Regiments.Add(r);
            foreach (int i in moved)
            {
                Reg[i] = r.Id;
                Free[i] = 0;
            }
            _slotOrder[r.Id] = (int[])r.Members.Clone();
            _regContact[r.Id] = 0;
            _formCell[r.Id] = -1;
            SetFieldTo(r, r.Anchor);
            BuildFormField(r);
            FitFiles(r);
            ReorderSlots(r);
            AssignSlots(r);
            ReorderSlots(from);
            AssignSlots(from);
            Recount();
            // morale: the men who left are not losses; the detachment keeps the regiment's spirit
            from.Initial = math.max(from.Alive, from.Initial - moved.Count);
            from.MoraleSeen = from.Alive;
            r.Morale = from.Morale;
            r.MoraleSeen = r.Alive;
            return r;
        }

        /// <summary>Splits a regiment down the middle of its front: the left half becomes a new regiment.</summary>
        public Regiment SplitHalf(Regiment r)
        {
            if (r == null || r.Alive < 4) return null;
            var right = new float2(r.Facing.y, -r.Facing.x);
            var alive = new List<int>();
            foreach (int i in r.Members) if (Alive[i] == 1) alive.Add(i);
            alive.Sort((a, b) => math.dot(Pos[a] - r.Anchor, right).CompareTo(math.dot(Pos[b] - r.Anchor, right)));
            var left = alive.GetRange(0, alive.Count / 2);
            var half = Detach(r, left);
            if (half != null)
            {
                // the two halves keep standing where they are
                r.Files = r.FilesNow = math.max(2, r.Files / 2);
                half.Files = half.FilesNow = r.Files;
                var st = UnitStats.For(r.Type);
                float w = r.Files * st.Spacing * 0.5f;
                var aside = SnapWalkable(r.Anchor + right * w);
                if (ClearLine(r.Anchor, aside)) r.Anchor = aside;
                r.Target = r.Anchor;
                half.Anchor = half.Target = SnapWalkable(half.Anchor - right * 0f);
                SetFieldTo(r, r.Anchor);
                BuildFormField(r);
            }
            return half;
        }

        /// <summary>The detachments that still belong to this regiment (alive).</summary>
        public List<Regiment> Attached(Regiment parent)
        {
            var l = new List<Regiment>();
            foreach (var g in Regiments) if (g.Parent == parent.Id && g.Alive > 0) l.Add(g);
            return l;
        }

        /// <summary>
        /// The regiment's detachments come back into it (before it gets a new order): one regiment again, its own
        /// width kept. Nothing happens if it has none.
        /// </summary>
        public void Rejoin(Regiment parent)
        {
            var kids = Attached(parent);
            if (kids.Count == 0) return;
            foreach (var g in kids) LeaveWall(g);
            LeaveWall(parent);
            var members = new List<int>(parent.Members);
            int added = 0;
            foreach (var g in kids)
            {
                added += g.Initial;
                foreach (int i in g.Members)
                {
                    members.Add(i);
                    Reg[i] = parent.Id;
                    Free[i] = 0;
                }
                g.Members = new int[0];
                g.Alive = 0;
                g.Selected = false;
                g.Parent = -1;
                _slotOrder[g.Id] = g.Members;
            }
            parent.Members = members.ToArray();
            _slotOrder[parent.Id] = (int[])parent.Members.Clone();
            FitFiles(parent);
            ReorderSlots(parent);
            AssignSlots(parent);
            Recount();
            parent.Initial += added;
            parent.MoraleSeen = parent.Alive;
        }

        /// <summary>Merges regiments of one team and type into the largest of them. Returns it.</summary>
        public Regiment Merge(IList<Regiment> group)
        {
            Regiment into = null;
            foreach (var g in group) if (g != null && g.Alive > 0 && (into == null || g.Alive > into.Alive)) into = g;
            if (into == null) return null;
            var members = new List<int>(into.Members);
            int files = into.Files, added = 0;
            foreach (var g in group)
            {
                if (g == null || g == into || g.Alive == 0 || g.Team != into.Team || g.Type != into.Type) continue;
                added += g.Initial;
                foreach (int i in g.Members)
                {
                    members.Add(i);
                    Reg[i] = into.Id;
                    Free[i] = 0;
                }
                files += g.Files;
                g.Members = new int[0];
                g.Alive = 0;
                g.Selected = false;
                _slotOrder[g.Id] = g.Members;
            }
            into.Members = members.ToArray();
            into.Files = math.clamp(files, 2, 40);
            into.Parent = -1;
            _slotOrder[into.Id] = (int[])into.Members.Clone();
            FitFiles(into);
            ReorderSlots(into);
            AssignSlots(into);
            Recount();
            into.Initial += added;
            into.MoraleSeen = into.Alive;
            return into;
        }

        public void OrderHold(Regiment r)
        {
            if (r.Routing) return;
            HoldNow(r);
        }

        private void HoldNow(Regiment r)
        {
            LeaveWall(r);
            r.Order = RegimentOrder.Hold;
            r.Target = r.Anchor;
            r.TargetFacing = r.Facing;
            r.ChargeTarget = -1;
            SetFieldTo(r, r.Anchor);
            foreach (int i in r.Members) Free[i] = 0;
            r.Broken = false;
        }

        public void OrderCharge(Regiment r, int enemyRegiment = -1)
        {
            if (r.Routing) return;
            LeaveWall(r);
            var e = enemyRegiment >= 0 ? Regiments[enemyRegiment] : NearestEnemy(r);
            if (e == null || e.Alive == 0) return;
            r.BoardTower = -1;
            r.Order = RegimentOrder.Charge;
            r.ChargeTarget = e.Id;
            r.Target = e.Centroid;
            QueueField(r, r.Target, false); // no route planned from it: built with the others at the step's end
        }

        public void OrderRetreat(Regiment r)
        {
            LeaveWall(r);
            r.BoardTower = -1;
            r.Waypoints.Clear();
            r.Order = RegimentOrder.Retreat;
            r.Target = SnapWalkable(r.Home);
            r.TargetFacing = r.Facing;
            r.ChargeTarget = -1;
            SetFieldTo(r, r.Target);
            foreach (int i in r.Members) Free[i] = 0;
            r.Broken = false;
        }

        public Regiment NearestEnemy(Regiment r, UnitType? only = null)
        {
            Regiment best = null;
            float bd = float.MaxValue;
            foreach (var e in Regiments)
            {
                if (e.Team == r.Team || e.Alive == 0 || (only.HasValue && e.Type != only.Value) || Hidden(r.Team, e)) continue;
                float d = math.distancesq(e.Centroid, r.Centroid);
                if (d < bd) { bd = d; best = e; }
            }
            return best;
        }

        public float2 SnapWalkable(float2 p)
        {
            if (Walkable(p)) return p;
            for (int rad = 1; rad < 20; rad++)
                for (int dz = -rad; dz <= rad; dz++)
                for (int dx = -rad; dx <= rad; dx++)
                {
                    if (math.abs(dx) != rad && math.abs(dz) != rad) continue;
                    var q = new float2(math.floor(p.x) + dx + 0.5f, math.floor(p.y) + dz + 0.5f);
                    if (Walkable(q)) return q;
                }
            return p;
        }

        // ============================================================ step

        public void Step(float dt)
        {
            if (!_built || dt <= 0f) return;
            if (Siege != null && (Night || SiegeWinner >= 0)) return; // a long siege: night, the sim waits for the orders (WarSim.SiegeDays)
            Time += dt;
            if (_wallGraphDirty) BuildWallGraph();
            StepVision(dt); // what each side sees (WarSim.Vision): before the AI thinks
            if (AiTeam[0] || AiTeam[1])
            {
                _aiTimer -= dt;
                if (_aiTimer <= 0f)
                {
                    // both sides thinking: in turns, half a round apart (each still every 1.5 s, the work split over two frames)
                    bool both = AiTeam[0] && AiTeam[1];
                    _aiTimer = both ? 0.75f : 1.5f;
                    if (both) { RunAiFor(_aiTurn); _aiTurn ^= 1; }
                    else RunAi();
                }
            }
            double t0 = UnityEngine.Time.realtimeSinceStartupAsDouble;
            UpdateRegiments(dt);
            ReflowWalls(dt);
            double t1 = UnityEngine.Time.realtimeSinceStartupAsDouble;
            Prof[0] += t1 - t0;

            for (int r = 0; r < Regiments.Count; r++)
            {
                var reg = Regiments[r];
                _regFacing[r] = reg.Facing;
                bool still = reg.Order == RegimentOrder.Hold || (reg.Order == RegimentOrder.Move && math.distancesq(reg.Anchor, reg.Target) < 1f);
                _regBraced[r] = (byte)(still ? 1 : 0);
                _regRout[r] = (byte)(reg.Routing ? 1 : 0);
                _regMight[r] = Might(reg);
            }

            new BuildGridJob { Pos = Pos, Alive = Alive, Head = _head, Next = _next, W = W, H = H }.Run();
            new MoveJob
            {
                Pos = Pos, Vel = Vel, Slot = Slot, Team = Team, Type = Type, Alive = Alive, Free = Free, Reg = Reg,
                RegBraced = _regBraced, Clear = _clear, OnWall = OnWall, Head = _head, Next = _next, Walk = _walk, Fields = _form, Stats = _stats,
                WallWalk = _wallWalk, BridgeCell = _bridgeCell, SpdMul = SpdMul, CivDensity = _civDensity,
                CellStruct = _cellStruct, WallNext = _wallNext, WallJoint = _wallJoint, S = math.max(1, Structures.Count),
                NewPos = _newPos, NewVel = _newVel, AttackCd = AttackCd, W = W, H = H, Dt = dt
            }.Schedule(Count, 64).Complete();
            Pos.CopyFrom(_newPos);
            Vel.CopyFrom(_newVel);
            StepStairs(dt);
            double t2 = UnityEngine.Time.realtimeSinceStartupAsDouble;
            Prof[1] += t2 - t1;

            new BuildGridJob { Pos = Pos, Alive = Alive, Head = _head, Next = _next, W = W, H = H }.Run();
            for (int k = 0; k < _hits.Length; k++) { _hits[k] = 0; _rearHits[k] = 0; }
            for (int k = 0; k < _gateDmg.Length; k++) _gateDmg[k] = 0f;
            _deadNow.Clear();
            _deadTeam.Clear();
            new CombatJob
            {
                Pos = Pos, Vel = Vel, Team = Team, Type = Type, Alive = Alive, Reg = Reg, Hp = Hp, AttackCd = AttackCd,
                RegFacing = _regFacing, Free = Free, OnWall = OnWall, GateAdj = _gateAdj, StructTeam = _structTeam, GateDmg = _gateDmg,
                BridgeCell = _bridgeCell, AtkMul = AtkMul, Kills = Kills, TeamMul0 = TeamAttackMul[0], TeamMul1 = TeamAttackMul[1],
                Head = _head, Next = _next, Stats = _stats, Hits = _hits, RearHits = _rearHits, RegRout = _regRout, RegMight = _regMight, W = W, H = H,
                Seed = (uint)(Time * 1000f) * 2654435761u + 1u, DeadPos = _deadNow, DeadTeam = _deadTeam
            }.Run();
            for (int k = 0; k < _deadNow.Length; k++)
            {
                Corpses.Add((_deadNow[k], _deadTeam[k]));
                Losses[_deadTeam[k]]++;
            }
            for (int r = 0; r < Regiments.Count; r++)
            {
                _regContact[r] = _hits[r] > 0 ? 20 : math.max(0, _regContact[r] - 1);
                CountBlows(r, _hits[r], _rearHits[r]);
            }
            foreach (var st in Structures)
            {
                if (st.Kind != HordeSimulator.Map.Fortification.Gate || st.Broken) continue;
                // only a handful of men can swing at a door at once, however many press behind them: the blows of
                // this step go into a bank and the door takes at most GateSwordDamagePerSecond out of it (a blow
                // is not lost because it fell in a step of its own)
                _gateBank ??= new float[Structures.Count];
                _gateBank[st.Id] = math.min(_gateBank[st.Id] + _gateDmg[st.Id], GateSwordDamagePerSecond);
                float take = math.min(_gateBank[st.Id], GateSwordDamagePerSecond * dt);
                if (take <= 0f) continue;
                _gateBank[st.Id] -= take;
                st.Hp -= take;
                if (st.Hp <= 0f) BreakGate(st);
            }
            StepGates(dt);
            StepTactics(dt);
            StepBoarding(dt);
            HackBarricades(dt);
            Batter(dt);
            SiegeEngines(dt);
            double t3 = UnityEngine.Time.realtimeSinceStartupAsDouble;
            Prof[2] += t3 - t2;

            Shoot(dt);
            UpdateArrows(dt);
            PromoteVeterans();
            StepCivilians(dt);
            StepWorks(dt);
            UpdateResistance();
            Recount();
            UpdateMorale(dt);
            StepSiegeDay(dt); // a long siege: the relief, sunset (WarSim.SiegeDays)
            Prof[3] += UnityEngine.Time.realtimeSinceStartupAsDouble - t3;
        }

        private void Recount()
        {
            Strength[0] = Strength[1] = 0;
            foreach (var r in Regiments)
            {
                int alive = 0;
                float2 sum = 0f;
                foreach (int i in r.Members)
                {
                    if (Alive[i] == 0) continue;
                    alive++;
                    sum += Pos[i];
                }
                r.Alive = alive;
                if (alive > 0) r.Centroid = sum / alive;
                if (r.Parent >= 0 && Regiments[r.Parent].Alive == 0 && Regiments[r.Parent].Members.Length > 0) r.Parent = -1;
                Strength[r.Team] += alive;
            }
        }

        public bool Over(out int winner)
        {
            if (Siege != null)
            {
                // a long siege: a day's retreat is not the end (WarSim.SiegeDays)
                winner = SiegeWinner;
                if (winner >= 0) return true;
                int town = TownTeam;
                if (Withdrawn[town] || Strength[town] - ReliefStrength() == 0) { winner = 1 - town; return true; }
                if (Strength[1 - town] == 0) { winner = town; return true; }
                return false;
            }
            winner = Strength[0] > 0 && Strength[1] == 0 ? 0 : Strength[1] > 0 && Strength[0] == 0 ? 1 : -1;
            // a side that sounded the retreat has lost (WarSim.Morale)
            if (winner < 0 && Withdrawn[1] && !Withdrawn[0]) winner = 0;
            if (winner < 0 && Withdrawn[0] && !Withdrawn[1]) winner = 1;
            return Strength[0] == 0 || Strength[1] == 0 || Withdrawn[0] || Withdrawn[1];
        }

        // ============================================================ regiments

        private void UpdateRegiments(float dt)
        {
            foreach (var r in Regiments)
            {
                if (r.Alive == 0) continue;
                r.Engaged = _regContact[r.Id] > 0;
                var st = UnitStats.For(r.Type);

                if (r.Order == RegimentOrder.Charge)
                {
                    var e = r.ChargeTarget >= 0 ? Regiments[r.ChargeTarget] : null;
                    // the one charged is gone (or now up on a wall out of reach): the next one we can get at
                    if (e == null || e.Alive == 0 || OnlyOnWall(e)) e = NearestReachableEnemy(r);
                    if (e == null) { OrderHold(r); continue; }
                    r.ChargeTarget = e.Id;
                    if ((r.RepathTimer -= dt) <= 0f)
                    {
                        r.RepathTimer = 0.75f;
                        // the field again only if the enemy has really moved (a full-map search each time)
                        if (math.distancesq(r.Target, e.Centroid) > 2f * 2f)
                        {
                            r.Target = SnapWalkable(e.Centroid);
                            QueueField(r, r.Target, false);
                        }
                    }
                    // close enough: ranks break, everyone goes for the nearest enemy
                    bool close = math.distance(r.Centroid, e.Centroid) < 9f + st.Speed;
                    if (close != r.Broken)
                    {
                        r.Broken = close;
                        foreach (int i in r.Members) Free[i] = (byte)(close ? 1 : 0);
                    }
                }

                if (r.Order != RegimentOrder.Hold && r.Order != RegimentOrder.Charge || (r.Order == RegimentOrder.Charge && !r.Engaged))
                    MarchAnchor(r, st, dt);
                else
                {
                    r.Snake = false;
                    if (r.Order == RegimentOrder.Hold) r.Facing = Turn(r.Facing, r.TargetFacing, dt * 1.5f);
                }

                if ((r.FieldAge -= dt) <= 0f)
                {
                    r.FieldAge = 0.3f;
                    FitFiles(r, 0.3f);
                }
                if ((_formTimer[r.Id] -= dt) <= 0f && AnchorCell(r) != _formCell[r.Id])
                {
                    _formTimer[r.Id] = 0.4f;
                    _formCell[r.Id] = AnchorCell(r);
                    QueueField(r, r.Anchor, true); // built with the others, in parallel, at the end of this pass
                }
                if ((_reorderTimer[r.Id] -= dt) <= 0f)
                {
                    _reorderTimer[r.Id] = 0.5f;
                    ReorderSlots(r);
                }
                if ((_slotTimer[r.Id] -= dt) <= 0f)
                {
                    _slotTimer[r.Id] = 0.1f;
                    AssignSlots(r);
                }
                SettleStep(r, dt); // arrived: the men stay where they stand (WarSim.Settle)
            }
            FlushFields();
        }

        private void MarchAnchor(Regiment r, UnitStats st, float dt)
        {
            float2 goal = r.Target;
            float distGoal = math.distance(r.Anchor, goal);
            // route: on to the next point without stopping
            if (r.Waypoints.Count > 0 && distGoal < 1.5f)
            {
                r.Target = r.Waypoints[0];
                r.Waypoints.RemoveAt(0);
                SetFieldTo(r, r.Target);
                goal = r.Target;
                distGoal = math.distance(r.Anchor, goal);
            }
            if (distGoal < 0.6f)
            {
                r.Snake = false;
                r.Anchor = goal;
                // facing the other way: every man turns about where he stands (the rear rank becomes the
                // front) instead of the whole block swinging round its front like a door
                if (math.dot(r.Facing, r.TargetFacing) < -0.17f) FaceAbout(r, r.TargetFacing, false);
                else r.Facing = Turn(r.Facing, r.TargetFacing, dt * 1.5f);
                if (r.Order == RegimentOrder.Move || r.Order == RegimentOrder.Retreat)
                {
                    float a = math.dot(r.Facing, r.TargetFacing);
                    if (a > 0.995f)
                    {
                        var keep = r.TargetFacing;
                        int garrison = r.GarrisonOn;
                        if (garrison >= 0) { r.GarrisonOn = -1; }
                        HoldNow(r);
                        r.TargetFacing = keep;
                        if (garrison >= 0)
                        {
                            r.GarrisonOn = garrison;
                            Structures[garrison].Garrison = r.Id;
                            Climb(r, Structures[garrison]);
                        }
                    }
                }
                return;
            }
            // cohesion: the head waits for the front ranks (the men who stand first in the slot order). Not for
            // stragglers further back: they follow the trail, and a man stuck at a corner at the rear must not
            // hold the whole column to a crawl. Front ranks that cannot keep up (the way ahead blocked by
            // another regiment) stop the head too, instead of it running on alone and dragging the slots after it
            float lag = 0f;
            int n = 0, front = math.clamp(2 * math.max(1, r.FilesNow), 8, 40);
            foreach (int i in _slotOrder[r.Id])
            {
                if (Alive[i] == 0 || Free[i] == 1 || OnWall[i] == 1) continue;
                lag += math.distance(Pos[i], Slot[i]);
                if (++n >= front) break;
            }
            lag = n > 0 ? lag / n : 0f;
            float speed = st.Speed * (r.Order == RegimentOrder.Retreat ? 0.95f : 0.82f) * math.clamp(1.6f - lag / 2.5f, 0.08f, 1f);
            bool straight = ClearLine(r.Anchor, goal);
            float2 dir = straight ? math.normalizesafe(goal - r.Anchor) : Steer(r);
            if (math.lengthsq(dir) < 1e-6f) dir = math.normalizesafe(goal - r.Anchor);
            // in the open a regiment does not march into one of ours: it goes round a block standing in its way,
            // and keeps behind one going its way (two blocks on one patch of ground shove each other to pieces).
            // In the streets they filter through instead (MoveJob); after a while it pushes on regardless
            if (!r.Broken && r.BlockedFor < 8f)
            {
                var hwNow = HalfWidth(r);
                var b = FriendInWay(r, r.Anchor, dir, hwNow);
                if (b == null) r.BlockedFor = 0f;
                else
                {
                    r.BlockedFor += dt;
                    bool sameWay = b.Order != RegimentOrder.Hold && math.dot(b.Facing, dir) > 0.3f;
                    bool round = false;
                    if (!sameWay)
                    {
                        // round it: the smallest turn off the way that is clear of it
                        float a0 = math.atan2(dir.y, dir.x);
                        foreach (float off in new[] { 0.5f, -0.5f, 1.0f, -1.0f, 1.4f, -1.4f })
                        {
                            var d2 = new float2(math.cos(a0 + off), math.sin(a0 + off));
                            if (!Walkable(r.Anchor + d2 * 1.5f) || FriendInWay(r, r.Anchor, d2, hwNow) != null) continue;
                            dir = d2;
                            round = true;
                            break;
                        }
                    }
                    if (!round) speed = 0f;
                }
            }
            else if (r.Broken || (r.BlockedFor += dt) > 14f) r.BlockedFor = 0f; // pushing on for a while, then looks again
            // which way the ranks face while they go:
            //  - a goal ahead of the ordered front: advance in line, already facing the ordered way
            //  - the last stretch: turn to the ordered front while closing in (unless it is the opposite way:
            //    then turn about on the spot at the end)
            //  - open ground and the goal not far off the current front: keep the front and walk obliquely
            //  - otherwise (streets, behind, round corners): face the way and march as a column
            bool move = r.Order == RegimentOrder.Move && r.Waypoints.Count == 0 && straight;
            float hw = HalfWidth(r);
            float turnLeft = math.acos(math.clamp(math.dot(r.Facing, r.TargetFacing), -1f, 1f));
            // (how deep it will stand at the goal, in its ordered files: a column squeezed narrow in a street is
            // far deeper, and would start forming its line far too early)
            float depthAtGoal = math.ceil(math.max(1, r.Alive) / (float)math.max(1, math.min(r.Files, r.Alive))) * UnitStats.For(r.Type).Spacing;
            float hwGoal = math.max(1, math.min(r.Files, r.Alive)) * UnitStats.For(r.Type).Spacing * 0.5f;
            bool lastStretch = move && distGoal < depthAtGoal + 4f + turnLeft * hwGoal * 1.3f &&
                               math.dot(dir, r.TargetFacing) > -0.17f;
            float2 want;
            // a line keeps (or takes) its front while it walks only where the whole width has room to go that way:
            // in a street the anchor's way may be clear while the ends of the line run into the houses
            if (lastStretch) want = r.TargetFacing;
            else if (straight && r.Order == RegimentOrder.Move && r.Waypoints.Count == 0 && math.dot(dir, r.Facing) > 0.5f &&
                     BandClear(r.Anchor, goal, Right(r.Facing), hw)) want = r.Facing;
            else if (move && math.dot(dir, r.TargetFacing) > 0.45f && BandClear(r.Anchor, goal, Right(r.TargetFacing), hwGoal)) want = r.TargetFacing;
            else want = dir;
            if (math.dot(want, dir) < 0.9f) speed *= 0.8f; // a line advancing (or edging sideways) is slower than a column
            float step = math.min(speed * dt, distGoal);
            var next = r.Anchor + dir * step;
            if (Walkable(next)) r.Anchor = next;
            else
            {
                // a corner in the way after all: follow the road map round it
                var around = FieldDirection(r, r.Anchor);
                if (Walkable(r.Anchor + around * step)) r.Anchor += around * step;
            }
            // a wheel goes at marching pace: the outer end of the line walks no faster than the men do
            float rate = math.clamp(1.1f * st.Speed / math.max(hw, 0.5f), 0.5f, 2.5f);
            // a broad line turned right round faces about where it stands; a column (or a ram) just wheels
            // round its head, so a zig-zag lane does not make it jump back and forth
            if (r.FilesNow > 4 && !UnitStats.IsEngine(r.Type) && math.dot(r.Facing, want) < -0.5f) FaceAbout(r, want, true);
            else Wheel(r, want, dt * rate);
            // marching the way it goes (not advancing in line, not closing on its ordered front): the ranks follow
            // the head along the way it came, round corners, instead of the whole block swinging round
            bool snake = !lastStretch && math.dot(want, dir) > 0.9f && !UnitStats.IsEngine(r.Type);
            if (snake && !r.Snake) SeedTrail(r); // from the block as it stands
            r.Snake = snake;
            RecordTrail(r);
        }

        private static float2 Right(float2 facing) => new float2(facing.y, -facing.x);

        /// <summary>
        /// A block of ours (formed, not a column) that this regiment's front would walk into, a step on from `at`
        /// going `dir`; null if none, in a street (they filter through there), or if it is in one already (it is
        /// on its way out of it).
        /// </summary>
        private Regiment FriendInWay(Regiment r, float2 at, float2 dir, float hw)
        {
            int ax = math.clamp((int)math.floor(at.x), 0, W - 1), az = math.clamp((int)math.floor(at.y), 0, H - 1);
            if (_clear[az * W + ax] < StreetClear) return null;
            var right = Right(dir);
            foreach (var b in Regiments)
            {
                if (b == r || b.Team != r.Team || b.Alive == 0 || b.Broken || b.Climbed || b.Snake || b.Routing ||
                    UnitStats.IsEngine(b.Type)) continue;
                float bhw = HalfWidth(b) + 0.6f, bdepth = HalfDepth(b) * 2f + 0.6f;
                float reach = bhw + bdepth + hw + 3f;
                if (math.distancesq(b.Anchor, at) > reach * reach) continue;
                if (InBlock(b, at, bhw, bdepth)) continue; // already among them: let it get out
                for (int k = -2; k <= 2; k++)
                    if (InBlock(b, at + dir * 1.2f + right * (hw * k * 0.5f), bhw, bdepth)) return b;
            }
            return null;
        }

        private static bool InBlock(Regiment b, float2 p, float halfWidth, float depth)
        {
            var d = p - b.Anchor;
            float across = math.dot(d, Right(b.Facing)), behind = -math.dot(d, b.Facing);
            return math.abs(across) < halfWidth && behind > -0.6f && behind < depth;
        }

        /// <summary>Open ground from a towards b (the first 30 cells) at both ends of a line `half` wide across.</summary>
        private bool BandClear(float2 a, float2 b, float2 across, float half)
        {
            var d = b - a;
            float len = math.length(d);
            if (len > 30f) b = a + d / len * 30f;
            var o = across * math.max(0f, half - 0.3f);
            return ClearLine(a + o, b + o) && ClearLine(a - o, b - o);
        }

        /// <summary>Spacing of the points of a regiment's trail (cells).</summary>
        private const float TrailStep = 0.3f;

        /// <summary>The trail as the block stands now: straight back from the anchor, as deep as the regiment.</summary>
        private void SeedTrail(Regiment r)
        {
            r.Trail.Clear();
            float depth = HalfDepth(r) * 2f + 2f;
            for (float d = 0f; d <= depth; d += TrailStep) r.Trail.Add(r.Anchor - r.Facing * d);
        }

        /// <summary>Adds the anchor's new place to the front of the trail; drops what is behind the last rank.</summary>
        private void RecordTrail(Regiment r)
        {
            if (r.Trail.Count == 0 || math.distance(r.Trail[0], r.Anchor) > 3f) { SeedTrail(r); return; }
            float moved = math.distance(r.Trail[0], r.Anchor);
            if (moved < TrailStep) return;
            r.Trail.Insert(0, r.Anchor);
            // as long as the regiment would be two abreast: the column may narrow further on
            float keep = math.max(1, r.Alive) * 0.5f * UnitStats.For(r.Type).Spacing + 4f, len = 0f;
            for (int k = 1; k < r.Trail.Count; k++)
            {
                len += math.distance(r.Trail[k - 1], r.Trail[k]);
                if (len > keep)
                {
                    if (k + 1 < r.Trail.Count) r.Trail.RemoveRange(k + 1, r.Trail.Count - (k + 1));
                    break;
                }
            }
        }

        /// <summary>Half the depth of the formation (ranks behind the front), in cells.</summary>
        private float HalfDepth(Regiment r)
        {
            int files = math.max(1, math.min(r.FilesNow, math.max(1, r.Alive)));
            int ranks = (r.Alive + files - 1) / files;
            return ranks * UnitStats.For(r.Type).Spacing * 0.5f;
        }

        /// <summary>Half the width of the front, in cells.</summary>
        private float HalfWidth(Regiment r) => math.max(1, math.min(r.FilesNow, r.Alive)) * UnitStats.For(r.Type).Spacing * 0.5f;

        /// <summary>
        /// Turns the formation towards `to` round its middle, not its front: a broad line wheels about its
        /// centre (no one walks backwards much), a long column about a point near its head (the head leads).
        /// </summary>
        private void Wheel(Regiment r, float2 to, float maxAngle)
        {
            var nf = Turn(r.Facing, to, maxAngle);
            float pivot = math.min(HalfDepth(r), HalfWidth(r));
            var center = r.Anchor - r.Facing * pivot;
            var na = center + nf * pivot;
            // only over open ground: a wheel must not carry the front through a house or over the town wall
            if (Walkable(na) && Walkable(center) && ClearLine(r.Anchor, na)) r.Anchor = na;
            r.Facing = nf;
        }

        /// <summary>
        /// About turn: the men turn where they stand and the rear rank becomes the front. Marching, the block
        /// stays where it is (the anchor jumps to the new front); arriving, the front stays on the ordered spot.
        /// </summary>
        private void FaceAbout(Regiment r, float2 to, bool keepBlock)
        {
            to = math.normalizesafe(to, -r.Facing);
            if (keepBlock)
            {
                float hd = HalfDepth(r);
                var na = r.Anchor - r.Facing * hd + to * hd;
                // the rear rank's place, if it is in the open behind the front (not past a corner, nor on the far
                // side of the wall the regiment stands against: then the front stays where it is)
                if (Walkable(na) && ClearLine(r.Anchor, na)) r.Anchor = na;
            }
            r.Facing = to;
            SeedTrail(r);
            ReorderSlots(r);
            _slotTimer[r.Id] = 0f;
        }

        /// <summary>
        /// Open ground all the way from a to b, a body's width wide (fine steps, so the line cannot slip past the
        /// corner of a building between two samples).
        /// </summary>
        private bool ClearLine(float2 a, float2 b)
        {
            float len = math.distance(a, b);
            var d = (b - a) / math.max(len, 1e-4f);
            var side = new float2(d.y, -d.x) * 0.2f;
            for (float t = 0f; t < len; t += 0.15f)
            {
                var p = a + d * t;
                if (!Walkable(p) || !Walkable(p + side) || !Walkable(p - side)) return false;
            }
            return Walkable(b);
        }

        private static float2 Turn(float2 from, float2 to, float maxAngle)
        {
            to = math.normalizesafe(to, from);
            float a0 = math.atan2(from.y, from.x), a1 = math.atan2(to.y, to.x);
            float d = a1 - a0;
            while (d > math.PI) d -= 2f * math.PI;
            while (d < -math.PI) d += 2f * math.PI;
            float a = a0 + math.clamp(d, -maxAngle, maxAngle);
            return new float2(math.cos(a), math.sin(a));
        }

        /// <summary>
        /// Soldiers per rank that fit the street at the anchor (scan sideways for buildings). When the ranks would
        /// not fit behind the front (a line facing across a narrow street), the line grows longer instead of
        /// deeper, so nobody is left without a place.
        /// </summary>
        private void FitFiles(Regiment r, float dt = 0f)
        {
            var st = UnitStats.For(r.Type);
            var right = new float2(r.Facing.y, -r.Facing.x);
            if (!r.Snake && r.Alive > 0)
            {
                // standing: its own block if that fits here, else a narrower, deeper one (3/4, 1/2 as wide);
                // not reshaped by one reading of the street
                var taken = _taken;
                _taken = null;
                for (int t = 0; t < 3; t++)
                {
                    int files = math.clamp(t == 0 ? r.Files : t == 1 ? r.Files * 3 / 4 : r.Files / 2, 2, r.Alive);
                    int ranks = (r.Alive + files - 1) / files;
                    if (BlockFits(r.Anchor, r.Facing, files, ranks, st.Spacing, r.Alive, true) < 0.98f) continue;
                    _taken = taken;
                    r.WiderFor = 0f;
                    r.FilesNow = files;
                    return;
                }
                _taken = taken;
            }
            float depthFree = 0f;
            for (float d = 0.5f; d <= 24f; d += 0.5f)
            {
                if (!Walkable(r.Anchor - r.Facing * d)) break;
                depthFree = d;
            }
            // rank k stands k * spacing + 0.25 behind the front (see AssignSlots)
            int maxRanks = math.max(1, (int)math.floor((depthFree - 0.25f) / st.Spacing) + 1);
            // marching in column the files are what fits the street across the way (the line-grows-longer rule is
            // for a line standing across a narrow street, not for a column walking down it)
            int want = r.Snake ? r.Files : math.max(r.Files, (math.max(1, r.Alive) + maxRanks - 1) / maxRanks);
            float half = want * st.Spacing * 0.5f;
            int fit = FitAcross(r.Anchor, right, half, st.Spacing);
            if (!r.Snake || r.Trail.Count < 4)
            {
                r.WiderFor = 0f;
                r.FilesNow = math.clamp(fit, 2, want);
                // a standing block that fits nowhere here still keeps a third of its width: a few men off their
                // places beats a line three deep and eighty long (Yavuz: long thin lines at the start)
                if (!r.Snake) r.FilesNow = math.min(want, math.max(r.FilesNow, math.max(2, r.Files / 3)));
                return;
            }
            // a column: the street is measured across the way the head came, at the head and a little behind it.
            // One reading at a corner (the head turning, a house's edge) is not the street: it narrows only where
            // all of them say so, and widens only once the street has stayed wider for a while, in one step, so
            // the ranks are not reshuffled at every doorway and crossing (every change of files moves every man)
            int narrowest = fit, widest = fit;
            for (int k = 1; k <= 2; k++)
            {
                int at = math.min(r.Trail.Count - 2, k * 5); // TrailStep 0.3: 1.5 and 3 cells back
                var fwd = math.normalizesafe(r.Trail[math.max(0, at - 3)] - r.Trail[at + 1], r.Facing);
                int f = FitAcross(r.Trail[at], new float2(fwd.y, -fwd.x), half, st.Spacing);
                narrowest = math.min(narrowest, f);
                widest = math.max(widest, f);
            }
            int now = math.min(r.FilesNow, want);
            if (widest < now) { r.FilesNow = math.clamp(widest, 2, want); r.WiderFor = 0f; return; }
            if (narrowest > now)
            {
                r.WiderFor += dt;
                if (r.WiderFor >= 1.5f) { r.FilesNow = math.clamp(narrowest, 2, want); r.WiderFor = 0f; }
                return;
            }
            r.WiderFor = 0f;
            r.FilesNow = math.max(2, now);
        }

        /// <summary>Soldiers abreast that fit across the street at p (open ground to either side, up to `half`).</summary>
        private int FitAcross(float2 p, float2 right, float half, float spacing)
        {
            float left = 0f, rightFree = 0f;
            for (float d = 0.5f; d <= half; d += 0.5f)
            {
                if (!Walkable(p - right * d)) break;
                left = d;
            }
            for (float d = 0.5f; d <= half; d += 0.5f)
            {
                if (!Walkable(p + right * d)) break;
                rightFree = d;
            }
            return (int)math.floor((left + rightFree + 0.5f) / spacing);
        }

        /// <summary>Slots in ranks behind the anchor; living soldiers fill them in order (the front stays full).</summary>
        private void AssignSlots(Regiment r)
        {
            var st = UnitStats.For(r.Type);
            var anchor = r.Anchor;
            var facing = r.Facing;
            int files = math.max(1, math.min(r.FilesNow, math.max(1, r.Alive)));
            bool snake = r.Snake && r.Trail.Count > 1;
            // the men left below a regiment on the wall (no room up there, or waiting their turn): on the open
            // ground nearest the foot of its flight, ready to go up when a place frees (WarSim.Stairs)
            bool below = r.Climbed && r.Stair >= 0 && r.Stair < Stairs.Count;
            var right = new float2(facing.y, -facing.x);
            int k = 0;
            // walking the trail: the segment the current rank stands on, and the length up to its start
            int seg = 0;
            float segStart = 0f;
            foreach (int i in _slotOrder[r.Id])
            {
                if (Alive[i] == 0 || OnWall[i] == 1 || OnFlight(i) || ToOtherFlight(i)) continue;
                if (Settled(r, i)) { k++; continue; } // settled: he keeps the place he stands in (WarSim.Settle)
                int rank = k / files, file = k % files;
                int inRank = math.min(files, r.Alive - rank * files);
                float x = (file - (inRank - 1) * 0.5f) * st.Spacing;
                float2 s;
                if (below)
                {
                    Slot[i] = ReserveSpot(r.Stair, k);
                    k++;
                    continue;
                }
                if (snake)
                {
                    // the rank stands across the way the head came, this far back along it
                    float back = rank * st.Spacing + 0.25f;
                    while (seg < r.Trail.Count - 2 && segStart + math.distance(r.Trail[seg], r.Trail[seg + 1]) < back)
                    {
                        segStart += math.distance(r.Trail[seg], r.Trail[seg + 1]);
                        seg++;
                    }
                    var a0 = r.Trail[seg];
                    var a1 = r.Trail[seg + 1];
                    float segLen = math.max(math.distance(a0, a1), 1e-4f);
                    var fwd = (a0 - a1) / segLen; // towards the head
                    var at = a0 - fwd * (back - segStart); // past the trail's end: straight on back
                    var side = new float2(fwd.y, -fwd.x);
                    s = at + side * x;
                }
                else s = anchor + right * x - facing * (rank * st.Spacing + 0.25f);
                if (!Walkable(s))
                {
                    // pull the slot towards the anchor line until it is on open ground
                    for (int t = 1; t <= 6 && !Walkable(s); t++) s = math.lerp(s, anchor - facing * (rank * st.Spacing + 0.4f), t / 6f);
                    if (!Walkable(s)) s = SnapWalkable(s);
                }
                // a slot the regiment cannot walk to (a closed courtyard behind a facade) goes back to the column
                if (!Reachable(r, s)) s = SnapReachable(r, anchor - facing * (rank * st.Spacing + 0.25f));
                Slot[i] = s;
                k++;
            }
        }

        /// <summary>Steps along open ground from the regiment's anchor to p (int.MaxValue = no way).</summary>
        public int PathSteps(Regiment r, float2 p)
        {
            int x = (int)math.floor(p.x), z = (int)math.floor(p.y);
            if (x < 0 || z < 0 || x >= W || z >= H) return int.MaxValue;
            return _form[r.Id * W * H + z * W + x];
        }

        private bool Reachable(Regiment r, float2 p)
        {
            int x = (int)math.floor(p.x), z = (int)math.floor(p.y);
            if (x < 0 || z < 0 || x >= W || z >= H) return false;
            return _form[r.Id * W * H + z * W + x] != int.MaxValue;
        }

        private int AnchorCell(Regiment r)
        {
            int x = math.clamp((int)math.floor(r.Anchor.x), 0, W - 1), z = math.clamp((int)math.floor(r.Anchor.y), 0, H - 1);
            return z * W + x;
        }

        /// <summary>Cells to the nearest house or wall below which a place counts as a street.</summary>
        private const int StreetClear = 6;

        /// <summary>Cells to the nearest closed cell (houses, walls; the map edge does not count), capped at 255.</summary>
        private void BuildClearance()
        {
            var q = new Queue<int>();
            for (int i = 0; i < W * H; i++)
            {
                if (_walkManaged[i]) _clear[i] = 255;
                else { _clear[i] = 0; q.Enqueue(i); }
            }
            while (q.Count > 0)
            {
                int c = q.Dequeue();
                int x = c % W, z = c / W, d = _clear[c] + 1;
                if (d > 254) continue;
                if (x > 0 && _clear[c - 1] > d) { _clear[c - 1] = (byte)d; q.Enqueue(c - 1); }
                if (x < W - 1 && _clear[c + 1] > d) { _clear[c + 1] = (byte)d; q.Enqueue(c + 1); }
                if (z > 0 && _clear[c - W] > d) { _clear[c - W] = (byte)d; q.Enqueue(c - W); }
                if (z < H - 1 && _clear[c + W] > d) { _clear[c + W] = (byte)d; q.Enqueue(c + W); }
            }
        }

        /// <summary>Distance to the anchor over open ground: stragglers follow it back to the column.</summary>
        private void BuildFormField(Regiment r)
        {
            var a = SnapWalkable(r.Anchor);
            int ax = math.clamp((int)math.floor(a.x), 0, W - 1), az = math.clamp((int)math.floor(a.y), 0, H - 1);
            _formCell[r.Id] = AnchorCell(r);
            int off = r.Id * W * H;
            _fieldReq.RemoveAll(q => q.form && q.offset == off); // built now: a request waiting from earlier is stale
            new FieldJob { Walk = _walk, Out = _form, Queue = _queue, Offset = r.Id * W * H, Start = az * W + ax, W = W, H = H }.Run();
        }

        /// <summary>
        /// Who stands where: the men nearest the front take the front ranks, the ones behind the rear ranks,
        /// left to right within a rank. Re-sorted twice a second, so a man who fell behind does not have to
        /// push through the whole formation to reach a slot in the front.
        /// </summary>
        private float[] _sortKeys;

        private void ReorderSlots(Regiment r)
        {
            // a column following its head keeps who walks where: sorting by depth along the front would muddle
            // the ranks round a corner
            if (r.Snake) return;
            if (_regSettled != null && _regSettled[r.Id]) return; // settled: everyone keeps his place (WarSim.Settle)
            var order = _slotOrder[r.Id];
            var right = new float2(r.Facing.y, -r.Facing.x);
            int files = math.max(1, math.min(r.FilesNow, math.max(1, r.Alive)));
            // depth behind the front (the living first), then across: keys worked out once, then sorted with them
            if (_sortKeys == null || _sortKeys.Length < order.Length) _sortKeys = new float[order.Length * 2];
            for (int k = 0; k < order.Length; k++)
            {
                int i = order[k];
                _sortKeys[k] = Alive[i] == 1 ? math.dot(r.Anchor - Pos[i], r.Facing) : 1e9f; // the dead at the back
            }
            System.Array.Sort(_sortKeys, order, 0, order.Length);
            for (int start = 0; start < order.Length; start += files)
            {
                int len = math.min(files, order.Length - start);
                for (int k = start; k < start + len; k++) _sortKeys[k] = math.dot(Pos[order[k]] - r.Anchor, right);
                System.Array.Sort(_sortKeys, order, start, len);
            }
        }

        private float2 SnapReachable(Regiment r, float2 p)
        {
            if (Reachable(r, p)) return p;
            for (int rad = 1; rad < 5; rad++)
                for (int dz = -rad; dz <= rad; dz++)
                for (int dx = -rad; dx <= rad; dx++)
                {
                    if (math.abs(dx) != rad && math.abs(dz) != rad) continue;
                    var q = new float2(math.floor(p.x) + dx + 0.5f, math.floor(p.y) + dz + 0.5f);
                    if (Reachable(r, q)) return q;
                }
            return r.Anchor;
        }

        private readonly Queue<int> _bfs = new Queue<int>();

        private void SetFieldTo(Regiment r, float2 target)
        {
            var t = SnapWalkable(target);
            int tx = math.clamp((int)math.floor(t.x), 0, W - 1), tz = math.clamp((int)math.floor(t.y), 0, H - 1);
            int off = r.Id * W * H;
            _fieldReq.RemoveAll(q => !q.form && q.offset == off); // built now: a request waiting from earlier is stale
            new FieldJob { Walk = _walk, Out = _fields, Queue = _queue, Offset = r.Id * W * H, Start = tz * W + tx, W = W, H = H }.Run();
        }

        /// <summary>
        /// The way the head goes along the road map, smoothed: down the field a few cells ahead, then straight at the
        /// farthest of those cells it can see. Cell by cell the field zig-zags (a staircase on a slant); a column
        /// following that would wag its whole length at every step.
        /// </summary>
        private float2 Steer(Regiment r)
        {
            const int Ahead = 10;
            var p = r.Anchor;
            int baseIdx = r.Id * W * H;
            int n = 0;
            int x = (int)math.floor(p.x), z = (int)math.floor(p.y);
            for (int k = 0; k < Ahead; k++)
            {
                if (!FieldNext(r, x, z, out x, out z)) break; // the next cell down the field
                _steer[n++] = new float2(x + 0.5f, z + 0.5f);
                if (_fields[baseIdx + z * W + x] == 0) break; // the goal
            }
            for (int k = n - 1; k >= 1; k--)
                if (ClearLine(r.Anchor, _steer[k])) return math.normalizesafe(_steer[k] - r.Anchor);
            return FieldDirection(r, r.Anchor);
        }

        private readonly float2[] _steer = new float2[10];

        /// <summary>The neighbour of cell (x, z) lowest on the regiment's field (false: none lower).</summary>
        private bool FieldNext(Regiment r, int x, int z, out int bx, out int bz)
        {
            bx = -1;
            bz = -1;
            if (x < 0 || z < 0 || x >= W || z >= H) return false;
            int baseIdx = r.Id * W * H;
            int best = _fields[baseIdx + z * W + x];
            for (int dz = -1; dz <= 1; dz++)
            for (int dx = -1; dx <= 1; dx++)
            {
                if (dx == 0 && dz == 0) continue;
                int nx = x + dx, nz = z + dz;
                if (nx < 0 || nz < 0 || nx >= W || nz >= H) continue;
                if (dx != 0 && dz != 0 && (_walk[z * W + nx] == 0 || _walk[nz * W + x] == 0)) continue;
                int v = _fields[baseIdx + nz * W + nx];
                if (v < best) { best = v; bx = nx; bz = nz; }
            }
            return bx >= 0;
        }

        private float2 FieldDirection(Regiment r, float2 p)
        {
            int x = (int)math.floor(p.x), z = (int)math.floor(p.y);
            if (x < 0 || z < 0 || x >= W || z >= H) return 0f;
            int baseIdx = r.Id * W * H;
            int best = _fields[baseIdx + z * W + x], bx = -1, bz = -1;
            for (int dz = -1; dz <= 1; dz++)
            for (int dx = -1; dx <= 1; dx++)
            {
                if (dx == 0 && dz == 0) continue;
                int nx = x + dx, nz = z + dz;
                if (nx < 0 || nz < 0 || nx >= W || nz >= H) continue;
                if (dx != 0 && dz != 0 && (_walk[z * W + nx] == 0 || _walk[nz * W + x] == 0)) continue;
                int v = _fields[baseIdx + nz * W + nx];
                if (v < best) { best = v; bx = nx; bz = nz; }
            }
            if (bx < 0) return 0f;
            return math.normalizesafe(new float2(bx + 0.5f, bz + 0.5f) - p);
        }

        // ============================================================ archers

        private void Shoot(float dt)
        {
            foreach (var r in Regiments)
            {
                if (r.Type != UnitType.Archer || r.Alive == 0 || r.Order == RegimentOrder.Move || r.Order == RegimentOrder.Retreat) continue;
                var st = UnitStats.For(r.Type);
                float range = st.Range + (r.Climbed ? 8f : 0f); // from the wall walk they see and shoot further
                // the chosen target while it is in range, else whoever is nearest
                var e = r.ShootTarget >= 0 && r.ShootTarget < Regiments.Count ? Regiments[r.ShootTarget] : null;
                if (e == null || e.Alive == 0 || e.Team == r.Team || Hidden(r.Team, e) || math.distance(r.Centroid, e.Centroid) > range + 2f) e = NearestEnemy(r);
                if (e == null) continue;
                float dist = math.distance(r.Centroid, e.Centroid);
                if (dist > range + 4f) continue;
                foreach (int i in r.Members)
                {
                    if (Alive[i] == 0 || Free[i] == 1) continue;
                    ShootCd[i] -= dt;
                    if (ShootCd[i] > 0f) continue;
                    ShootCd[i] = st.ShootCooldown * _rng.NextFloat(0.85f, 1.2f);
                    // aim at a random living member of the target regiment
                    int tgt = -1;
                    for (int tries = 0; tries < 6 && tgt < 0; tries++)
                    {
                        int m = e.Members[_rng.NextInt(e.Members.Length)];
                        if (Alive[m] == 1) tgt = m;
                    }
                    if (tgt < 0) continue;
                    float d = math.distance(Pos[i], Pos[tgt]);
                    if (d > range) continue;
                    float spread = (0.5f + d * 0.05f) * (TraitsOf[i].HasFlag(Trait.Keen) ? 0.8f : 1f);
                    var land = Pos[tgt] + Vel[tgt] * (0.5f + d / 18f) + _rng.NextFloat2Direction() * _rng.NextFloat(0f, spread);
                    Arrows.Add(new Arrow { From = Pos[i], To = land, T = 0f, Duration = 0.5f + d / 18f, Team = (byte)r.Team, Damage = st.ArrowDamage * Might(r) * VolleyDamage(r, e), Shooter = i });
                }
            }
        }

        private void UpdateArrows(float dt)
        {
            for (int a = Arrows.Count - 1; a >= 0; a--)
            {
                var ar = Arrows[a];
                ar.T += dt;
                if (ar.T < ar.Duration)
                {
                    Arrows[a] = ar;
                    continue;
                }
                Arrows.RemoveAt(a);
                // whoever stands where it lands (friend or foe)
                int cx = (int)math.floor(ar.To.x), cz = (int)math.floor(ar.To.y);
                if (cx < 0 || cz < 0 || cx >= W || cz >= H) continue;
                int best = -1;
                float bd = 0.3f * 0.3f;
                for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int x = cx + dx, z = cz + dz;
                    if (x < 0 || z < 0 || x >= W || z >= H) continue;
                    for (int j = _head[z * W + x]; j >= 0; j = _next[j])
                    {
                        float d = math.distancesq(Pos[j], ar.To);
                        if (d < bd) { bd = d; best = j; }
                    }
                }
                if (best < 0 || Alive[best] == 0) continue;
                var st = UnitStats.For((UnitType)Type[best]);
                float dmg = ar.Damage;
                var dir = math.normalizesafe(ar.From - Pos[best]);
                if (Free[best] == 0 && math.dot(Regiments[Reg[best]].Facing, dir) > 0.3f) dmg *= 1f - st.FrontBlock;
                if (OnWall[best] == 1) dmg *= 0.4f; // behind the merlons
                if (Type[best] == (byte)UnitType.Ram) dmg *= UnitStats.RamRoofArrows; // under the ram's roof
                if (Type[best] == (byte)UnitType.SiegeTower) dmg *= UnitStats.TowerWallsArrows; // inside the tower
                Hp[best] -= dmg;
                if (Hp[best] <= 0f)
                {
                    Alive[best] = 0;
                    if (Team[best] != ar.Team) CreditKill(ar.Shooter);
                    Corpses.Add((Pos[best], Team[best]));
                    Losses[Team[best]]++;
                }
            }
        }

        // ============================================================ AI

        private int _aiTurn;

        private void RunAi()
        {
            for (int team = 0; team < 2; team++) RunAiFor(team);
        }

        private void RunAiFor(int team)
        {
            if (!AiTeam[team]) return;
            if (DefensePlans[team] == null && Time < AttackHold) return; // the attackers wait: the town gets ready
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            BeginCommands(team); // it orders at a man's pace (WarSim.Command)
            _aiThinking = true;
            if (DefensePlans[team] != null) { RunDefenseAi(team); OilAi(team); }
            else RunAiTeam(team);
            _aiThinking = false;
            float ms = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000f / System.Diagnostics.Stopwatch.Frequency;
            AiMs[team] = ms;
            AiMsMax[team] = math.max(AiMsMax[team], ms);
        }

        /// <summary>The last and the longest thinking round of each side's AI (ms; for finding stutters, not part of the battle).</summary>
        public readonly float[] AiMs = new float[2], AiMsMax = new float[2];

        /// <summary>
        /// A siege as one plan: the ram goes for the nearest gate; the foot and horse wait on the road to it out
        /// of bow shot from the walls and storm in when it breaks (with no ram they hack at the gate themselves);
        /// the archers shoot at whoever guards that gate. Anyone they can walk to is fought at once.
        /// </summary>
        private void RunAiTeam(int team)
        {
            if (WithdrawIfBeaten(team)) return; // the assault has failed: marching off
            // one gate is the point of attack until it falls; then that breach is the way in
            var focus = _aiFocus[team];
            if (focus == null) focus = _aiFocus[team] = TargetGate(team);
            if (focus != null && Passable(focus) && !AnyEnemyReachable(team))
            {
                // through the gate, and still walls in the way (the yard of a double gate): on to the next gate
                focus = _aiFocus[team] = TargetGate(team);
            }
            var gate = focus != null && !Passable(focus) ? focus : null;
            bool breached = focus != null && Passable(focus);
            StepSiegePlan(team, focus, focus != null && focus.Broken); // bombard, towers, ram, storm (WarSim.SiegePlan); (a gate opened for a sally is not a way in)
            StepFeint(team, gate); // some battles a part of the army makes as if to attack elsewhere (WarSim.Feint)
            var phase = Phase(team);
            bool storm = phase == SiegePhase.Storm;

            Regiment ram = null;
            foreach (var r in Regiments)
                if (r.Team == team && r.Type == UnitType.Ram && r.Alive > 0) { ram = r; break; }
            if (ram != null && gate != null && phase >= SiegePhase.Ram && ram.RamGate != gate.Id && CmdCan(ram, gate.Center))
            {
                if (OrderRam(ram, gate)) CmdUse(ram, gate.Center);
                else ram = null;
            }
            bool rammed = ram != null && ram.RamGate >= 0;
            bool hold = phase < SiegePhase.Ram; // the foot wait out of bow shot until the ram goes in
            SiegeAi(team, gate);
            int archersAlive = 0;
            foreach (var r in Regiments) if (r.Team == team && r.Type == UnitType.Archer) archersAlive += r.Alive;

            int waiting = 0;
            foreach (var r in Regiments)
            {
                if (r.Team != team || r.Alive == 0 || UnitStats.IsEngine(r.Type) || r.Routing || r.Guard) continue;
                var st = UnitStats.For(r.Type);
                if (GuardEngines(team, r, gate)) continue; // the catapults' guard (WarSim.SiegePlan)
                if (FeintTask(team, r)) continue; // the feint (WarSim.Feint)
                if (r.Type != UnitType.Archer && phase >= SiegePhase.Towers && AiWallTask(team, r)) continue; // the tower's boarders, the wall clearer
                if (r.Type != UnitType.Archer && AiBreakBarricade(r)) continue; // a barricade in the way: round it or through it
                if (r.Type == UnitType.Archer)
                {
                    // at a gate: shoot the men on its walls only with odds of 2.5 to 1 (they stand behind merlons
                    // and shoot further), else enemies on our side of the wall; nothing worth it: wait out of
                    // bow shot. Once in (or in the open field): the nearest enemy.
                    Regiment e;
                    if (gate != null)
                    {
                        // (shooting blind over the wall at men behind it is not worth walking under its archers)
                        // while the catapults batter: they go up and trade arrows with the walls (pulling back
                        // once a third of them are down), with the men on the stretch being battered (not in
                        // front of the gate, 2026-12-07: they stood in the way of every sally); later, only with the odds
                        bool skirmish = phase == SiegePhase.Bombard && r.Alive > r.Initial * 0.65f;
                        Regiment wallMen = null;
                        if (skirmish && BatterPoint(team, gate, r, out var battered)) wallMen = EnemyNear(team, battered, 25f, true);
                        wallMen ??= EnemyNear(team, gate.Center, 45f, true);
                        e = wallMen != null && (skirmish || archersAlive >= 2.5f * wallMen.Alive) ? wallMen : null;
                        e ??= NearestReachableEnemy(r);
                        if (e != null && !storm && math.distance(e.Centroid, r.Centroid) > ReactNear + st.Range && !e.Climbed) e = null;
                        if (e == null)
                        {
                            r.ShootTarget = -1;
                            WaitForTheBreach(r, gate, team, ref waiting);
                            continue;
                        }
                    }
                    else
                    {
                        // in the open (or through the breach): men on the walls only with the odds, else those below
                        e = NearestEnemy(r);
                        if (e != null && e.Climbed && archersAlive < 2.5f * e.Alive) e = NearestGroundEnemy(r);
                    }
                    if (e == null) continue;
                    r.ShootTarget = e.Id;
                    float range = st.Range + (r.Climbed ? 8f : 0f);
                    float d = math.distance(r.Centroid, e.Centroid);
                    var toward = math.normalizesafe(e.Centroid - r.Centroid, r.Facing);
                    if (r.Climbed || d <= range * 0.9f)
                    {
                        if (r.Order == RegimentOrder.Hold) r.TargetFacing = toward;
                        continue;
                    }
                    if (!SpotAround(r, e.Centroid, range * 0.55f, range * 0.85f, out var spot)) continue;
                    bool going = r.Order == RegimentOrder.Move && math.distance(r.Destination, spot) < 8f;
                    if (!going && Cmd(r, spot)) OrderMove(r, spot, math.normalizesafe(e.Centroid - spot, toward));
                    continue;
                }
                // an enemy we can walk to: fight it
                var reach = NearestReachableEnemy(r);
                if (reach != null && !storm && math.distance(reach.Centroid, r.Centroid) > ReactNear) reach = null; // (a sally far off: the guard's)
                if (reach != null)
                {
                    if ((r.Order != RegimentOrder.Charge || r.ChargeTarget != reach.Id) && CmdOn(r, reach.Id)) OrderCharge(r, reach.Id);
                    continue;
                }
                if (gate != null)
                {
                    if (rammed || hold) WaitForTheBreach(r, gate, team, ref waiting);
                    else
                    {
                        // no ram: hack at the door
                        var access = AccessPoint(r, gate);
                        bool going = (r.Order == RegimentOrder.Move || r.Order == RegimentOrder.Hold) && math.distance(r.Destination, access) < 3f;
                        if (!going && Cmd(r, access)) OrderMove(r, access, math.normalizesafe(gate.Center - access, r.Facing), -1, true);
                    }
                    continue;
                }
                if (breached) continue; // everyone left is out of reach for now; the next round looks again
                if (r.Order == RegimentOrder.Charge) continue;
                var target = r.Type == UnitType.Cavalry ? NearestEnemy(r, UnitType.Archer) ?? NearestEnemy(r) : NearestEnemy(r);
                if (target != null && CmdOn(r, target.Id)) OrderCharge(r, target.Id);
            }
        }

        private readonly Structure[] _aiFocus = new Structure[2];

        /// <summary>Can any of this side's foot or horse walk to an enemy now?</summary>
        private bool AnyEnemyReachable(int team)
        {
            foreach (var r in Regiments)
            {
                if (r.Team != team || r.Alive == 0 || r.Type == UnitType.Archer || UnitStats.IsEngine(r.Type)) continue;
                if (NearestReachableEnemy(r) != null) return true;
            }
            return false;
        }

        /// <summary>The nearest enemy regiment that is not up on a wall.</summary>
        private Regiment NearestGroundEnemy(Regiment r)
        {
            Regiment best = null;
            float bd = float.MaxValue;
            foreach (var e in Regiments)
            {
                if (e.Team == r.Team || e.Alive == 0 || e.Climbed || Hidden(r.Team, e)) continue;
                float d = math.distancesq(e.Centroid, r.Centroid);
                if (d < bd) { bd = d; best = e; }
            }
            return best;
        }

        /// <summary>Stand on the road to the gate out of bow shot from every wall, one behind the other.</summary>
        private void WaitForTheBreach(Regiment r, Structure gate, int team, ref int waiting)
        {
            var access = AccessPoint(r, gate);
            float rad = 34f + 6f * waiting++;
            // before the ram goes the army waits behind its engines, not between them and the gate (a sally at
            // the catapults should get to them past their guard, not ride into the whole army: 2026-12-07)
            if (Phase(team) < SiegePhase.Ram && CatapultsAt(team, out var behind))
                rad = math.max(rad, math.distance(behind, access) + 8f + 6f * (waiting - 1));
            if (!SpotAround(r, access, rad, rad + 12f, out var wait, team) &&
                !SpotAround(r, access, rad, rad + 50f, out wait, team)) return;
            // not round the catapults (WarSim.SiegePlan): a sally at them should meet their guard, not the army
            if (Phase(team) != SiegePhase.Storm && CatapultsAt(team, out var engines) && math.distance(wait, engines) < EngineRoom)
            {
                var side = math.normalizesafe(new float2(-(engines - access).y, (engines - access).x), new float2(1f, 0f));
                if (math.dot(wait - engines, side) < 0f) side = -side;
                var moved = SnapWalkable(engines + side * (EngineRoom + 4f) + math.normalizesafe(access - engines) * 6f);
                if (SpotAround(r, moved, 0f, 14f, out var w2, team) && math.distance(w2, engines) >= EngineRoom - 2f) wait = w2;
            }
            bool there = (r.Order == RegimentOrder.Move || r.Order == RegimentOrder.Hold) && math.distance(r.Destination, wait) < 10f;
            if (!there && Cmd(r, wait, true)) OrderMove(r, wait, math.normalizesafe(access - wait, r.Facing));
        }

        /// <summary>The enemy regiment nearest to a point, if within maxDist (only those up on the walls if onWall).</summary>
        private Regiment EnemyNear(int team, float2 at, float maxDist, bool onWall = false)
        {
            Regiment best = null;
            float bd = maxDist * maxDist;
            foreach (var e in Regiments)
            {
                if (e.Team == team || e.Alive == 0 || (onWall && !e.Climbed) || Hidden(team, e)) continue;
                float d = math.distancesq(e.Centroid, at);
                if (d < bd) { bd = d; best = e; }
            }
            return best;
        }

        /// <summary>
        /// Open ground rMin..rMax from `at` that this regiment can walk to (its own distance field), the nearest
        /// by road. False if there is none.
        /// </summary>
        private bool SpotAround(Regiment r, float2 at, float rMin, float rMax, out float2 spot, int outOfShotOf = -1)
        {
            spot = r.Anchor;
            int best = int.MaxValue;
            var wallDist = outOfShotOf >= 0 ? EnemyWallDistance(outOfShotOf) : null;
            for (int ring = 0; ring < 4; ring++)
            {
                float rad = math.lerp(rMin, rMax, ring / 3f);
                for (int k = 0; k < 36; k++)
                {
                    float a = k * (math.PI * 2f / 36f);
                    var p = at + new float2(math.cos(a), math.sin(a)) * rad;
                    if (!Walkable(p)) continue;
                    if (wallDist != null && wallDist[(int)math.floor(p.y) * W + (int)math.floor(p.x)] < WallBowShot) continue;
                    int steps = PathSteps(r, p);
                    if (steps < best) { best = steps; spot = new float2(math.floor(p.x) + 0.5f, math.floor(p.y) + 0.5f); }
                }
            }
            return best != int.MaxValue;
        }

        /// <summary>Archers up on a wall reach this far (ground range 24 + 8), plus a little margin.</summary>
        private const int WallBowShot = 34;

        private readonly int[][] _enemyWallDist = new int[2][];

        /// <summary>
        /// For each cell, roughly how far (cells) the nearest wall or tower of the other side is: where an army
        /// can wait out of bow shot. Built once per team (walls do not move).
        /// </summary>
        private int[] EnemyWallDistance(int team)
        {
            if (_enemyWallDist[team] != null) return _enemyWallDist[team];
            var dist = new int[W * H];
            for (int i = 0; i < dist.Length; i++) dist[i] = int.MaxValue;
            var q = new Queue<int>();
            foreach (var st in Structures)
            {
                if (st.Team == team || st.Kind == HordeSimulator.Map.Fortification.Gate) continue;
                foreach (int c in st.Cells) { dist[c] = 0; q.Enqueue(c); }
            }
            // 8-neighbour flood: chessboard distance, within ~40 % of the true one, near enough here
            while (q.Count > 0)
            {
                int c = q.Dequeue();
                int x = c % W, z = c / W, d = dist[c] + 1;
                if (d > 80) continue;
                for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = x + dx, nz = z + dz;
                    if (nx < 0 || nz < 0 || nx >= W || nz >= H) continue;
                    int n = nz * W + nx;
                    if (dist[n] <= d) continue;
                    dist[n] = d;
                    q.Enqueue(n);
                }
            }
            _enemyWallDist[team] = dist;
            return dist;
        }

        /// <summary>Every living man of the regiment is up on a wall (out of reach from the ground).</summary>
        private bool OnlyOnWall(Regiment e)
        {
            foreach (int i in e.Members) if (Alive[i] == 1 && OnWall[i] == 0) return false;
            return true;
        }

        /// <summary>Nearest enemy regiment with a man on open ground this regiment can walk to (not up on a wall).</summary>
        private Regiment NearestReachableEnemy(Regiment r)
        {
            Regiment best = null;
            float bd = float.MaxValue;
            foreach (var e in Regiments)
            {
                if (e.Team == r.Team || e.Alive == 0 || Hidden(r.Team, e)) continue;
                float d = math.distancesq(e.Centroid, r.Centroid);
                if (d >= bd) continue;
                foreach (int i in e.Members)
                {
                    if (Alive[i] == 0 || OnWall[i] == 1) continue;
                    // reachable by a sensible road: not a march all the way round the town walls
                    int steps = PathSteps(r, Pos[i]);
                    if (steps != int.MaxValue && steps < math.sqrt(d) * 1.6f + 30f) { best = e; bd = d; }
                    break;
                }
            }
            return best;
        }

        /// <summary>The intact enemy gate closest to this team's army (the AI's point of attack).</summary>
        private Structure TargetGate(int team)
        {
            float2 c = 0f;
            int n = 0;
            foreach (var r in Regiments) if (r.Team == team && r.Alive > 0) { c += r.Centroid; n++; }
            if (n == 0) return null;
            c /= n;
            Structure best = null;
            float bd = float.MaxValue;
            foreach (var st in Structures)
            {
                if (st.Kind != HordeSimulator.Map.Fortification.Gate || st.Broken || st.Inner || st.Team == team) continue;
                float d = math.distancesq(st.Center, c);
                if (d < bd) { bd = d; best = st; }
            }
            return best;
        }

        public void Dispose()
        {
            if (!_built) return;
            Pos.Dispose(); Vel.Dispose(); Slot.Dispose(); Team.Dispose(); Type.Dispose(); Alive.Dispose(); Free.Dispose();
            OnWall.Dispose(); _gateAdj.Dispose(); _structTeam.Dispose(); _gateDmg.Dispose();
            Reg.Dispose(); Hp.Dispose(); AttackCd.Dispose(); ShootCd.Dispose(); _newPos.Dispose(); _newVel.Dispose();
            _regFacing.Dispose(); _regBraced.Dispose(); _regRout.Dispose(); _regMight.Dispose(); _rearHits.Dispose(); _next.Dispose(); _head.Dispose(); _walk.Dispose(); _clear.Dispose(); _regContact.Dispose();
            _hits.Dispose(); _fields.Dispose(); _form.Dispose(); _queue.Dispose(); _deadNow.Dispose(); _deadTeam.Dispose(); _stats.Dispose();
            DisposeWallState();
            DisposePeople();
            DisposeCivilians();
            DisposeWorks();
            DisposeFields();
            _built = false;
        }

        // ============================================================ jobs

        /// <summary>Breadth-first distance (steps) from Start over walkable cells into Out[Offset ..].</summary>
        [BurstCompile(DisableSafetyChecks = true)] // hot loops, tested headless: no bounds checks even in the editor
        private struct FieldJob : IJob
        {
            [ReadOnly] public NativeArray<byte> Walk;
            [NativeDisableContainerSafetyRestriction] public NativeArray<int> Out;
            public NativeArray<int> Queue;
            public int Offset, Start, W, H;

            public void Execute()
            {
                int n = W * H;
                for (int i = 0; i < n; i++) Out[Offset + i] = int.MaxValue;
                if (Walk[Start] == 0) return;
                int head = 0, tail = 0;
                Out[Offset + Start] = 0;
                Queue[tail++] = Start;
                while (head < tail)
                {
                    int c = Queue[head++];
                    int d = Out[Offset + c] + 1;
                    int x = c % W, z = c / W;
                    if (x + 1 < W) Try(c + 1, d, ref tail);
                    if (x > 0) Try(c - 1, d, ref tail);
                    if (z + 1 < H) Try(c + W, d, ref tail);
                    if (z > 0) Try(c - W, d, ref tail);
                }
            }

            private void Try(int c, int d, ref int tail)
            {
                if (Walk[c] == 0 || Out[Offset + c] <= d) return;
                Out[Offset + c] = d;
                Queue[tail++] = c;
            }
        }

        [BurstCompile(DisableSafetyChecks = true)] // hot loops, tested headless: no bounds checks even in the editor
        private struct BuildGridJob : IJob
        {
            [ReadOnly] public NativeArray<float2> Pos;
            [ReadOnly] public NativeArray<byte> Alive;
            public NativeArray<int> Head, Next;
            public int W, H;

            public void Execute()
            {
                for (int c = 0; c < Head.Length; c++) Head[c] = -1;
                for (int i = 0; i < Pos.Length; i++)
                {
                    if (Alive[i] == 0) { Next[i] = -1; continue; }
                    int x = math.clamp((int)math.floor(Pos[i].x), 0, W - 1), z = math.clamp((int)math.floor(Pos[i].y), 0, H - 1);
                    int c = z * W + x;
                    Next[i] = Head[c];
                    Head[c] = i;
                }
            }
        }

        /// <summary>
        /// Each soldier: wanted velocity (to its slot, along the regiment's field when far, or at the nearest
        /// enemy when fighting free), eased by inertia; plus body collisions with everyone within reach.
        /// The push is split by mass, a braced shield wall counts triple: that is what lets a line hold.
        /// </summary>
        [BurstCompile(DisableSafetyChecks = true)] // hot loops, tested headless: no bounds checks even in the editor
        private struct MoveJob : IJobParallelFor
        {
            [ReadOnly] public NativeArray<float2> Pos, Vel, Slot;
            [ReadOnly] public NativeArray<byte> Team, Type, Alive, Free, RegBraced, Walk, OnWall, WallWalk, BridgeCell;
            [ReadOnly] public NativeArray<int> Reg, Head, Next, Fields;
            [ReadOnly] public NativeArray<UnitStats> Stats;
            [ReadOnly] public NativeArray<float> SpdMul;
            [ReadOnly] public NativeArray<byte> CivDensity;   // civilians per cell (a crowd slows a man down)
            [ReadOnly] public NativeArray<byte> Clear;        // cells to the nearest house (WarSim._clear)
            [ReadOnly] public NativeArray<int> CellStruct, WallNext; // the wall graph (WarSim.Stairs)
            [ReadOnly] public NativeArray<float2> WallJoint;
            public int S;
            [NativeDisableParallelForRestriction] public NativeArray<float> AttackCd;
            public NativeArray<float2> NewPos, NewVel;
            public int W, H;
            public float Dt;

            /// <summary>How hard men of one regiment push each other out of the fight (1 = as hard as strangers).</summary>
            private const float OwnRanksGive = 0.35f;

            private float Radius(int t) => t == (int)UnitType.Cavalry ? 0.3f : 0.17f;
            private float MassOf(int i)
            {
                bool braced = RegBraced[Reg[i]] == 1 && Free[i] == 0;
                // a man holding his place on the wall walk is hard to shift: parapet on one side, drop on the other
                float wall = OnWall[i] == 1 ? 4f : 1f;
                return Stats[Type[i]].Mass * wall * (braced && Type[i] == (byte)UnitType.Shield ? 3f : braced ? 1.5f : 1f);
            }

            // the level a man walks on: the wall walk (on the wall, or a tower's bridge) or the ground
            private bool wallLevel;

            private bool Open(float2 p)
            {
                int x = (int)math.floor(p.x), z = (int)math.floor(p.y);
                if (x < 0 || z < 0 || x >= W || z >= H) return false;
                return wallLevel ? WallWalk[z * W + x] == 1 : Walk[z * W + x] == 1;
            }

            /// <summary>Up on the wall walk: on the wall, or on a tower's bridge.</summary>
            private bool Up(int k, float2 p)
            {
                if (OnWall[k] == 1) return true;
                // on a tower's bridge, or at either end of it (the ramp: whoever steps on meets whoever holds it)
                int x = (int)math.floor(p.x), z = (int)math.floor(p.y);
                for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx != 0 && dz != 0) continue;
                    int nx = x + dx, nz = z + dz;
                    if (nx >= 0 && nz >= 0 && nx < W && nz < H && BridgeCell[nz * W + nx] == 1) return true;
                }
                return false;
            }

            public void Execute(int i)
            {
                var pos = Pos[i];
                if (Alive[i] == 0)
                {
                    NewPos[i] = pos;
                    NewVel[i] = 0f;
                    return;
                }
                if (AttackCd[i] > 0f) AttackCd[i] -= Dt;
                wallLevel = OnWall[i] == 1;
                bool up = Up(i, pos);
                var st = Stats[Type[i]];
                int cx = math.clamp((int)math.floor(pos.x), 0, W - 1), cz = math.clamp((int)math.floor(pos.y), 0, H - 1);
                float myR = Radius(Type[i]);
                float myM = MassOf(i);

                // ---- wanted direction
                float2 want = 0f;
                float speed = st.Speed * SpdMul[i];
                if (!up) speed /= 1f + CivilianRules.CrowdSlow * CivDensity[cz * W + cx];
                bool fighting = false;
                // nearest enemy close by (fight it) and body collisions, one pass over the 5x5 cells
                float bestE = float.MaxValue;
                float2 enemyAt = 0f;
                float2 push = 0f, ownPush = 0f; // ownPush: from men of my own regiment
                var toMine = Slot[i] - pos;
                bool blocked = false; // a man of another regiment of ours between me and my place
                for (int dz = -2; dz <= 2; dz++)
                for (int dx = -2; dx <= 2; dx++)
                {
                    int x = cx + dx, z = cz + dz;
                    if (x < 0 || z < 0 || x >= W || z >= H) continue;
                    for (int j = Head[z * W + x]; j >= 0; j = Next[j])
                    {
                        if (j == i || Up(j, Pos[j]) != up) continue; // up there and down here do not meet
                        var d = pos - Pos[j];
                        float dist2 = math.lengthsq(d);
                        if (Team[j] != Team[i] && dist2 < bestE) { bestE = dist2; enemyAt = Pos[j]; }
                        float r = myR + Radius(Type[j]);
                        if (!blocked && Team[j] == Team[i] && Reg[j] != Reg[i] && dist2 < r * r * 1.6f && math.dot(-d, toMine) > 0f)
                            blocked = true;
                        if (dist2 >= r * r || dist2 < 1e-8f) continue;
                        float dist = math.sqrt(dist2);
                        float share = MassOf(j) / (myM + MassOf(j));
                        // a man of another regiment of ours on his way through: the ranks let him pass (they
                        // give way a little each, instead of standing like a wall that a column cannot get through)
                        // In the open they stay solid blocks (they would mix into one crowd), and two regiments both
                        // standing still keep apart as ever
                        if (Team[j] == Team[i] && Reg[j] != Reg[i] && Clear[cz * W + cx] < StreetClear &&
                            (RegBraced[Reg[i]] == 0 || RegBraced[Reg[j]] == 0)) share *= 0.3f;
                        if (Reg[j] == Reg[i] && Free[j] == 0) ownPush += d / dist * (r - dist) * share;
                        else push += d / dist * (r - dist) * share;
                    }
                }

                float engage = Free[i] == 1 ? 6f : st.Reach + 0.4f;
                if (bestE < engage * engage)
                {
                    fighting = true;
                    var to = enemyAt - pos;
                    float l = math.length(to);
                    // step in until in reach, then stand and strike
                    want = l > st.Reach * 0.85f ? to / l : 0f;
                }
                else
                {
                    var toSlot = Slot[i] - pos;
                    float l = math.length(toSlot);
                    // far away, or a building corner between it and its place: walk around it along the field
                    // (up on the wall there is no field: the wall walk leads straight along)
                    // far from his place: straight to it if he can see it, else along the road map back to the
                    // regiment (which leads to its anchor, the front's middle: going that way when his place is in
                    // sight would crowd everyone into the middle)
                    bool inSight = l <= 24f && (l <= 1f || ClearSeg(pos, Slot[i]));
                    // up on the wall, his place on another stretch: to where this one meets the next on the way
                    int sa = -1, sb = -1, hop = -1;
                    if (wallLevel && OnWall[i] == 1)
                    {
                        sa = CellStruct[cz * W + cx];
                        int sx = (int)math.floor(Slot[i].x), sz = (int)math.floor(Slot[i].y);
                        if (sx >= 0 && sz >= 0 && sx < W && sz < H) sb = CellStruct[sz * W + sx];
                        if (sa >= 0 && sb >= 0 && sa != sb) hop = WallNext[sa * S + sb];
                    }
                    // (no one meeting point with the next: straight on to his place)
                    if (hop >= 0 && hop != sa && WallJoint[sa * S + hop].x >= 0f)
                    {
                        var to = WallJoint[sa * S + hop] - pos;
                        float tl = math.length(to);
                        // at the joint: on across it (towards his place)
                        want = tl > 0.3f ? to / tl : toSlot / l;
                        speed *= 1.15f;
                    }
                    else if (!wallLevel && !inSight)
                    {
                        want = FieldDir(Reg[i], pos);
                        if (math.lengthsq(want) < 1e-6f) want = toSlot / l;
                        speed *= 1.15f; // catching up
                    }
                    else if (l > 4f)
                    {
                        want = toSlot / l;
                        speed *= 1.15f;
                    }
                    else if (blocked && l < 2.5f && RegBraced[Reg[i]] == 1)
                        want = 0f; // formed up, nearly in place, another regiment's man in the way: wait, do not shove
                    else if (l > 0.05f)
                        want = toSlot / l * math.saturate(l / 0.8f);
                }

                // within one's own ranks, out of the fight: drilled men make room for each other instead of
                // elbowing (a soft shove, so a man finding his place does not ripple the whole block); at the
                // fighting line and once the ranks are broken it is a crush like any other
                push += fighting || Free[i] == 1 ? ownPush : ownPush * OwnRanksGive;

                var vel = Vel[i];
                float accel = Type[i] == (byte)UnitType.Cavalry ? 2.5f : 6f; // horses take time to stop and turn
                vel += (want * speed - vel) * math.saturate(Dt * accel);
                if (fighting && Type[i] != (byte)UnitType.Cavalry) vel *= 0.85f;

                // bodies: displacement, capped so a crush is a slow squeeze rather than a teleport
                float pl = math.length(push);
                if (pl > 0.12f) push *= 0.12f / pl;
                var np = pos + vel * Dt + push * 0.6f;
                if (!Open(pos))
                {
                    // pushed into a wall cell somehow: out to the nearest open neighbour
                    float bestD = float.MaxValue;
                    float2 exit = pos;
                    for (int dz = -1; dz <= 1; dz++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        var c = new float2(cx + dx + 0.5f, cz + dz + 0.5f);
                        if (!Open(c)) continue;
                        float d2 = math.distancesq(c, pos);
                        if (d2 < bestD) { bestD = d2; exit = c; }
                    }
                    np = pos + math.normalizesafe(exit - pos) * math.max(0.05f, st.Speed * Dt);
                }
                else if (!Open(np) || CutsCorner(pos, np))
                {
                    var xOnly = new float2(np.x, pos.y);
                    var zOnly = new float2(pos.x, np.y);
                    if (Open(xOnly)) np = xOnly;
                    else if (Open(zOnly)) np = zOnly;
                    else np = pos;
                    vel *= 0.5f;
                }
                NewPos[i] = np;
                NewVel[i] = vel;
            }

            /// <summary>Moving diagonally between two buildings that only touch at a corner.</summary>
            private bool CutsCorner(float2 a, float2 b)
            {
                int ax = (int)math.floor(a.x), az = (int)math.floor(a.y), bx = (int)math.floor(b.x), bz = (int)math.floor(b.y);
                if (ax == bx || az == bz) return false;
                return !Open(new float2(bx + 0.5f, az + 0.5f)) || !Open(new float2(ax + 0.5f, bz + 0.5f));
            }

            private bool ClearSeg(float2 a, float2 b)
            {
                float len = math.distance(a, b);
                var d = (b - a) / math.max(len, 1e-4f);
                for (float t = 0.4f; t < len; t += 0.4f)
                    if (!Open(a + d * t)) return false;
                return true;
            }

            private float2 FieldDir(int reg, float2 p)
            {
                int x = (int)math.floor(p.x), z = (int)math.floor(p.y);
                if (x < 0 || z < 0 || x >= W || z >= H) return 0f;
                int b = reg * W * H;
                int best = Fields[b + z * W + x], bx = -1, bz = -1;
                for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dz == 0) continue;
                    int nx = x + dx, nz = z + dz;
                    if (nx < 0 || nz < 0 || nx >= W || nz >= H) continue;
                    if (dx != 0 && dz != 0 && (Walk[z * W + nx] == 0 || Walk[nz * W + x] == 0)) continue;
                    int v = Fields[b + nz * W + nx];
                    if (v < best) { best = v; bx = nx; bz = nz; }
                }
                if (bx < 0) return 0f;
                return math.normalizesafe(new float2(bx + 0.5f, bz + 0.5f) - p);
            }
        }

        /// <summary>
        /// Strikes, one soldier after another (single thread: a hit changes the other's health). Shields
        /// stop most of a blow from the front; cavalry hits at speed several times harder and shoves the
        /// victim; spears are deadly to horses.
        /// </summary>
        [BurstCompile(DisableSafetyChecks = true)] // hot loops, tested headless: no bounds checks even in the editor
        private struct CombatJob : IJob
        {
            [ReadOnly] public NativeArray<float2> Pos;
            public NativeArray<float2> Vel;
            [ReadOnly] public NativeArray<byte> Team, Type;
            public NativeArray<byte> Alive;
            [ReadOnly] public NativeArray<int> Reg, Head, Next;
            public NativeArray<float> Hp, AttackCd;
            [ReadOnly] public NativeArray<float2> RegFacing;
            [ReadOnly] public NativeArray<byte> Free, OnWall, StructTeam, BridgeCell;
            [ReadOnly] public NativeArray<int> GateAdj;
            public NativeArray<float> GateDmg;
            [ReadOnly] public NativeArray<UnitStats> Stats;
            [ReadOnly] public NativeArray<float> AtkMul;
            public NativeArray<int> Kills;
            public NativeArray<int> Hits;
            public NativeArray<int> RearHits;          // blows a formed regiment took from behind (morale)
            [ReadOnly] public NativeArray<byte> RegRout; // routing regiments: they barely strike back, and no shield covers a man running
            [ReadOnly] public NativeArray<float> RegMight; // a tired, shaken regiment strikes softer (WarSim.Morale)
            public NativeList<float2> DeadPos;
            public NativeList<byte> DeadTeam;
            public int W, H;
            public uint Seed;
            public float TeamMul0, TeamMul1;   // a side's edge (resistance)

            private bool Up(int k, float2 p)
            {
                if (OnWall[k] == 1) return true;
                // on a tower's bridge, or at either end of it (the ramp: whoever steps on meets whoever holds it)
                int x = (int)math.floor(p.x), z = (int)math.floor(p.y);
                for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx != 0 && dz != 0) continue;
                    int nx = x + dx, nz = z + dz;
                    if (nx >= 0 && nz >= 0 && nx < W && nz < H && BridgeCell[nz * W + nx] == 1) return true;
                }
                return false;
            }

            public void Execute()
            {
                var rng = new Unity.Mathematics.Random(Seed);
                for (int i = 0; i < Pos.Length; i++)
                {
                    if (Alive[i] == 0 || AttackCd[i] > 0f) continue;
                    var st = Stats[Type[i]];
                    var pos = Pos[i];
                    bool up = Up(i, pos);
                    int cx = math.clamp((int)math.floor(pos.x), 0, W - 1), cz = math.clamp((int)math.floor(pos.y), 0, H - 1);
                    int target = -1;
                    // up on the wall a man leans over the parapet: a longer reach at whoever comes up to it
                    float reach = st.Reach + 0.2f + (OnWall[i] == 1 ? 0.35f : 0f);
                    float best = reach * reach;
                    for (int dz = -1; dz <= 1; dz++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int x = cx + dx, z = cz + dz;
                        if (x < 0 || z < 0 || x >= W || z >= H) continue;
                        for (int j = Head[z * W + x]; j >= 0; j = Next[j])
                        {
                            if (Team[j] == Team[i] || Alive[j] == 0 || Up(j, Pos[j]) != up) continue;
                            float d = math.distancesq(Pos[j], pos);
                            if (d < best) { best = d; target = j; }
                        }
                    }
                    if (target < 0)
                    {
                        // nobody to fight: hack at an enemy gate next to us (from the ground)
                        if (up) continue;
                        int g = GateAdj[cz * W + cx];
                        if (g >= 0 && StructTeam[g] != Team[i] && Type[i] < (byte)UnitType.Ram)
                        {
                            GateDmg[g] += st.Attack * (Type[i] == (byte)UnitType.Cavalry ? 0.05f : 0.15f); // swords barely dent an oak gate (rams will)
                            AttackCd[i] = st.AttackCooldown * rng.NextFloat(0.8f, 1.25f);
                        }
                        continue;
                    }

                    AttackCd[i] = st.AttackCooldown * rng.NextFloat(0.8f, 1.25f);
                    var ts = Stats[Type[target]];
                    float dmg = st.Attack * AtkMul[i] * (Team[i] == 0 ? TeamMul0 : TeamMul1) * rng.NextFloat(0.7f, 1.3f);
                    dmg *= RegMight[Reg[i]];
                    if (RegRout[Reg[i]] == 1) dmg *= 0.4f;
                    float speed = math.length(Vel[i]);
                    if (Type[i] == (byte)UnitType.Cavalry && speed > 2.2f)
                    {
                        dmg *= st.ChargeBonus;
                        Vel[target] += math.normalizesafe(Pos[target] - pos) * 2.5f / ts.Mass; // knocked back
                    }
                    if (Type[target] == (byte)UnitType.Cavalry) dmg *= st.VsCavalry;
                    // a man stepping off a tower's bridge fights badly against one standing behind the parapet
                    if (up && OnWall[i] == 0 && OnWall[target] == 1) dmg *= 0.6f;
                    else if (up && OnWall[i] == 1 && OnWall[target] == 0) dmg *= 1.3f;
                    var fromDir = math.normalizesafe(pos - Pos[target]);
                    // a shield stops blows from the front; a man fighting out of the ranks faces whoever he fights
                    var tf = Free[target] == 1 ? -fromDir : RegFacing[Reg[target]];
                    if (RegRout[Reg[target]] == 1) dmg *= 1.25f;
                    else if (math.dot(tf, fromDir) > 0.4f) dmg *= 1f - ts.FrontBlock;
                    else if (Free[target] == 0 && OnWall[target] == 0 && math.dot(tf, fromDir) < -0.3f) RearHits[Reg[target]]++;
                    Hp[target] -= dmg;
                    Hits[Reg[i]]++;
                    Hits[Reg[target]]++;
                    if (Hp[target] <= 0f)
                    {
                        Alive[target] = 0;
                        Kills[i] = Kills[i] + 1;
                        DeadPos.Add(Pos[target]);
                        DeadTeam.Add(Team[target]);
                    }
                }
            }
        }
    }
}
