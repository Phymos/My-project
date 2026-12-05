using System.Collections.Generic;
using HordeSimulator.Map;
using Unity.Collections;
using Unity.Mathematics;

namespace HordeSimulator.War
{
    /// <summary>
    /// The wall walk as a second level of the battlefield. Men on the walls (and on a siege tower's bridge) are
    /// "up": they push and fight only men who are up too, and walk only along the wall cells; men on the ground
    /// only meet men on the ground. A regiment sent to a wall climbs the nearest stairs to the spot clicked and
    /// spreads along the wall walk around it (into the next stretches and towers when one is too short);
    /// several regiments can share a wall. Gaps left by the dead close up towards the middle of their stretch.
    /// </summary>
    public partial class WarSim
    {
        private NativeArray<byte> _wallWalk;   // per cell: on top of a wall / tower / gate, or a tower's bridge (walkable up there)
        private NativeArray<byte> _bridgeCell; // per cell: a siege tower's bridge (men on the ground here are up)
        private float[] _cellHeight;           // per cell: height of the wall top (for drawing)
        private float _reflowTimer;

        /// <summary>Height of the wall top at p (0 if no wall there).</summary>
        public float WallHeight(float2 p)
        {
            int x = (int)math.floor(p.x), z = (int)math.floor(p.y);
            if (_cellHeight == null || x < 0 || z < 0 || x >= W || z >= H) return 0f;
            return _cellHeight[z * W + x];
        }

        private void BuildWallState()
        {
            _wallWalk = new NativeArray<byte>(W * H, Allocator.Persistent);
            _bridgeCell = new NativeArray<byte>(W * H, Allocator.Persistent);
            _cellHeight = new float[W * H];
            foreach (var st in Structures)
            {
                st.SlotOwner = new int[st.Slots.Length];
                for (int k = 0; k < st.SlotOwner.Length; k++) st.SlotOwner[k] = -1;
                foreach (int c in st.Cells)
                {
                    _wallWalk[c] = 1;
                    _cellHeight[c] = st.Height;
                }
            }
        }

        private void DisposeWallState()
        {
            if (_wallWalk.IsCreated) _wallWalk.Dispose();
            if (_bridgeCell.IsCreated) _bridgeCell.Dispose();
            DisposeStairs();
        }

        /// <summary>Free places on top of this structure.</summary>
        public int FreeSlots(Structure st)
        {
            int n = 0;
            for (int k = 0; k < st.Slots.Length; k++)
                if (st.SlotOwner[k] < 0 && _wallWalk[CellOf(st.Slots[k])] == 1) n++;
            return n;
        }

        private int CellOf(float2 p)
        {
            int x = math.clamp((int)math.floor(p.x), 0, W - 1), z = math.clamp((int)math.floor(p.y), 0, H - 1);
            return z * W + x;
        }

        /// <summary>
        /// Up on the wall at `at` (a point on or by it; the structure's middle if not given): march to the stairs
        /// nearest that spot, climb, and line the wall walk around it. False if there is no way up.
        /// </summary>
        public bool OrderGarrison(Regiment r, Structure st, float2? at = null)
        {
            if (st == null || st.Kind == Fortification.Gate || UnitStats.IsEngine(r.Type) || r.Routing) return false; // any wall: the enemy's too, by its stairs on the town side
            var spot = at ?? st.Center;
            if (FreeSlotsNear(r.Team, spot, 30f) == 0) return false;
            // up there already and this stretch is along the wall walk from it: they walk over to it
            if (r.Climbed && r.Stair >= 0 && r.GarrisonOn >= 0 && WallLinked(Stairs[r.Stair].Struct, st.Id))
            {
                ReleaseSlots(r);
                if (Structures[r.GarrisonOn].Garrison == r.Id) Structures[r.GarrisonOn].Garrison = -1;
                r.GarrisonOn = st.Id;
                r.WallAt = spot;
                st.Garrison = r.Id;
                ClimbByStair(r);
                return true;
            }
            LeaveWall(r);
            bool insideOnly = TownSide != null && (st.Team != r.Team || InTown(r.Anchor));
            int steps = int.MaxValue, stair = Stairs.Count > 0 ? PickStair(r, st, spot, insideOnly, out steps) : -1;
            float2 access;
            if (stair >= 0 && steps < math.distance(r.Centroid, Stairs[stair].Foot) * 1.6f + 30f) access = Stairs[stair].Foot;
            else
            {
                stair = -1; // no flight near: up wherever they can, at once (maps without them)
                if (!TryStairs(r, st, spot, out access)) return false;
            }
            OrderMove(r, access, math.normalizesafe(Outward(spot, access, st.Center - access), r.Facing), -1, true);
            r.Stair = stair;
            r.GarrisonOn = st.Id;
            r.WallAt = spot;
            st.Garrison = r.Id;
            return true;
        }

