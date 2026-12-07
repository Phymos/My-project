using HordeSimulator.Map;
using Unity.Mathematics;

namespace HordeSimulator.War
{
    /// <summary>
    /// What each side can see (2026-12-07, Yavuz: "more strategy": the fog of war, so a feint can work and the
    /// town has to watch). A side sees an enemy regiment when one of its own regiments, or one of its towers and
    /// gatehouses (the watchmen in them), has a line of sight to one of its men within range. Houses and standing
    /// walls block sight on the ground; from the wall walk and the towers one looks over the roofs. Men who touch
    /// are always seen. Where an enemy was last seen is remembered. With Fog off (the default: tests) everyone
    /// sees everything. Both the player's view and the AI go by it: the AI knows no more than a player would.
    /// Deterministic: battle time and positions only.
    /// </summary>
    public partial class WarSim
    {
        /// <summary>On: each side sees only what it can see (the battle). Off: everything is seen (tests).</summary>
        public bool Fog;
        /// <summary>Cells that block sight on the ground (houses); walls and towers are added from the structures.
        /// Null: only the walls block it.</summary>
        public bool[] Opaque;

        /// <summary>Woods (cells): men in them are seen only from near by, and a wood blocks sight on the ground.
        /// Null: no woods.</summary>
        public bool[] Cover;

        /// <summary>
        /// Sight (cells; a cell is 2.5 m): from the ground (a crowd on open ground, in daylight); from the wall walk,
        /// a tower or a gatehouse (its watchmen) over the roofs; men up on a wall stand against the sky and are
        /// seen this far from anywhere; men in a wood only this near; men this near always.
        /// </summary>
        public const float SightGround = 90f, SightHigh = 200f, SightSkyline = 180f, SightCover = 14f, SightTouch = 6f;
        /// <summary>Cells of wood a look on the ground goes through before it sees nothing more.</summary>
        private const int CoverDepth = 12; // (about SightCover: in a wood one sees as far as one is seen)
        /// <summary>The longest look so far (ms; dev).</summary>
        public double VisionMsMax;
        /// <summary>Seconds between a side's looks.</summary>
        private const float SightEvery = 0.5f;
        /// <summary>Points of a regiment looked from and looked at: its middle and its outermost men (front, back, left, right).</summary>
        private const int Outline = 5;

        private bool[][] _seen = { new bool[0], new bool[0] };
        private float2[][] _lastSeenAt = { new float2[0], new float2[0] };
        private float[][] _lastSeenTime = { new float[0], new float[0] };
        private float _sightTimer;
        private int[] _sightStruct;          // per cell: the structure on it (-1: none)
        private readonly System.Collections.Generic.List<(float2 p, float range, bool high)> _eyes =
            new System.Collections.Generic.List<(float2, float, bool)>();
        private float2[] _outline = new float2[0]; // Outline points per regiment, made at each look

        /// <summary>Does the side see this regiment now? (Its own: always.)</summary>
        public bool Sees(int team, Regiment e) =>
            !Fog || e.Team == team || (e.Id < _seen[team].Length && _seen[team][e.Id]);

        /// <summary>Hidden from the side (the AI's queries skip such regiments).</summary>
        private bool Hidden(int team, Regiment e) => Fog && e.Team != team && !(e.Id < _seen[team].Length && _seen[team][e.Id]);

        /// <summary>Where and when the side last saw this enemy regiment; false if never.</summary>
        public bool LastSeen(int team, Regiment e, out float2 at, out float when)
        {
            at = 0f;
            when = -1f;
            if (e.Id >= _lastSeenTime[team].Length || _lastSeenTime[team][e.Id] < 0f) return false;
            at = _lastSeenAt[team][e.Id];
            when = _lastSeenTime[team][e.Id];
            return true;
        }

        private void StepVision(float dt)
        {
            if (!Fog) return;
            _sightTimer -= dt;
            if (_sightTimer > 0f) return;
            // each side looks every SightEvery, the two half a look apart (the work split over two frames)
            _sightTimer = SightEvery * 0.5f;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            Look(_sightTurn);
            _sightTurn ^= 1;
            VisionMsMax = System.Math.Max(VisionMsMax, sw.Elapsed.TotalMilliseconds);
        }

        private int _sightTurn;

        /// <summary>Both sides (or one) look about now.</summary>
        public void Look(int only = -1)
        {
            if (_sightStruct == null)
            {
                _sightStruct = new int[W * H];
                for (int c = 0; c < _sightStruct.Length; c++) _sightStruct[c] = -1;
                foreach (var st in Structures) foreach (int c in st.Cells) _sightStruct[c] = st.Id;
            }
            int n = Regiments.Count;
            for (int t = 0; t < 2; t++)
            {
                if (only >= 0 && t != only) continue;
                if (_seen[t].Length < n)
                {
                    int old = _seen[t].Length;
                    System.Array.Resize(ref _seen[t], n);
                    System.Array.Resize(ref _lastSeenAt[t], n);
                    System.Array.Resize(ref _lastSeenTime[t], n);
                    for (int k = old; k < n; k++) _lastSeenTime[t][k] = -1f;
                }
                LookFor(t);
            }
        }

