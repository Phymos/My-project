using System.Collections.Generic;
using HordeSimulator.Map;
using Unity.Mathematics;

namespace HordeSimulator.War
{
    /// <summary>
    /// Siege engines beyond the ram (M2 step 3): catapults that throw stones over the walls (men die where they
    /// land, wall cells crumble into breaches, gates splinter) and siege towers that roll up to a wall and lower
    /// a bridge onto it, so foot can cross the wall there.
    /// </summary>
    public partial class WarSim
    {
        public struct Stone
        {
            public float2 From, To;
            public float T, Duration;
            public byte Team;
        }

        /// <summary>Stones in flight (drawn by the view).</summary>
        public readonly List<Stone> Stones = new List<Stone>();

        private float[] _cellHp;               // per cell: what is left of a wall / tower cell (0 = not a wall)
        private bool[] _breached;              // per cell: a wall cell knocked down (rubble, open ground)
        private float[] _bridgeHeight;         // per cell: a siege tower's bridge over the wall here (height)
        private bool _walkDirty;               // ground opened or closed this step: plan the routes again
        private readonly List<float2> _impactsNow = new List<float2>();
        private readonly List<int> _breachedNow = new List<int>();

        /// <summary>A wall cell knocked down by stones (rubble, open ground).</summary>
        /// <summary>Wall and tower cells a stone has hit (in the order hit), for drawing the damage.</summary>
        public readonly List<int> DamagedCells = new List<int>();
        private readonly HashSet<int> _damagedSet = new HashSet<int>();

        /// <summary>What is left of a wall / tower cell, 0..1 (1: whole or not a wall).</summary>
        public float WallLeft(int c)
        {
            if (_cellHp == null || c < 0 || c >= W * H || _cellHp[c] <= 0f) return _breached != null && c >= 0 && c < W * H && _breached[c] ? 0f : 1f;
            var st = StructureAt(c);
            float max = st != null && st.Kind == Fortification.Tower ? UnitStats.TowerCellHp : UnitStats.WallCellHp;
            return math.saturate(_cellHp[c] / max);
        }

        public bool IsBreached(int cell) => _breached != null && cell >= 0 && cell < W * H && _breached[cell];

        /// <summary>Height of the bridge a docked siege tower lays over the wall here (0 = none).</summary>
        public float BridgeHeight(float2 p)
        {
            int x = (int)math.floor(p.x), z = (int)math.floor(p.y);
            if (_bridgeHeight == null || x < 0 || z < 0 || x >= W || z >= H) return 0f;
            return _bridgeHeight[z * W + x];
        }

        /// <summary>Where stones landed since the last call (for dust and shakes).</summary>
        public List<float2> TakeImpacts()
        {
            var l = new List<float2>(_impactsNow);
            _impactsNow.Clear();
            return l;
        }

        /// <summary>Wall cells that fell since the last call (the view redraws the wall).</summary>
        public List<int> TakeBreaches()
        {
            var l = new List<int>(_breachedNow);
            _breachedNow.Clear();
            return l;
        }

        private void BuildSiegeState()
        {
            _cellHp = new float[W * H];
            _breached = new bool[W * H];
            _bridgeHeight = new float[W * H];
            foreach (var st in Structures)
            {
                if (st.Kind == Fortification.Gate) continue;
                float hp = st.Kind == Fortification.Tower ? UnitStats.TowerCellHp : UnitStats.WallCellHp;
                foreach (int c in st.Cells) _cellHp[c] = hp;
            }
        }

        // ============================================================ orders

        /// <summary>A catapult throws stones at a point (a stretch of wall, a gate, a crowd). Moves into range first.</summary>
        public bool OrderBombard(Regiment r, float2 at)
        {
            if (r.Type != UnitType.Catapult) return false;
            if (!MoveIntoRange(r, at)) return false;
            r.Bombarding = true;
            r.BombardAt = at;
            r.BombardRegiment = -1;
            return true;
        }