        private int FreeSlotsNear(int team, float2 at, float radius)
        {
            int n = 0;
            foreach (var st in Structures)
            {
                if (st.Kind == Fortification.Gate) continue;
                for (int k = 0; k < st.Slots.Length; k++)
                    if (st.SlotOwner[k] < 0 && _wallWalk[CellOf(st.Slots[k])] == 1 && math.distancesq(st.Slots[k], at) < radius * radius) n++;
            }
            return n;
        }

        /// <summary>
        /// The stairs: an open cell within 4 cells of the structure, reached by the shortest walk plus the distance
        /// from it to the spot on the wall (so a long wall is climbed near where the player pointed), as long as the
        /// walk is not a detour round the town.
        /// </summary>
        public bool TryStairs(Regiment r, Structure st, float2 near, out float2 at)
        {
            at = 0f;
            float best = float.MaxValue;
            int bestSteps = int.MaxValue;
            const int R = 4;
            // stairs inside the walls for the enemy's wall, and for our own when we are inside: the men of the
            // town do not go out through a gate to climb their wall from the field side
            bool insideOnly = TownSide != null && (st.Team != r.Team || InTown(r.Anchor));
            foreach (int c in st.Cells)
            {
                int x = c % W, z = c / W;
                var cp = new float2(x + 0.5f, z + 0.5f);
                float toSpot = math.distance(cp, near);
                if (toSpot > 25f) continue;
                for (int dz = -R; dz <= R; dz++)
                for (int dx = -R; dx <= R; dx++)
                {
                    int nx = x + dx, nz = z + dz;
                    if (nx < 0 || nz < 0 || nx >= W || nz >= H) continue;
                    int n = nz * W + nx;
                    if (_walk[n] == 0 || _bridgeCell[n] == 1) continue;
                    if (insideOnly && !TownSide[n]) continue;
                    int f = _form[r.Id * W * H + n];
                    if (f == int.MaxValue) continue; // no way there (adding to it would overflow)
                    float score = f + math.abs(dx) + math.abs(dz) + toSpot * 2f;
                    if (score < best) { best = score; bestSteps = f; at = new float2(nx + 0.5f, nz + 0.5f); }
                }
            }
            if (bestSteps == int.MaxValue) return false;
            return bestSteps < math.distance(r.Centroid, at) * 1.6f + 30f;
        }

        public bool TryStairs(Regiment r, Structure st, out float2 at) => TryStairs(r, st, st.Center, out at);

        /// <summary>
        /// Up they go: the free places on the wall walk nearest the chosen spot (on any of our walls and towers
        /// around it), the nearest for the men nearest the front. The rest wait at the foot of the stairs.
        /// </summary>
        private void Climb(Regiment r, Structure st, bool instant = false)
        {
            if (!instant && r.Stair >= 0 && r.Stair < Stairs.Count) { ClimbByStair(r); return; }
            var free = new List<(Structure s, int k, float d)>();
            foreach (var s in Structures)
            {
                if (s.Kind == Fortification.Gate) continue;
                for (int k = 0; k < s.Slots.Length; k++)
                {
                    if (s.SlotOwner[k] >= 0 || _wallWalk[CellOf(s.Slots[k])] == 0) continue;
                    float d = math.distance(s.Slots[k], r.WallAt);
                    if (d < 45f) free.Add((s, k, d));
                }
            }
            free.Sort((a, b) => a.d.CompareTo(b.d));
            int q = 0;
            foreach (int i in _slotOrder[r.Id])
            {
                if (Alive[i] == 0) continue;
                if (q >= free.Count) break;
                var (s, k, _) = free[q++];
                s.SlotOwner[k] = r.Id;
                Pos[i] = Slot[i] = s.Slots[k];
                Vel[i] = 0f;
                OnWall[i] = 1;
                Free[i] = 0;
            }
            r.Climbed = true;
            r.Facing = r.TargetFacing = Outward(r.WallAt, r.Anchor, r.Facing);
        }

