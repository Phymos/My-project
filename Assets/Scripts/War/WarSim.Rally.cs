using Unity.Mathematics;

namespace HordeSimulator.War
{
    /// <summary>
    /// The rally point (2026-12-06, Yavuz): a place the side's broken regiments run to instead of their own start,
    /// where they pull themselves together sooner and stand once rallied. Set by the player (T); the AI has none
    /// (its men run home). Deterministic: a point per side, set by orders.
    /// </summary>
    public partial class WarSim
    {
        /// <summary>Within this many cells of the rally point a running regiment is there.</summary>
        public const float RallyRoom = 12f;
        /// <summary>Morale comes back this many times faster at the rally point.</summary>
        private const float RallyRecover = 2f;

        private readonly float2[] _rallyPoint = new float2[2];
        private readonly bool[] _hasRally = new bool[2];

        /// <summary>The side's rally point, if it has one.</summary>
        public bool RallyPoint(int team, out float2 at)
        {
            at = _rallyPoint[team];
            return _hasRally[team];
        }

        /// <summary>Set the side's rally point at p (the nearest open ground); its regiments already running turn for it.</summary>
        public void SetRallyPoint(int team, float2 p)
        {
            _rallyPoint[team] = SnapWalkable(p);
            _hasRally[team] = true;
            foreach (var r in Regiments)
                if (r.Team == team && r.Alive > 0 && r.Routing) RunForIt(r);
        }

        /// <summary>No rally point: the running run home again.</summary>
        public void ClearRallyPoint(int team)
        {
            _hasRally[team] = false;
            foreach (var r in Regiments)
                if (r.Team == team && r.Alive > 0 && r.Routing) RunForIt(r);
        }

        /// <summary>Is the regiment at its side's rally point?</summary>
        private bool AtRally(Regiment r) => _hasRally[r.Team] && math.distance(r.Centroid, _rallyPoint[r.Team]) < RallyRoom;

        /// <summary>A broken regiment's run: for the rally point if its side has one (and is not marching off), else home.</summary>
        private void RunForIt(Regiment r)
        {
            OrderRetreat(r);
            if (!_hasRally[r.Team] || Withdrawn[r.Team]) return;
            r.Target = _rallyPoint[r.Team];
            SetFieldTo(r, r.Target);
        }
    }
}