        /// <summary>A catapult throws stones at a regiment, following it.</summary>
        public bool OrderBombardRegiment(Regiment r, int enemy)
        {
            if (r.Type != UnitType.Catapult || enemy < 0 || enemy >= Regiments.Count) return false;
            var e = Regiments[enemy];
            if (!MoveIntoRange(r, e.Centroid)) return false;
            r.Bombarding = true;
            r.BombardAt = e.Centroid;
            r.BombardRegiment = enemy;
            return true;
        }

        /// <summary>Stay if `at` is in range already, else roll to a spot 60-90 % of the range away (out of bow shot).</summary>
        private bool MoveIntoRange(Regiment r, float2 at)
        {
            float range = UnitStats.For(r.Type).Range;
            if (math.distance(r.Centroid, at) <= range * 0.95f)
            {
                if (r.Order != RegimentOrder.Hold) OrderHold(r);
                r.TargetFacing = math.normalizesafe(at - r.Anchor, r.Facing);
                return true;
            }
            if (!SpotAround(r, at, math.max(36f, range * 0.6f), range * 0.9f, out var spot, r.Team) &&
                !SpotAround(r, at, range * 0.4f, range * 0.9f, out spot)) return false;
            OrderMove(r, spot, math.normalizesafe(at - spot, r.Facing), -1, true);
            return true;
        }

        /// <summary>
        /// A siege tower rolls to the foot of an enemy wall or tower (near `near`) and lowers its bridge onto it.
        /// False if there is no spot on our side where a bridge would land on open ground behind the wall.
        /// </summary>
        public bool OrderSiegeTower(Regiment r, Structure st, float2 near)
        {
            if (r.Type != UnitType.SiegeTower || st == null || st.Team == r.Team || st.Kind == Fortification.Gate) return false;
            if (!PlanBridge(r, st, near, out var access, out var bridge, out var dir)) return false;
            OrderMove(r, access, dir, -1, true);
            r.SiegeOn = st.Id;
            r.SiegeAccess = access;
            r.Bridge.Clear();
            r.Bridge.AddRange(bridge);
            return true;
        }

        /// <summary>
        /// The dock for a tower: an open cell next to the wall that the tower can reach, from which a straight
        /// bridge (two cells wide where the wall allows) crosses at most 5 cells of wall and lands on open ground
        /// the tower could not walk to (the other side). The nearest such spot to `near`.
        /// </summary>
        private bool PlanBridge(Regiment r, Structure st, float2 near, out float2 access, out List<int> bridge, out float2 dir)
        {
            access = 0f;
            bridge = null;
            dir = 0f;
            float best = float.MaxValue;
            var steps = new[] { new int2(1, 0), new int2(-1, 0), new int2(0, 1), new int2(0, -1) };
            foreach (int c in st.Cells)
            {
                int x = c % W, z = c / W;
                foreach (var s in steps)
                {
                    // the dock is the open cell on the far side of this wall cell, looking back along -s
                    int ax = x - s.x, az = z - s.y;
                    if (ax < 0 || az < 0 || ax >= W || az >= H || _walk[az * W + ax] == 0) continue;
                    var at = new float2(ax + 0.5f, az + 0.5f);
                    if (PathSteps(r, at) == int.MaxValue) continue;
                    float score = math.distance(at, near) + PathSteps(r, at) * 0.05f;
                    if (score >= best) continue;
                    if (!BridgeFrom(ax, az, s, r, out var cells)) continue;
                    best = score;
                    access = at;
                    bridge = cells;
                    dir = new float2(s.x, s.y);
                }
            }
            return bridge != null;
        }

        private bool BridgeFrom(int ax, int az, int2 s, Regiment r, out List<int> cells)
        {
            cells = new List<int>();
            var side = new int2(-s.y, s.x);
            for (int k = 1; k <= 6; k++)
            {
                int x = ax + s.x * k, z = az + s.y * k;
                if (x < 0 || z < 0 || x >= W || z >= H) return false;
                int c = z * W + x;
                if (_walk[c] == 1)
                {
                    // landed: worth it only if this ground was cut off from us (the inside of the walls)
                    if (k == 1) return false;
                    int st = PathSteps(r, new float2(x + 0.5f, z + 0.5f));
                    float straight = k;
                    return st == int.MaxValue || st > straight * 3f + 40f;
                }
                if (_cellHp[c] <= 0f && !IsGateCell(c)) return false; // a house, not a wall: the bridge has nowhere to go
                if (IsGateCell(c)) return false;
                cells.Add(c);
                // a second lane beside it where the wall runs on
                int sx = x + side.x, sz = z + side.y;
                if (sx >= 0 && sz >= 0 && sx < W && sz < H && _cellHp[sz * W + sx] > 0f) cells.Add(sz * W + sx);
            }
            return false;
        }