        /// <summary>
        /// Facing out over the wall at `at`: square to the wall's run there (the wall cells around it), on the
        /// side away from `inside` (the stairs).
        /// </summary>
        private float2 Outward(float2 at, float2 inside, float2 fallback)
        {
            // the run of the wall: the spread of wall cells within 3 cells (a 2x2 scatter matrix, its main axis)
            float sxx = 0f, sxz = 0f, szz = 0f;
            int cx = (int)math.floor(at.x), cz = (int)math.floor(at.y);
            for (int dz = -3; dz <= 3; dz++)
            for (int dx = -3; dx <= 3; dx++)
            {
                int x = cx + dx, z = cz + dz;
                if (x < 0 || z < 0 || x >= W || z >= H || _wallWalk[z * W + x] == 0) continue;
                sxx += dx * dx;
                sxz += dx * dz;
                szz += dz * dz;
            }
            float ang = 0.5f * math.atan2(2f * sxz, sxx - szz);
            var run = new float2(math.cos(ang), math.sin(ang));
            var normal = new float2(-run.y, run.x);
            var away = at - inside;
            if (math.lengthsq(away) < 1e-6f) return fallback;
            return math.dot(normal, away) >= 0f ? normal : -normal;
        }

        /// <summary>Down from the wall to the access point (any new order does this first).</summary>
        private void LeaveWall(Regiment r)
        {
            if (r.GarrisonOn < 0) return;
            var st = Structures[r.GarrisonOn];
            if (r.Climbed && !DescendByStairs(r))
            {
                var access = r.Anchor; // they climbed from where the regiment stands
                // up on the enemy's wall (off a tower's bridge, or up his stairs): down his stairs into the town.
                // Our own wall climbed from outside somehow (a watch posted over a gate): down on the town side too
                if (TownSide != null && (st.Team != r.Team || !InTown(r.Anchor)) && TownStairs(r.WallAt, out var down))
                {
                    access = down;
                    r.Anchor = down;
                }
                foreach (int i in r.Members)
                {
                    if (OnWall[i] == 0) continue;
                    OnWall[i] = 0;
                    Pos[i] = access + _rng.NextFloat2(-0.4f, 0.4f);
                    if (!Walkable(Pos[i])) Pos[i] = access;
                }
            }
            ReleaseSlots(r);
            _upQueue.Remove(r.Id);
            if (st.Garrison == r.Id) st.Garrison = -1;
            r.GarrisonOn = -1;
            r.Climbed = false;
        }

        /// <summary>Inside the town's walls (false without walls).</summary>
        public bool InTown(float2 p)
        {
            if (TownSide == null) return false;
            int x = (int)math.floor(p.x), z = (int)math.floor(p.y);
            return x >= 0 && z >= 0 && x < W && z < H && TownSide[z * W + x];
        }

