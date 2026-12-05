using Unity.Mathematics;

namespace HordeSimulator.War
{
    /// <summary>
    /// A regiment that has arrived settles down (2026-12-05, Yavuz): once a good part of it (SettleShare) stands
    /// in its places, the men stay where they are, and a man who cannot get to his place (a house corner, a
    /// friend in the way) stops near it and faces the way the regiment faces, instead of shoving about for ever.
    /// The places are kept (no re-sorting of who stands where) until the regiment moves, turns, fights or loses
    /// a good share of its men; then it forms up afresh. Deterministic: regiments in order, no randomness.
    /// </summary>
    public partial class WarSim
    {
        /// <summary>Share of the men in their places at which the regiment settles.</summary>
        private const float SettleShare = 0.3f;
        /// <summary>In his place: this near it (cells).</summary>
        private const float InPlace = 0.6f;
        /// <summary>A man getting no nearer his place stops where he is if he is this near it (cells); farther, he keeps going.</summary>
        private const float SettleReach = 8f;
        /// <summary>How often the men are looked at (s).</summary>
        private const float SettleEvery = 0.5f;

        private byte[] _settled;      // per man: he stays where he stands (his slot follows him)
        private float[] _lastGap;     // per man: how far from his place at the last look
        private bool[] _regSettled;   // per regiment: it has settled
        private float2[] _settleAt, _settleFace;
        private int[] _settleAlive;
        private float[] _settleTimer;

        /// <summary>The man stays where he stands (the regiment has settled).</summary>
        private bool Settled(Regiment r, int i) => _regSettled != null && _regSettled[r.Id] && _settled[i] == 1;

        private void Unsettle(Regiment r)
        {
            if (_regSettled == null || !_regSettled[r.Id]) return;
            _regSettled[r.Id] = false;
            foreach (int i in r.Members) _settled[i] = 0;
        }

        private void SettleStep(Regiment r, float dt)
        {
            if (_settled == null || _settled.Length < Count)
            {
                _settled = new byte[Count];
                _lastGap = new float[Count];
                _regSettled = new bool[_capacity];
                _settleAt = new float2[_capacity];
                _settleFace = new float2[_capacity];
                _settleAlive = new int[_capacity];
                _settleTimer = new float[_capacity];
            }
            int id = r.Id;
            // (not on, or on the way up, a wall or a tower: the men climbing are not stuck)
            bool still = r.Order == RegimentOrder.Hold && !r.Engaged && !r.Broken && !r.Routing && !r.Snake &&
                         r.GarrisonOn < 0 && !r.Climbed && r.BoardTower < 0 && !UnitStats.IsEngine(r.Type) &&
                         math.dot(r.Facing, r.TargetFacing) > 0.995f;
            // it moved, turned, fought or lost men: form up afresh
            if (!still || math.distancesq(r.Anchor, _settleAt[id]) > 0.3f * 0.3f ||
                math.dot(r.Facing, _settleFace[id]) < 0.995f || r.Alive < _settleAlive[id] * 0.95f)
            {
                Unsettle(r);
                _settleAt[id] = r.Anchor;
                _settleFace[id] = r.Facing;
                _settleAlive[id] = r.Alive;
                _settleTimer[id] = SettleEvery;
                foreach (int i in r.Members) _lastGap[i] = float.MaxValue;
                if (!still) return;
            }
            if ((_settleTimer[id] -= dt) > 0f) return;
            _settleTimer[id] = SettleEvery;

            if (!_regSettled[id])
            {
                int men = 0, placed = 0;
                foreach (int i in r.Members)
                {
                    if (Alive[i] == 0 || OnWall[i] == 1) continue;
                    men++;
                    if (math.distancesq(Pos[i], Slot[i]) < InPlace * InPlace) placed++;
                }
                if (men == 0 || placed < SettleShare * men)
                {
                    foreach (int i in r.Members) if (Alive[i] == 1) _lastGap[i] = math.distance(Pos[i], Slot[i]);
                    return;
                }
                _regSettled[id] = true;
                _settleAlive[id] = r.Alive;
            }
            foreach (int i in r.Members)
            {
                if (Alive[i] == 0 || OnWall[i] == 1) continue;
                if (_settled[i] == 1)
                {
                    // shouldered aside a little: he stands where he was pushed, not back and forth
                    if (math.distancesq(Pos[i], Slot[i]) > 0.15f * 0.15f && Walkable(Pos[i])) Slot[i] = Pos[i];
                    continue;
                }
                float gap = math.distance(Pos[i], Slot[i]);
                bool there = gap < InPlace;
                bool stuck = gap < SettleReach && gap > _lastGap[i] - 0.15f; // no nearer in half a second
                _lastGap[i] = gap;
                if (!there && !stuck) continue;
                if (!there && !Walkable(Pos[i])) continue;
                _settled[i] = 1;
                if (!there) Slot[i] = Pos[i];
            }
        }
    }
}