        private bool IsGateCell(int c)
        {
            foreach (var st in Structures)
                if (st.Kind == Fortification.Gate && !st.Broken)
                    foreach (int g in st.Cells)
                        if (g == c) return true;
            return false;
        }

        /// <summary>The bridge comes down: those wall cells become a way over the wall (drawn at wall height).</summary>
        private void Dock(Regiment r)
        {
            r.Docked = true;
            var st = Structures[r.SiegeOn];
            // the men crossing are up on the wall walk there: defenders standing on it bar the way and fight
            foreach (int c in r.Bridge)
            {
                if (_walk[c] == 1) continue;
                _walk[c] = 1;
                _walkManaged[c] = true;
                _bridgeHeight[c] = st.Height;
                SetBridgeCell(c, true);
            }
            _walkDirty = true;
        }

        /// <summary>The tower is moved off again: the bridge goes up (cells not knocked down stay wall).</summary>
        private void Undock(Regiment r)
        {
            if (!r.Docked) return;
            r.Docked = false;
            foreach (int c in r.Bridge)
            {
                if (_bridgeHeight[c] <= 0f || _breached[c]) continue;
                _bridgeHeight[c] = 0f;
                SetBridgeCell(c, false);
                _walk[c] = 0;
                _walkManaged[c] = false;
            }
            _walkDirty = true;
        }

        // ============================================================ each step

        private void SiegeEngines(float dt)
        {
            foreach (var r in Regiments)
            {
                if (r.Alive == 0) continue;
                if (r.Type == UnitType.SiegeTower && r.SiegeOn >= 0 && !r.Docked && r.Order == RegimentOrder.Hold &&
                    math.distance(r.Anchor, r.SiegeAccess) < 1.5f)
                    Dock(r);
                if (r.Type != UnitType.Catapult) continue;
                r.SinceShot += dt;
                if (!r.Bombarding || r.Order != RegimentOrder.Hold) continue;
                if (r.BombardRegiment >= 0)
                {
                    var e = Regiments[r.BombardRegiment];
                    if (e.Alive == 0) { r.Bombarding = false; continue; }
                    // aim at one of its men (a line along a wall has nobody at its middle)
                    if (r.Reload <= 0.05f)
                    {
                        for (int tries = 0; tries < 8; tries++)
                        {
                            int m = e.Members[_rng.NextInt(e.Members.Length)];
                            if (Alive[m] == 1) { r.BombardAt = Pos[m]; break; }
                        }
                    }
                }
                var st = UnitStats.For(r.Type);
                float d = math.distance(r.Centroid, r.BombardAt);
                if (d > st.Range) continue;
                r.TargetFacing = math.normalizesafe(r.BombardAt - r.Anchor, r.Facing);
                // the crew winds the arm: fewer hands, slower
                r.Reload -= dt * math.min(1f, r.Alive / 6f);
                if (r.Reload > 0f || r.Alive < 3) continue;
                r.Reload = st.ShootCooldown * _rng.NextFloat(0.9f, 1.15f);
                r.SinceShot = 0f;
                float spread = 0.8f + d * 0.022f;
                var land = r.BombardAt + _rng.NextFloat2Direction() * _rng.NextFloat(0f, spread);
                Stones.Add(new Stone { From = r.Anchor - r.Facing * 1.2f, To = land, T = 0f, Duration = 2f + d / 35f, Team = (byte)r.Team });
            }

            for (int k = Stones.Count - 1; k >= 0; k--)
            {
                var s = Stones[k];
                s.T += dt;
                if (s.T < s.Duration) { Stones[k] = s; continue; }
                Stones.RemoveAt(k);
                Land(s);
            }

            if (_walkDirty)
            {
                _walkDirty = false;
                BuildGateAdjacency();
                _enemyWallDist[0] = _enemyWallDist[1] = null;
                foreach (var r in Regiments)
                {
                    if (r.Alive == 0) continue;
                    SetFieldTo(r, r.Target);
                    BuildFormField(r);
                }
            }
        }