        /// <summary>Each regiment's middle and outermost men now.</summary>
        private void Outlines()
        {
            int n = Regiments.Count;
            if (_outline.Length < n * Outline) _outline = new float2[n * Outline * 2];
            foreach (var r in Regiments)
            {
                if (r.Alive == 0) continue;
                var c = r.Centroid;
                var f = math.normalizesafe(r.Facing, new float2(0f, 1f));
                var right = new float2(f.y, -f.x);
                float fMax = float.MinValue, fMin = float.MaxValue, rMax = float.MinValue, rMin = float.MaxValue;
                float2 front = c, back = c, lft = c, rgt = c;
                foreach (int i in r.Members)
                {
                    if (Alive[i] == 0) continue;
                    var d = Pos[i] - c;
                    float a = math.dot(d, f), b = math.dot(d, right);
                    if (a > fMax) { fMax = a; front = Pos[i]; }
                    if (a < fMin) { fMin = a; back = Pos[i]; }
                    if (b > rMax) { rMax = b; rgt = Pos[i]; }
                    if (b < rMin) { rMin = b; lft = Pos[i]; }
                }
                int o = r.Id * Outline;
                _outline[o] = c;
                _outline[o + 1] = front;
                _outline[o + 2] = back;
                _outline[o + 3] = lft;
                _outline[o + 4] = rgt;
            }
        }

        private void LookFor(int team)
        {
            Outlines();
            // the eyes: each regiment's middle and outermost men, and the towers and gatehouses (their watch)
            _eyes.Clear();
            foreach (var r in Regiments)
            {
                if (r.Team != team || r.Alive == 0) continue;
                bool high = r.Climbed;
                float range = high ? SightHigh : SightGround;
                for (int k = 0; k < Outline; k++) _eyes.Add((_outline[r.Id * Outline + k], range, high));
            }
            foreach (var st in Structures)
                if (st.Team == team && (st.Kind == Fortification.Tower || st.Kind == Fortification.Gate) && !st.Broken)
                    _eyes.Add((st.Center, SightHigh, true));

            var seen = _seen[team];
            foreach (var e in Regiments)
            {
                if (e.Team == team) continue;
                bool now = e.Alive > 0 && Seen(team, e);
                seen[e.Id] = now;
                if (now)
                {
                    _lastSeenAt[team][e.Id] = e.Centroid;
                    _lastSeenTime[team][e.Id] = Time;
                }
            }
        }

        /// <summary>Does any eye of the side see a point of e?</summary>
        private bool Seen(int team, Regiment e)
        {
            var c = e.Centroid;
            int o = e.Id * Outline;
            float spread = 0f; // how far its men stand from its middle (the regiment is a crowd, not a point)
            for (int k = 1; k < Outline; k++) spread = math.max(spread, math.distance(_outline[o + k], c));
            foreach (var eye in _eyes)
            {
                float reach = math.max(eye.range, e.Climbed ? SightSkyline : 0f) + spread;
                if (math.distancesq(eye.p, c) > reach * reach) continue;
                for (int k = 0; k < Outline; k++)
                {
                    var p = _outline[o + k];
                    float d = math.distance(eye.p, p);
                    if (d <= SightTouch) return true;
                    if (e.Climbed)
                    {
                        if (d <= math.max(SightSkyline, eye.range)) return true; // against the sky
                        continue;
                    }
                    if (d > eye.range) continue;
                    if (Cover != null && d > SightCover && Cover[CellOf(p)]) continue; // in the wood
                    if (eye.high || SightLine(eye.p, p)) return true;
                }
            }
            return false;
        }

        /// <summary>Nothing standing between a and b at eye height: no house, no wall or tower still up, no shut
        /// gate, no more than a few cells of wood.</summary>
        private bool SightLine(float2 a, float2 b)
        {
            float len = math.distance(a, b);
            var d = (b - a) / math.max(len, 1e-4f);
            int wood = 0;
            for (float t = 1.5f; t < len - 1.5f; t += 1f)
            {
                var p = a + d * t;
                int x = (int)math.floor(p.x), z = (int)math.floor(p.y);
                if (x < 0 || z < 0 || x >= W || z >= H) return false;
                int c = z * W + x;
                if (Blocks(c)) return false;
                if (Cover != null && Cover[c] && ++wood > CoverDepth) return false;
            }
            return true;
        }

        /// <summary>A house, a wall or tower still up, or a shut gate on this cell.</summary>
        private bool Blocks(int c)
        {
            if (Opaque != null && Opaque[c]) return true;
            int s = _sightStruct[c];
            if (s < 0 || IsBreached(c)) return false;
            var st = Structures[s];
            return !(st.Kind == Fortification.Gate && (st.Broken || st.OpenFrac > 0.5f));
        }