        /// <summary>The open ground inside the town nearest p (p itself if it is; SnapWalkable without walls).</summary>
        public float2 SnapInTown(float2 p)
        {
            if (TownSide == null) return SnapWalkable(p);
            if (Walkable(p) && InTown(p)) return p;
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
                    if (x < 0 || z < 0 || x >= W || z >= H) continue;
                    // (Walkable, not _walk: this is used while setting up, before Build)
                    if (!Walkable(x, z) || !TownSide[z * W + x]) continue;
                    float d = dx * dx + dz * dz;
                    if (d < best) { best = d; at = new float2(x + 0.5f, z + 0.5f); }
                }
                if (best < float.MaxValue) return at;
            }
            return SnapWalkable(p);
        }

        /// <summary>The open ground inside the town nearest a spot on the wall (the foot of its stairs there).</summary>
        private bool TownStairs(float2 at, out float2 down)
        {
            down = at;
            int cx = (int)math.floor(at.x), cz = (int)math.floor(at.y);
            for (int rad = 1; rad <= 8; rad++)
            {
                float best = float.MaxValue;
                for (int dz = -rad; dz <= rad; dz++)
                for (int dx = -rad; dx <= rad; dx++)
                {
                    if (math.abs(dx) != rad && math.abs(dz) != rad) continue;
                    int x = cx + dx, z = cz + dz;
                    if (x < 0 || z < 0 || x >= W || z >= H) continue;
                    int c = z * W + x;
                    if (_walk[c] == 0 || _bridgeCell[c] == 1 || !TownSide[c]) continue;
                    float d = dx * dx + dz * dz;
                    if (d < best) { best = d; down = new float2(x + 0.5f, z + 0.5f); }
                }
                if (best < float.MaxValue) return true;
            }
            return false;
        }

        private void ReleaseSlots(Regiment r)
        {
            foreach (var s in Structures)
                for (int k = 0; k < s.SlotOwner.Length; k++)
                    if (s.SlotOwner[k] == r.Id) s.SlotOwner[k] = -1;
        }

        /// <summary>
        /// Once a second: a regiment on the wall closes its ranks. Its living men take the places nearest the
        /// middle of its stretch (the nearest man to each), the places of the dead are given up.
        /// </summary>
        private void ReflowWalls(float dt)
        {
            if ((_reflowTimer -= dt) > 0f) return;
            _reflowTimer = 1f;
            foreach (var r in Regiments)
            {
                if (!r.Climbed || r.Alive == 0 || StillClimbing(r)) continue;
                var owned = new List<(Structure s, int k)>();
                foreach (var s in Structures)
                    for (int k = 0; k < s.SlotOwner.Length; k++)
                        if (s.SlotOwner[k] == r.Id) owned.Add((s, k));
                var men = new List<int>();
                foreach (int i in r.Members) if (Alive[i] == 1 && OnWall[i] == 1) men.Add(i);
                // slots knocked down by stones are lost; keep the ones nearest the middle
                owned.RemoveAll(o => { bool gone = _wallWalk[CellOf(o.s.Slots[o.k])] == 0; if (gone) o.s.SlotOwner[o.k] = -1; return gone; });
                if (owned.Count <= men.Count) continue;
                owned.Sort((a, b) => math.distancesq(a.s.Slots[a.k], r.WallAt).CompareTo(math.distancesq(b.s.Slots[b.k], r.WallAt)));
                for (int q = men.Count; q < owned.Count; q++) owned[q].s.SlotOwner[owned[q].k] = -1;
                owned.RemoveRange(men.Count, owned.Count - men.Count);
                // each kept place to the nearest man still without one
                var taken = new bool[men.Count];
                foreach (var (s, k) in owned)
                {
                    int best = -1;
                    float bd = float.MaxValue;
                    for (int m = 0; m < men.Count; m++)
                    {
                        if (taken[m]) continue;
                        float d = math.distancesq(Pos[men[m]], s.Slots[k]);
                        if (d < bd) { bd = d; best = m; }
                    }
                    if (best < 0) break;
                    taken[best] = true;
                    Slot[men[best]] = s.Slots[k];
                }
            }
        }

        /// <summary>A cell becomes (or stops being) a way over the wall: a tower's bridge.</summary>
        private void SetBridgeCell(int c, bool on)
        {
            _bridgeCell[c] = (byte)(on ? 1 : 0);
            if (on) _wallWalk[c] = 1;
        }

        /// <summary>A wall cell knocked down: nobody walks on top of it any more.</summary>
        private void WallCellGone(int c)
        {
            _wallWalk[c] = 0;
            _bridgeCell[c] = 0;
            _wallGraphDirty = true;
            _cellHeight[c] = 0f;
        }
    }
}