        /// <summary>A stone comes down: men around it are crushed, wall cells crack, a gate splinters.</summary>
        private void Land(Stone s)
        {
            _impactsNow.Add(s.To);
            int cx = (int)math.floor(s.To.x), cz = (int)math.floor(s.To.y);
            // men (on the walls too: merlons do not stop a stone)
            for (int dz = -2; dz <= 2; dz++)
            for (int dx = -2; dx <= 2; dx++)
            {
                int x = cx + dx, z = cz + dz;
                if (x < 0 || z < 0 || x >= W || z >= H) continue;
                for (int j = _head[z * W + x]; j >= 0; j = _next[j])
                {
                    if (Alive[j] == 0) continue;
                    float d = math.distance(Pos[j], s.To);
                    if (d >= UnitStats.StoneSplash) continue;
                    Hp[j] -= UnitStats.StoneManDamage * (1f - d / UnitStats.StoneSplash);
                    if (Hp[j] > 0f) continue;
                    Alive[j] = 0;
                    Corpses.Add((Pos[j], Team[j]));
                    Losses[Team[j]]++;
                }
            }
            // wall and tower cells
            for (int dz = -2; dz <= 2; dz++)
            for (int dx = -2; dx <= 2; dx++)
            {
                int x = cx + dx, z = cz + dz;
                if (x < 0 || z < 0 || x >= W || z >= H) continue;
                int c = z * W + x;
                if (_cellHp[c] <= 0f) continue;
                float d = math.distance(new float2(x + 0.5f, z + 0.5f), s.To);
                if (d >= 1.6f) continue;
                _cellHp[c] -= UnitStats.StoneWallDamage * (1f - d / 1.6f);
                if (_damagedSet.Add(c)) DamagedCells.Add(c); // (drawn knocked about: WarTrial.Siegeworks)
                if (_cellHp[c] <= 0f) Breach(c);
            }
            // gates
            foreach (var st in Structures)
            {
                if (st.Kind != Fortification.Gate || st.Broken || st.Team == s.Team) continue;
                bool hit = false;
                foreach (int c in st.Cells)
                    if (math.distancesq(new float2(c % W + 0.5f, c / W + 0.5f), s.To) < 1.5f * 1.5f) { hit = true; break; }
                if (!hit) continue;
                st.Hp -= UnitStats.StoneGateDamage;
                if (st.Hp <= 0f) BreakGate(st);
            }
        }

        /// <summary>A wall cell falls: rubble, open ground; whoever stood on it falls with it.</summary>
        private void Breach(int c)
        {
            WalkVersion++;
            var owner = StructureAt(c);
            if (owner != null) { WallFell(owner.Team, new float2(c % W + 0.5f, c / W + 0.5f)); _wallsDown[owner.Team]++; }
            _cellHp[c] = 0f;
            _breached[c] = true;
            WallCellGone(c);
            _bridgeHeight[c] = 0f;
            _walk[c] = 1;
            _walkManaged[c] = true;
            var at = new float2(c % W + 0.5f, c / W + 0.5f);
            for (int i = 0; i < Count; i++)
            {
                if (OnWall[i] == 0 || Alive[i] == 0) continue;
                if (math.distancesq(Pos[i], at) > 0.75f * 0.75f) continue;
                Alive[i] = 0;
                Corpses.Add((Pos[i], Team[i]));
                Losses[Team[i]]++;
            }
            _breachedNow.Add(c);
            _walkDirty = true;
        }

        // ============================================================ AI