        /// <summary>
        /// For the screen: the ground the side sees now, in blocks of `block` cells (1 seen, 0 not), the same rules
        /// as for seeing men: from the ground rays out from each regiment's middle and front until a house, a wall
        /// or deep wood stops them; from the wall walk, the towers and the gatehouses all round over the roofs.
        /// In a wood only the near ground is seen. map: ((W+block-1)/block)^2 bytes.
        /// </summary>
        public void SightMap(int team, byte[] map, int block)
        {
            System.Array.Clear(map, 0, map.Length);
            if (_sightStruct == null) Look(team);
            int mw = (W + block - 1) / block;
            // what blocks a look on each cell now, and the woods per square: looked up, not worked out, in the loops
            if (_blockNow == null || _blockNow.Length != W * H) _blockNow = new byte[W * H];
            if (Opaque != null) for (int c = 0; c < _blockNow.Length; c++) _blockNow[c] = Opaque[c] ? (byte)1 : (byte)0;
            else System.Array.Clear(_blockNow, 0, _blockNow.Length);
            foreach (var st in Structures)
            {
                bool open = st.Kind == Fortification.Gate && (st.Broken || st.OpenFrac > 0.5f);
                foreach (int c in st.Cells) if (!open && !IsBreached(c)) _blockNow[c] = 1;
            }
            if (Cover != null && (_coverSq == null || _coverSq.Length != map.Length || _coverBlock != block))
            {
                _coverBlock = block;
                _coverSq = new bool[map.Length];
                for (int bz = 0; bz < mw; bz++)
                for (int bx = 0; bx < mw; bx++)
                {
                    int x = math.min(bx * block + block / 2, W - 1), z = math.min(bz * block + block / 2, H - 1);
                    _coverSq[bz * mw + bx] = Cover[z * W + x];
                }
            }
            Outlines();
            foreach (var r in Regiments)
            {
                if (r.Team != team || r.Alive == 0) continue;
                if (r.Climbed) { MarkAround(map, mw, block, r.Centroid, SightHigh); continue; }
                MarkRays(map, mw, block, _outline[r.Id * Outline], SightGround); // its middle
                if (math.distance(_outline[r.Id * Outline + 1], r.Centroid) > 6f) // and its front, if it is a long way ahead
                    MarkRays(map, mw, block, _outline[r.Id * Outline + 1], SightGround);
            }
            foreach (var st in Structures)
                if (st.Team == team && (st.Kind == Fortification.Tower || st.Kind == Fortification.Gate) && !st.Broken)
                    MarkAround(map, mw, block, st.Center, SightHigh);
        }

        private byte[] _blockNow;
        private bool[] _coverSq;
        private int _coverBlock;

        /// <summary>All round over the roofs (a high eye): the woods hide their ground beyond SightCover.</summary>
        private void MarkAround(byte[] map, int mw, int block, float2 p, float range)
        {
            float cx = p.x / block, cz = p.y / block, rb = range / block, near2 = SightCover * SightCover / (block * block);
            int b0z = math.max(0, (int)(cz - rb)), b1z = math.min(mw - 1, (int)(cz + rb));
            for (int bz = b0z; bz <= b1z; bz++)
            {
                float dz = bz + 0.5f - cz;
                float half = rb * rb - dz * dz;
                if (half < 0f) continue;
                half = math.sqrt(half);
                int b0x = math.max(0, (int)(cx - half)), b1x = math.min(mw - 1, (int)(cx + half));
                int row = bz * mw;
                if (_coverSq == null || Cover == null)
                {
                    for (int bx = b0x; bx <= b1x; bx++) map[row + bx] = 1;
                    continue;
                }
                for (int bx = b0x; bx <= b1x; bx++)
                {
                    if (!_coverSq[row + bx]) { map[row + bx] = 1; continue; }
                    float dx = bx + 0.5f - cx;
                    if (dx * dx + dz * dz <= near2) map[row + bx] = 1;
                }
            }
        }

        /// <summary>Rays out over the ground (an eye on it) until a house, a wall or deep wood stops each.</summary>
        private void MarkRays(byte[] map, int mw, int block, float2 p, float range)
        {
            int rays = math.max(64, (int)(2f * math.PI * range / block));
            int steps = (int)range;
            var blocks = _blockNow;
            var cover = Cover;
            for (int k = 0; k < rays; k++)
            {
                float a = 2f * math.PI * k / rays;
                float dx = math.cos(a), dz = math.sin(a);
                int wood = 0;
                for (int t = 0; t <= steps; t++)
                {
                    float qx = p.x + dx * t, qz = p.y + dz * t;
                    if (qx < 0f || qz < 0f) break;
                    int x = (int)qx, z = (int)qz;
                    if (x >= W || z >= H) break;
                    int c = z * W + x;
                    bool inWood = cover != null && cover[c];
                    if (!inWood || t <= SightCover) map[(z / block) * mw + x / block] = 1; // a wall's face is seen
                    if (t > 1 && blocks[c] != 0) break;
                    if (inWood && ++wood > CoverDepth) break;
                }
            }
        }
    }
}
