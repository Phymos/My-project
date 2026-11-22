using System;
using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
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
    public class WarSim : IDisposable
    {
        public readonly int W, H;
        public readonly List<Regiment> Regiments = new List<Regiment>();
        public float Time { get; private set; }
        public int Count { get; private set; }
        public readonly bool[] AiTeam = new bool[2];

        // soldiers
        public NativeArray<float2> Pos, Vel, Slot;
        public NativeArray<byte> Team, Type, Alive, Free;   // Free = fighting out of formation
        public NativeArray<int> Reg;
        public NativeArray<float> Hp, AttackCd, ShootCd;
        private NativeArray<float2> _newPos, _newVel, _facing;
        private NativeArray<byte> _braced;
        private NativeArray<int> _head, _next, _regContact, _hits;
        private NativeArray<UnitStats> _stats;
        private NativeArray<byte> _walk;
        private NativeArray<int> _fields;      // regiment fields, Regiments.Count * W * H
        private NativeList<float2> _deadNow;
        private NativeList<byte> _deadTeam;
        private bool _built;

        public readonly List<(float2 pos, byte team)> Corpses = new List<(float2, byte)>();
        public readonly List<Arrow> Arrows = new List<Arrow>();
        public readonly int[] Losses = new int[2];
        public readonly int[] Strength = new int[2];

        public struct Arrow
        {
            public float2 From, To;
            public float T, Duration;
            public byte Team;
            public float Damage;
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

        public bool Walkable(int x, int z) => x >= 0 && z >= 0 && x < W && z < H && _walkManaged[z * W + x];
        public bool Walkable(float2 p) => Walkable((int)math.floor(p.x), (int)math.floor(p.y));

        // ============================================================ setup

        /// <summary>Queue a regiment (before Build). Anchor = front centre, facing = where the front looks.</summary>
        public void AddRegiment(int team, UnitType type, int count, float2 anchor, float2 facing, int files)
        {
            if (_built) throw new InvalidOperationException("AddRegiment after Build");
            _pending.Add((team, type, count, anchor, math.normalizesafe(facing, new float2(0f, 1f)), files));
        }

        public void Build()
        {
            int n = 0;
            foreach (var p in _pending) n += p.count;
            Count = n;
            Pos = new NativeArray<float2>(n, Allocator.Persistent);
            Vel = new NativeArray<float2>(n, Allocator.Persistent);
            Slot = new NativeArray<float2>(n, Allocator.Persistent);
            Team = new NativeArray<byte>(n, Allocator.Persistent);
            Type = new NativeArray<byte>(n, Allocator.Persistent);
            Alive = new NativeArray<byte>(n, Allocator.Persistent);
            Free = new NativeArray<byte>(n, Allocator.Persistent);
            Reg = new NativeArray<int>(n, Allocator.Persistent);
            Hp = new NativeArray<float>(n, Allocator.Persistent);
            AttackCd = new NativeArray<float>(n, Allocator.Persistent);
            ShootCd = new NativeArray<float>(n, Allocator.Persistent);
            _newPos = new NativeArray<float2>(n, Allocator.Persistent);
            _newVel = new NativeArray<float2>(n, Allocator.Persistent);
            _facing = new NativeArray<float2>(n, Allocator.Persistent);
            _braced = new NativeArray<byte>(n, Allocator.Persistent);
            _next = new NativeArray<int>(n, Allocator.Persistent);
            _head = new NativeArray<int>(W * H, Allocator.Persistent);
            _walk = new NativeArray<byte>(W * H, Allocator.Persistent);
            for (int i = 0; i < W * H; i++) _walk[i] = (byte)(_walkManaged[i] ? 1 : 0);
            _regContact = new NativeArray<int>(math.max(1, _pending.Count), Allocator.Persistent);
            _hits = new NativeArray<int>(math.max(1, _pending.Count), Allocator.Persistent);
            _fields = new NativeArray<int>(math.max(1, _pending.Count) * W * H, Allocator.Persistent);
            _deadNow = new NativeList<float2>(64, Allocator.Persistent);
            _deadTeam = new NativeList<byte>(64, Allocator.Persistent);
            _stats = new NativeArray<UnitStats>(4, Allocator.Persistent);
            for (int t = 0; t < 4; t++) _stats[t] = UnitStats.For((UnitType)t);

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
                FitFiles(r);
                AssignSlots(r);
                foreach (int i in r.Members)
                {
                    var p0 = Slot[i] + _rng.NextFloat2(-0.05f, 0.05f);
                    Pos[i] = Walkable(p0) ? p0 : SnapWalkable(p0) + _rng.NextFloat2(-0.3f, 0.3f);
                }
                SetFieldTo(r, r.Anchor);
            }
            _pending.Clear();
            _built = true;
            Recount();
        }

        // ============================================================ orders

        public void OrderMove(Regiment r, float2 target, float2 facing, int files = -1)
        {
            if (files > 0) r.Files = math.clamp(files, 2, 80);
            r.Order = RegimentOrder.Move;
            r.Target = SnapWalkable(target);
            r.TargetFacing = math.normalizesafe(facing, r.Facing);
            r.ChargeTarget = -1;
            r.Waypoints.Clear();
            SetFieldTo(r, r.Target);
            foreach (int i in r.Members) Free[i] = 0;
        }

        /// <summary>March through the given points in order (the route the player drew), facing `facing` at the end.</summary>
        public void OrderPath(Regiment r, IList<float2> points, float2 facing, int files = -1)
        {
            if (points == null || points.Count == 0) return;
            OrderMove(r, points[0], facing, files);
            for (int k = 1; k < points.Count; k++) r.Waypoints.Add(SnapWalkable(points[k]));
        }

        /// <summary>One more point at the end of the current march (or a march to it).</summary>
        public void OrderAppend(Regiment r, float2 point, float2 facing)
        {
            if (r.Order != RegimentOrder.Move) { OrderMove(r, point, facing); return; }
            r.Waypoints.Add(SnapWalkable(point));
            r.TargetFacing = math.normalizesafe(facing, r.TargetFacing);
        }

        /// <summary>Step forward in line, the way the front faces, until a building or the enemy stops it.</summary>
        public void OrderAdvance(Regiment r)
        {
            r.Order = RegimentOrder.Advance;
            r.ChargeTarget = -1;
            r.Waypoints.Clear();
            r.TargetFacing = r.Facing;
            foreach (int i in r.Members) Free[i] = 0;
        }

        public void OrderHold(Regiment r)
        {
            r.Order = RegimentOrder.Hold;
            r.Target = r.Anchor;
            r.TargetFacing = r.Facing;
            r.ChargeTarget = -1;
            SetFieldTo(r, r.Anchor);
            foreach (int i in r.Members) Free[i] = 0;
        }

        public void OrderCharge(Regiment r, int enemyRegiment = -1)
        {
            var e = enemyRegiment >= 0 ? Regiments[enemyRegiment] : NearestEnemy(r);
            if (e == null || e.Alive == 0) return;
            r.Order = RegimentOrder.Charge;
            r.ChargeTarget = e.Id;
            r.Target = e.Centroid;
            SetFieldTo(r, r.Target);
        }

        public void OrderRetreat(Regiment r)
        {
            r.Waypoints.Clear();
            r.Order = RegimentOrder.Retreat;
            r.Target = SnapWalkable(r.Home);
            r.TargetFacing = r.Facing;
            r.ChargeTarget = -1;
            SetFieldTo(r, r.Target);
            foreach (int i in r.Members) Free[i] = 0;
        }

        public Regiment NearestEnemy(Regiment r, UnitType? only = null)
        {
            Regiment best = null;
            float bd = float.MaxValue;
            foreach (var e in Regiments)
            {
                if (e.Team == r.Team || e.Alive == 0 || (only.HasValue && e.Type != only.Value)) continue;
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
            Time += dt;
            if (AiTeam[0] || AiTeam[1])
            {
                _aiTimer -= dt;
                if (_aiTimer <= 0f)
                {
                    _aiTimer = 1.5f;
                    RunAi();
                }
            }
            UpdateRegiments(dt);

            for (int i = 0; i < Count; i++)
            {
                int r = Reg[i];
                var reg = Regiments[r];
                _facing[i] = reg.Facing;
                bool still = reg.Order == RegimentOrder.Hold || (reg.Order == RegimentOrder.Move && math.distancesq(reg.Anchor, reg.Target) < 1f);
                _braced[i] = (byte)(still && Free[i] == 0 ? 1 : 0);
            }

            new BuildGridJob { Pos = Pos, Alive = Alive, Head = _head, Next = _next, W = W, H = H }.Run();
            new MoveJob
            {
                Pos = Pos, Vel = Vel, Slot = Slot, Team = Team, Type = Type, Alive = Alive, Free = Free, Reg = Reg,
                Braced = _braced, Head = _head, Next = _next, Walk = _walk, Fields = _fields, Stats = _stats,
                NewPos = _newPos, NewVel = _newVel, AttackCd = AttackCd, W = W, H = H, Dt = dt
            }.Schedule(Count, 64).Complete();
            Pos.CopyFrom(_newPos);
            Vel.CopyFrom(_newVel);

            new BuildGridJob { Pos = Pos, Alive = Alive, Head = _head, Next = _next, W = W, H = H }.Run();
            for (int k = 0; k < _hits.Length; k++) _hits[k] = 0;
            _deadNow.Clear();
            _deadTeam.Clear();
            new CombatJob
            {
                Pos = Pos, Vel = Vel, Team = Team, Type = Type, Alive = Alive, Reg = Reg, Hp = Hp, AttackCd = AttackCd,
                Facing = _facing, Head = _head, Next = _next, Stats = _stats, Hits = _hits, W = W, H = H,
                Seed = (uint)(Time * 1000f) * 2654435761u + 1u, DeadPos = _deadNow, DeadTeam = _deadTeam
            }.Run();
            for (int k = 0; k < _deadNow.Length; k++)
            {
                Corpses.Add((_deadNow[k], _deadTeam[k]));
                Losses[_deadTeam[k]]++;
            }
            for (int r = 0; r < Regiments.Count; r++)
                _regContact[r] = _hits[r] > 0 ? 20 : math.max(0, _regContact[r] - 1);

            Shoot(dt);
            UpdateArrows(dt);
            Recount();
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
                Strength[r.Team] += alive;
            }
        }

        public bool Over(out int winner)
        {
            winner = Strength[0] > 0 && Strength[1] == 0 ? 0 : Strength[1] > 0 && Strength[0] == 0 ? 1 : -1;
            return Strength[0] == 0 || Strength[1] == 0;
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
                    if (e == null || e.Alive == 0) e = NearestEnemy(r);
                    if (e == null) { OrderHold(r); continue; }
                    r.ChargeTarget = e.Id;
                    if ((r.RepathTimer -= dt) <= 0f)
                    {
                        r.RepathTimer = 0.75f;
                        r.Target = SnapWalkable(e.Centroid);
                        SetFieldTo(r, r.Target);
                    }
                    // close enough: ranks break, everyone goes for the nearest enemy
                    bool close = math.distance(r.Centroid, e.Centroid) < 9f + st.Speed;
                    foreach (int i in r.Members) Free[i] = (byte)(close ? 1 : 0);
                }

                if (r.Order == RegimentOrder.Advance)
                    AdvanceAnchor(r, st, dt);
                else if (r.Order != RegimentOrder.Hold && r.Order != RegimentOrder.Charge || (r.Order == RegimentOrder.Charge && !r.Engaged))
                    MarchAnchor(r, st, dt);
                else if (r.Order == RegimentOrder.Hold)
                    r.Facing = Turn(r.Facing, r.TargetFacing, dt * 1.5f);

                if ((r.FieldAge -= dt) <= 0f)
                {
                    r.FieldAge = 0.3f;
                    FitFiles(r);
                }
                AssignSlots(r);
            }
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
                r.Anchor = goal;
                r.Facing = Turn(r.Facing, r.TargetFacing, dt * 1.5f);
                if (r.Order == RegimentOrder.Move || r.Order == RegimentOrder.Retreat)
                {
                    float a = math.dot(r.Facing, r.TargetFacing);
                    if (a > 0.995f)
                    {
                        var keep = r.TargetFacing;
                        OrderHold(r);
                        r.TargetFacing = keep;
                    }
                }
                return;
            }
            // cohesion: wait for the ranks when they fall behind
            float lag = 0f;
            int n = 0;
            foreach (int i in r.Members)
            {
                if (Alive[i] == 0 || Free[i] == 1) continue;
                lag += math.distance(Pos[i], Slot[i]);
                if (++n >= 40) break;
            }
            lag = n > 0 ? lag / n : 0f;
            float speed = st.Speed * (r.Order == RegimentOrder.Retreat ? 0.95f : 0.82f) * math.saturate(1.4f - lag / 3f);
            // open ground straight to the goal: walk straight; a goal ahead of the ordered front is reached in line
            // (the formation keeps its facing and width), otherwise the regiment turns into a column
            bool straight = ClearLine(r.Anchor, goal);
            float2 dir = straight ? math.normalizesafe(goal - r.Anchor) : FieldDirection(r, r.Anchor);
            if (math.lengthsq(dir) < 1e-6f) dir = math.normalizesafe(goal - r.Anchor);
            bool inLine = straight && r.Waypoints.Count == 0 && r.Order == RegimentOrder.Move && math.dot(dir, r.TargetFacing) > 0.45f;
            if (inLine) speed *= 0.8f; // a line advances slower than a column
            float step = math.min(speed * dt, distGoal);
            var next = r.Anchor + dir * step;
            if (Walkable(next)) r.Anchor = next;
            r.Facing = Turn(r.Facing, inLine ? r.TargetFacing : dir, dt * 2f);
        }

        private void AdvanceAnchor(Regiment r, UnitStats st, float dt)
        {
            if (r.Engaged) return; // the line has met the enemy: it fights where it stands
            float lag = 0f;
            int n = 0;
            foreach (int i in r.Members)
            {
                if (Alive[i] == 0) continue;
                lag += math.distance(Pos[i], Slot[i]);
                if (++n >= 40) break;
            }
            lag = n > 0 ? lag / n : 0f;
            float speed = st.Speed * 0.55f * math.saturate(1.4f - lag / 2f);
            var next = r.Anchor + r.Facing * speed * dt;
            // a building ahead of the front stops the advance
            if (!Walkable(r.Anchor + r.Facing * 1.5f)) { var f = r.Facing; OrderHold(r); r.TargetFacing = f; return; }
            r.Anchor = next;
        }

        private bool ClearLine(float2 a, float2 b)
        {
            float len = math.distance(a, b);
            var d = (b - a) / math.max(len, 1e-4f);
            for (float t = 0f; t < len; t += 0.5f)
                if (!Walkable(a + d * t)) return false;
            return true;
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

        /// <summary>Soldiers per rank that fit the street at the anchor (scan sideways for buildings).</summary>
        private void FitFiles(Regiment r)
        {
            var st = UnitStats.For(r.Type);
            var right = new float2(r.Facing.y, -r.Facing.x);
            float half = r.Files * st.Spacing * 0.5f;
            float left = 0f, rightFree = 0f;
            for (float d = 0.5f; d <= half; d += 0.5f)
            {
                if (!Walkable(r.Anchor - right * d)) break;
                left = d;
            }
            for (float d = 0.5f; d <= half; d += 0.5f)
            {
                if (!Walkable(r.Anchor + right * d)) break;
                rightFree = d;
            }
            int fit = (int)math.floor((left + rightFree + 0.5f) / st.Spacing);
            r.FilesNow = math.clamp(fit, 2, r.Files);
        }

        /// <summary>Slots in ranks behind the anchor; living soldiers fill them in order (the front stays full).</summary>
        private void AssignSlots(Regiment r)
        {
            var st = UnitStats.For(r.Type);
            var right = new float2(r.Facing.y, -r.Facing.x);
            int files = math.max(1, math.min(r.FilesNow, math.max(1, r.Alive)));
            int k = 0;
            foreach (int i in r.Members)
            {
                if (Alive[i] == 0) continue;
                int rank = k / files, file = k % files;
                int inRank = math.min(files, r.Alive - rank * files);
                float x = (file - (inRank - 1) * 0.5f) * st.Spacing;
                float2 s = r.Anchor + right * x - r.Facing * (rank * st.Spacing + 0.25f);
                if (!Walkable(s))
                {
                    // pull the slot towards the anchor line until it is on open ground
                    for (int t = 1; t <= 6 && !Walkable(s); t++) s = math.lerp(s, r.Anchor - r.Facing * (rank * st.Spacing + 0.4f), t / 6f);
                    if (!Walkable(s)) s = SnapWalkable(s);
                }
                Slot[i] = s;
                k++;
            }
        }

        private readonly Queue<int> _bfs = new Queue<int>();

        private void SetFieldTo(Regiment r, float2 target)
        {
            int baseIdx = r.Id * W * H;
            for (int i = 0; i < W * H; i++) _fields[baseIdx + i] = int.MaxValue;
            var t = SnapWalkable(target);
            int tx = math.clamp((int)math.floor(t.x), 0, W - 1), tz = math.clamp((int)math.floor(t.y), 0, H - 1);
            int start = tz * W + tx;
            _fields[baseIdx + start] = 0;
            _bfs.Clear();
            _bfs.Enqueue(start);
            while (_bfs.Count > 0)
            {
                int c = _bfs.Dequeue();
                int d = _fields[baseIdx + c] + 1;
                int x = c % W, z = c / W;
                if (x + 1 < W) Visit(baseIdx, c + 1, d);
                if (x > 0) Visit(baseIdx, c - 1, d);
                if (z + 1 < H) Visit(baseIdx, c + W, d);
                if (z > 0) Visit(baseIdx, c - W, d);
            }
        }

        private void Visit(int baseIdx, int c, int d)
        {
            if (_walk[c] == 0 || _fields[baseIdx + c] <= d) return;
            _fields[baseIdx + c] = d;
            _bfs.Enqueue(c);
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
                var e = NearestEnemy(r);
                if (e == null) continue;
                float dist = math.distance(r.Centroid, e.Centroid);
                if (dist > st.Range + 4f) continue;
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
                    if (d > st.Range) continue;
                    float spread = 0.5f + d * 0.05f;
                    var land = Pos[tgt] + Vel[tgt] * (0.5f + d / 18f) + _rng.NextFloat2Direction() * _rng.NextFloat(0f, spread);
                    Arrows.Add(new Arrow { From = Pos[i], To = land, T = 0f, Duration = 0.5f + d / 18f, Team = (byte)r.Team, Damage = st.ArrowDamage });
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
                Hp[best] -= dmg;
                if (Hp[best] <= 0f)
                {
                    Alive[best] = 0;
                    Corpses.Add((Pos[best], Team[best]));
                    Losses[Team[best]]++;
                }
            }
        }

        // ============================================================ AI

        private void RunAi()
        {
            foreach (var r in Regiments)
            {
                if (r.Alive == 0 || !AiTeam[r.Team]) continue;
                var st = UnitStats.For(r.Type);
                if (r.Type == UnitType.Archer)
                {
                    var e = NearestEnemy(r);
                    if (e == null) continue;
                    float d = math.distance(r.Centroid, e.Centroid);
                    var toward = math.normalizesafe(e.Centroid - r.Centroid);
                    if (d > st.Range * 0.85f && r.Order != RegimentOrder.Move)
                        OrderMove(r, r.Centroid + toward * (d - st.Range * 0.7f), toward);
                    else if (d <= st.Range * 0.85f && r.Order == RegimentOrder.Hold)
                        r.TargetFacing = toward;
                    continue;
                }
                if (r.Order == RegimentOrder.Charge) continue;
                var target = r.Type == UnitType.Cavalry ? NearestEnemy(r, UnitType.Archer) ?? NearestEnemy(r) : NearestEnemy(r);
                if (target != null) OrderCharge(r, target.Id);
            }
        }

        public void Dispose()
        {
            if (!_built) return;
            Pos.Dispose(); Vel.Dispose(); Slot.Dispose(); Team.Dispose(); Type.Dispose(); Alive.Dispose(); Free.Dispose();
            Reg.Dispose(); Hp.Dispose(); AttackCd.Dispose(); ShootCd.Dispose(); _newPos.Dispose(); _newVel.Dispose();
            _facing.Dispose(); _braced.Dispose(); _next.Dispose(); _head.Dispose(); _walk.Dispose(); _regContact.Dispose();
            _hits.Dispose(); _fields.Dispose(); _deadNow.Dispose(); _deadTeam.Dispose(); _stats.Dispose();
            _built = false;
        }

        // ============================================================ jobs

        [BurstCompile]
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
        [BurstCompile]
        private struct MoveJob : IJobParallelFor
        {
            [ReadOnly] public NativeArray<float2> Pos, Vel, Slot;
            [ReadOnly] public NativeArray<byte> Team, Type, Alive, Free, Braced, Walk;
            [ReadOnly] public NativeArray<int> Reg, Head, Next, Fields;
            [ReadOnly] public NativeArray<UnitStats> Stats;
            [NativeDisableParallelForRestriction] public NativeArray<float> AttackCd;
            public NativeArray<float2> NewPos, NewVel;
            public int W, H;
            public float Dt;

            private float Radius(int t) => t == (int)UnitType.Cavalry ? 0.3f : 0.17f;
            private float MassOf(int i) => Stats[Type[i]].Mass * (Braced[i] == 1 && Type[i] == (byte)UnitType.Shield ? 3f : Braced[i] == 1 ? 1.5f : 1f);

            private bool Open(float2 p)
            {
                int x = (int)math.floor(p.x), z = (int)math.floor(p.y);
                return x >= 0 && z >= 0 && x < W && z < H && Walk[z * W + x] == 1;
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
                var st = Stats[Type[i]];
                int cx = math.clamp((int)math.floor(pos.x), 0, W - 1), cz = math.clamp((int)math.floor(pos.y), 0, H - 1);
                float myR = Radius(Type[i]);
                float myM = MassOf(i);

                // ---- wanted direction
                float2 want = 0f;
                float speed = st.Speed;
                bool fighting = false;
                // nearest enemy close by (fight it) and body collisions, one pass over the 5x5 cells
                float bestE = float.MaxValue;
                float2 enemyAt = 0f;
                float2 push = 0f;
                for (int dz = -2; dz <= 2; dz++)
                for (int dx = -2; dx <= 2; dx++)
                {
                    int x = cx + dx, z = cz + dz;
                    if (x < 0 || z < 0 || x >= W || z >= H) continue;
                    for (int j = Head[z * W + x]; j >= 0; j = Next[j])
                    {
                        if (j == i) continue;
                        var d = pos - Pos[j];
                        float dist2 = math.lengthsq(d);
                        if (Team[j] != Team[i] && dist2 < bestE) { bestE = dist2; enemyAt = Pos[j]; }
                        float r = myR + Radius(Type[j]);
                        if (dist2 >= r * r || dist2 < 1e-8f) continue;
                        float dist = math.sqrt(dist2);
                        float share = MassOf(j) / (myM + MassOf(j));
                        push += d / dist * (r - dist) * share;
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
                    if (l > 4f)
                    {
                        want = FieldDir(Reg[i], pos);
                        if (math.lengthsq(want) < 1e-6f) want = toSlot / l;
                        speed *= 1.15f; // catching up
                    }
                    else if (l > 0.05f)
                        want = toSlot / l * math.saturate(l / 0.8f);
                }

                var vel = Vel[i];
                float accel = Type[i] == (byte)UnitType.Cavalry ? 2.5f : 6f; // horses take time to stop and turn
                vel += (want * speed - vel) * math.saturate(Dt * accel);
                if (fighting && Type[i] != (byte)UnitType.Cavalry) vel *= 0.85f;

                // bodies: displacement, capped so a crush is a slow squeeze rather than a teleport
                float pl = math.length(push);
                if (pl > 0.12f) push *= 0.12f / pl;
                var np = pos + vel * Dt + push * 0.6f;
                if (Open(pos) && !Open(np))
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
        [BurstCompile]
        private struct CombatJob : IJob
        {
            [ReadOnly] public NativeArray<float2> Pos;
            public NativeArray<float2> Vel;
            [ReadOnly] public NativeArray<byte> Team, Type;
            public NativeArray<byte> Alive;
            [ReadOnly] public NativeArray<int> Reg, Head, Next;
            public NativeArray<float> Hp, AttackCd;
            [ReadOnly] public NativeArray<float2> Facing;
            [ReadOnly] public NativeArray<UnitStats> Stats;
            public NativeArray<int> Hits;
            public NativeList<float2> DeadPos;
            public NativeList<byte> DeadTeam;
            public int W, H;
            public uint Seed;

            public void Execute()
            {
                var rng = new Unity.Mathematics.Random(Seed);
                for (int i = 0; i < Pos.Length; i++)
                {
                    if (Alive[i] == 0 || AttackCd[i] > 0f) continue;
                    var st = Stats[Type[i]];
                    var pos = Pos[i];
                    int cx = math.clamp((int)math.floor(pos.x), 0, W - 1), cz = math.clamp((int)math.floor(pos.y), 0, H - 1);
                    int target = -1;
                    float best = (st.Reach + 0.2f) * (st.Reach + 0.2f);
                    for (int dz = -1; dz <= 1; dz++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int x = cx + dx, z = cz + dz;
                        if (x < 0 || z < 0 || x >= W || z >= H) continue;
                        for (int j = Head[z * W + x]; j >= 0; j = Next[j])
                        {
                            if (Team[j] == Team[i] || Alive[j] == 0) continue;
                            float d = math.distancesq(Pos[j], pos);
                            if (d < best) { best = d; target = j; }
                        }
                    }
                    if (target < 0) continue;

                    AttackCd[i] = st.AttackCooldown * rng.NextFloat(0.8f, 1.25f);
                    var ts = Stats[Type[target]];
                    float dmg = st.Attack * rng.NextFloat(0.7f, 1.3f);
                    float speed = math.length(Vel[i]);
                    if (Type[i] == (byte)UnitType.Cavalry && speed > 2.2f)
                    {
                        dmg *= st.ChargeBonus;
                        Vel[target] += math.normalizesafe(Pos[target] - pos) * 2.5f / ts.Mass; // knocked back
                    }
                    if (Type[target] == (byte)UnitType.Cavalry) dmg *= st.VsCavalry;
                    var fromDir = math.normalizesafe(pos - Pos[target]);
                    if (math.dot(Facing[target], fromDir) > 0.4f) dmg *= 1f - ts.FrontBlock;
                    Hp[target] -= dmg;
                    Hits[Reg[i]]++;
                    Hits[Reg[target]]++;
                    if (Hp[target] <= 0f)
                    {
                        Alive[target] = 0;
                        DeadPos.Add(Pos[target]);
                        DeadTeam.Add(Team[target]);
                    }
                }
            }
        }
    }
}