        /// <summary>
        /// The attacker's engines: the catapult knocks the archers off the walls by the gate (or, with none there,
        /// batters the gate); the tower goes for a stretch of wall near the gate (not the gate itself) and docks.
        /// </summary>
        private void SiegeAi(int team, Structure gate)
        {
            bool towersGo = Phase(team) >= SiegePhase.Towers; // (WarSim.SiegePlan)
            foreach (var r in Regiments)
            {
                if (r.Team != team || r.Alive == 0) continue;
                if (r.Type == UnitType.Catapult)
                {
                    float range = UnitStats.For(r.Type).Range;
                    // the battering (WarSim.SiegePlan): one stretch of wall by the gate, stone after stone
                    if (Phase(team) == SiegePhase.Bombard && gate != null && BatterPoint(team, gate, r, out var batter))
                    {
                        bool on = r.Bombarding && r.BombardRegiment < 0 && math.distance(r.BombardAt, batter) < 2f;
                        if (!on && r.Order != RegimentOrder.Move && CmdCan(r, batter) && OrderBombard(r, batter)) CmdUse(r, batter);
                        continue;
                    }
                    // keep throwing at what it is throwing at while that still makes sense (no running about)
                    if (r.Bombarding)
                    {
                        bool keep;
                        if (r.BombardRegiment >= 0)
                        {
                            var cur = Regiments[r.BombardRegiment];
                            keep = cur.Alive > 0 && math.distance(cur.Centroid, r.Centroid) < range && !OursNear(team, cur.Centroid, 6f);
                            // men on the wall by the gate stay the target until they are down
                            if (keep && gate != null && !cur.Climbed && EnemyNear(team, gate.Center, 50f, true) != null) keep = false;
                        }
                        else keep = gate != null && math.distance(r.BombardAt, gate.Center) < 2f;
                        if (keep || r.Order == RegimentOrder.Move) continue;
                    }
                    // a new target: the archers on the walls by the gate; else the gate; once through, the nearest
                    // enemy already in range that is not mixed up with our own men
                    Regiment target = gate != null ? EnemyNear(team, gate.Center, 50f, true) : null;
                    if (target == null && gate == null)
                    {
                        var e = NearestEnemy(r);
                        if (e != null && math.distance(e.Centroid, r.Centroid) < range && !OursNear(team, e.Centroid, 6f)) target = e;
                    }
                    if (target != null) { if (CmdCanOn(r, target.Id) && OrderBombardRegiment(r, target.Id)) CmdUseOn(r, target.Id); }
                    else if (gate != null) { if (CmdCan(r, gate.Center) && OrderBombard(r, gate.Center)) CmdUse(r, gate.Center); }
                    else r.Bombarding = false;
                    continue;
                }
                if (r.Type != UnitType.SiegeTower || r.Docked || r.SiegeOn >= 0 || gate == null || !towersGo) continue;
                // a spot on the enemy's wall 12..50 cells from the gate (not the gate itself), nearest the tower first
                var spots = new List<(Structure st, float2 at, float d)>();
                foreach (var st in Structures)
                {
                    if (st.Team == team || st.Kind == Fortification.Gate) continue;
                    float bestD = float.MaxValue;
                    float2 bestAt = 0f;
                    foreach (int c in st.Cells)
                    {
                        var p = new float2(c % W + 0.5f, c / W + 0.5f);
                        float dg = math.distance(p, gate.Center);
                        if (dg < 12f || dg > 50f) continue;
                        float d = math.distance(p, r.Centroid);
                        if (d < bestD) { bestD = d; bestAt = p; }
                    }
                    if (bestD < float.MaxValue) spots.Add((st, bestAt, bestD));
                }
                spots.Sort((a, b) => a.d.CompareTo(b.d));
                if (spots.Count == 0 || !CmdCan(r, spots[0].at)) continue;
                foreach (var sp in spots)
                    if (OrderSiegeTower(r, sp.st, sp.at)) { CmdUse(r, spots[0].at); break; }
            }
        }

        /// <summary>Any of this side's men within dist of p (a catapult will not throw into its own).</summary>
        private bool OursNear(int team, float2 p, float dist)
        {
            foreach (var r in Regiments)
                if (r.Team == team && r.Alive > 0 && !UnitStats.IsEngine(r.Type) && math.distance(r.Centroid, p) < dist) return true;
            return false;
        }
    }
}
