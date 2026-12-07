using System.Collections.Generic;
using HordeSimulator.Map;
using Unity.Mathematics;

namespace HordeSimulator.War
{
    /// <summary>
    /// The attacking AI's feint (2026-12-08, Yavuz: "a feint, but not every time, and not at the same place every
    /// time"): while the catapults batter, some battles a part of the army marches round to another gate (or a
    /// stretch of wall far from the real point of attack) and stands there in plain sight, just out of bow shot,
    /// as if the assault were coming there. The town sees it (WarSim.Vision) and weighs it like any threat
    /// (ScoreThreats), so it pulls men away from the gate the ram will really go for. Once the ram has been at
    /// work a while (or the storm begins, or the feint is bled) they march back and join the assault.
    /// Whether, where and when come from the battle's seed: different from battle to battle, the same for one
    /// seed. Nothing in it knows a map: the gates and walls are the town's structures, the roads its paths.
    /// </summary>
    public partial class WarSim
    {
        /// <summary>The battle's seed (the game sets a new one each battle; tests keep theirs).</summary>
        public uint BattleSeed = 0x2545F491u;
        /// <summary>The share of battles with a feint.</summary>
        public float FeintChance = 0.55f;
        /// <summary>The share of the foot (in men) sent on it.</summary>
        private const float FeintShare = 0.3f;
        /// <summary>Its start: this share of the battering time after the siege begins (random in between).</summary>
        private const float FeintFrom = 0.2f, FeintTo = 0.6f;
        /// <summary>It goes on this long (s, random in between) after the ram sets out; this long at most in all.</summary>
        private const float FeintAfterRamMin = 20f, FeintAfterRamMax = 60f, FeintLongest = 260f;
        /// <summary>A stretch of wall to feint at lies at least this far (cells) from the real gate.</summary>
        private const float FeintWallFar = 70f;
        /// <summary>A feint's spot is at most this many steps (cells along the road) from the army.</summary>
        private const int FeintMaxWalk = 200;
        /// <summary>Called off when this share of its men are down.</summary>
        private const float FeintLossShare = 0.4f;

        private enum FeintState : byte { Undecided, Planned, On, Over }

        private readonly FeintState[] _feint = new FeintState[2];
        private readonly float[] _feintStart = new float[2], _feintEndAfterRam = new float[2], _feintRamAt = { -1f, -1f };
        private readonly float2[] _feintPoint = new float2[2];
        private readonly HashSet<int>[] _feintMen = { new HashSet<int>(), new HashSet<int>() };
        private readonly int[] _feintStartMen = new int[2];
        private readonly float[] _feintThere = { -1f, -1f };
        /// <summary>It is there when its men's middle is this near (cells) the spot; it stands there at least this long (s).</summary>
        private const float FeintThereRadius = 25f, FeintShowMin = 45f;

        /// <summary>Dev and tests: where the side feints (false: no feint going on), and why not if not.</summary>
        public bool FeintAt(int team, out float2 at)
        {
            at = _feintPoint[team];
            return _feint[team] == FeintState.On;
        }
        public string FeintWhy = "";
        /// <summary>Tests: the side has planned a feint (or is on it) at this spot.</summary>
        public bool FeintPlanned(int team, out float2 at)
        {
            at = _feintPoint[team];
            return _feint[team] == FeintState.Planned || _feint[team] == FeintState.On;
        }
        /// <summary>Is the regiment on the feint now?</summary>
        public bool OnFeint(Regiment r) => _feint[r.Team] == FeintState.On && _feintMen[r.Team].Contains(r.Id);

        /// <summary>Plan it once, start it, end it (each round of the attacking AI, before the regiments).</summary>
        private void StepFeint(int team, Structure gate)
        {
            if (!SiegePlanOn || Structures.Count == 0) return;
            var phase = Phase(team);
            if (phase >= SiegePhase.Ram && _feintRamAt[team] < 0f) _feintRamAt[team] = Time;
            switch (_feint[team])
            {
                case FeintState.Undecided:
                {
                    if (gate == null) return;
                    _feint[team] = FeintState.Over;
                    var rng = new Random((BattleSeed ^ ((uint)team * 0x9E3779B9u)) | 1u);
                    if (rng.NextFloat() >= FeintChance) { FeintWhy = "bu savaşta yok"; return; }
                    if (!FeintTarget(team, gate, ref rng, out var at)) { FeintWhy = "başka kapı/sur yok"; return; }
                    _feintPoint[team] = at;
                    // (with no catapults there is no battering to wait out: soon)
                    _feintStart[team] = Time + (HasAlive(team, UnitType.Catapult) ? BombardTime : 30f) * rng.NextFloat(FeintFrom, FeintTo);
                    _feintEndAfterRam[team] = rng.NextFloat(FeintAfterRamMin, FeintAfterRamMax);
                    _feint[team] = FeintState.Planned;
                    FeintWhy = $"planlandı: {_feintStart[team]:0} sn";
                    break;
                }
                case FeintState.Planned:
                    if (phase == SiegePhase.Storm) { _feint[team] = FeintState.Over; FeintWhy = "hücum başladı"; return; }
                    // the ram has long been at work (the catapults were lost early): too late to draw anyone off
                    if (_feintRamAt[team] >= 0f && Time - _feintRamAt[team] > _feintEndAfterRam[team] + 30f) { _feint[team] = FeintState.Over; FeintWhy = "geç kaldı"; return; }
                    if (Time < _feintStart[team]) return;
                    if (!PickFeintMen(team, gate)) { _feint[team] = FeintState.Over; FeintWhy = "asker yok"; return; }
                    _feint[team] = FeintState.On;
                    FeintWhy = $"başladı: {_feintMen[team].Count} bölük";
                    break;
                case FeintState.On:
                {
                    int alive = 0;
                    foreach (int id in _feintMen[team]) alive += Regiments[id].Alive;
                    // there: the men round the spot (it has to be seen to work)
                    if (_feintThere[team] < 0f)
                    {
                        float2 mid = 0f;
                        int nr = 0;
                        foreach (int id in _feintMen[team]) if (Regiments[id].Alive > 0) { mid += Regiments[id].Centroid; nr++; }
                        if (nr > 0 && math.distance(mid / nr, _feintPoint[team]) < FeintThereRadius) _feintThere[team] = Time;
                    }
                    bool shown = _feintThere[team] >= 0f && Time - _feintThere[team] > FeintShowMin;
                    string why = phase == SiegePhase.Storm ? "genel hücum"
                        : shown && _feintRamAt[team] >= 0f && Time - _feintRamAt[team] > _feintEndAfterRam[team] ? "koçbaşı işte"
                        : Time - _feintStart[team] > FeintLongest ? "süre"
                        : alive < _feintStartMen[team] * (1f - FeintLossShare) ? "kayıp" : null;
                    if (why == null) return;
                    _feint[team] = FeintState.Over;
                    _feintMen[team].Clear(); // they march back to the real gate with the rest
                    FeintWhy = $"bitti ({why}, {Time:0} sn)";
                    break;
                }
            }
        }

        /// <summary>
        /// Where to feint: another of the town's outer gates, or a stretch of its wall far from the real gate, one
        /// of them at random (a gate twice as likely: it is where an assault would come). Only where the army can
        /// walk to (the far side of a river is no threat).
        /// </summary>
        private bool FeintTarget(int team, Structure gate, ref Random rng, out float2 at)
        {
            at = 0f;
            Regiment walker = null;
            foreach (var r in Regiments)
                if (r.Team == team && r.Alive > 0 && !UnitStats.IsEngine(r.Type) && r.Type != UnitType.Archer) { walker = r; break; }
            if (walker == null) return false;
            var cand = new List<(float2 p, float w)>();
            foreach (var st in Structures)
            {
                if (st.Team == team || st.Kind != Fortification.Gate || st.Inner || st.Broken || st.Id == gate.Id) continue;
                if (math.distance(st.Center, gate.Center) < FeintWallFar * 0.5f) continue; // the same gateway
                cand.Add((st.Center, 2f));
            }
            // a few stretches of wall far from the real gate
            var walls = new List<int>();
            foreach (var st in Structures)
                if (st.Team != team && st.Kind == Fortification.Wall)
                    foreach (int c in st.Cells)
                        if (math.distance(new float2(c % W + 0.5f, c / W + 0.5f), gate.Center) >= FeintWallFar) walls.Add(c);
            for (int k = 0; k < 3 && walls.Count > 0; k++)
            {
                int c = walls[rng.NextInt(walls.Count)];
                cand.Add((new float2(c % W + 0.5f, c / W + 0.5f), 1f));
            }
            // drawn by weight; one the army cannot get to is struck off and another drawn
            while (cand.Count > 0)
            {
                float sum = 0f;
                foreach (var c in cand) sum += c.w;
                float pick = rng.NextFloat(sum);
                int i = 0;
                for (; i < cand.Count - 1 && pick >= cand[i].w; i++) pick -= cand[i].w;
                var p = cand[i].p;
                cand.RemoveAt(i);
                // not so far round the town that it would take the whole battering to get there
                if (FeintSpot(walker, p, team, out var spot) && PathSteps(walker, spot) <= FeintMaxWalk) { at = spot; return true; }
            }
            return false;
        }

        /// <summary>
        /// Where to stand before a stretch of wall: just out of bow shot, straight out from it (the open ground
        /// farthest from any wall at that distance), on ground the army can walk to.
        /// </summary>
        private bool FeintSpot(Regiment walker, float2 p, int team, out float2 spot)
        {
            spot = p;
            var wallDist = EnemyWallDistance(team);
            for (float rad = WallBowShot + 6f; rad <= WallBowShot + 30f; rad += 8f)
            {
                int best = -1;
                for (int k = 0; k < 32; k++)
                {
                    float a = k * (math.PI * 2f / 32f);
                    var q = p + new float2(math.cos(a), math.sin(a)) * rad;
                    if (!Walkable(q)) continue;
                    int d = wallDist[(int)math.floor(q.y) * W + (int)math.floor(q.x)];
                    if (d < WallBowShot || d <= best || PathSteps(walker, q) == int.MaxValue) continue;
                    best = d;
                    spot = new float2(math.floor(q.x) + 0.5f, math.floor(q.y) + 0.5f);
                }
                if (best >= 0) return true;
            }
            return false;
        }

        /// <summary>The foot nearest the feint's spot, up to FeintShare of the side's foot (the real assault keeps at least two regiments).</summary>
        private bool PickFeintMen(int team, Structure gate)
        {
            var at = _feintPoint[team];
            var foot = new List<Regiment>();
            int men = 0;
            foreach (var r in Regiments)
            {
                if (r.Team != team || r.Alive < 20 || r.Routing || r.Guard || r.Watch || UnitStats.IsEngine(r.Type) || r.Type == UnitType.Archer) continue;
                men += r.Alive;
                if (r.Id == _engineGuard[team] || r.Id == _aiBoarder[team] || r.BoardTower >= 0) continue;
                foot.Add(r);
            }
            if (foot.Count < 3) return false;
            foot.Sort((a, b) => math.distancesq(a.Centroid, at).CompareTo(math.distancesq(b.Centroid, at)));
            _feintMen[team].Clear();
            int sent = 0;
            foreach (var r in foot)
            {
                if (sent >= men * FeintShare || _feintMen[team].Count >= foot.Count - 2) break;
                _feintMen[team].Add(r.Id);
                sent += r.Alive;
            }
            _feintStartMen[team] = sent;
            return sent > 0;
        }

        /// <summary>A regiment on the feint: to its place by the feint's spot, facing the wall; it fights whoever comes at it.</summary>
        private bool FeintTask(int team, Regiment r)
        {
            if (!OnFeint(r)) return false;
            var reach = NearestReachableEnemy(r);
            if (reach != null && math.distance(reach.Centroid, r.Centroid) <= ReactNear)
            {
                if ((r.Order != RegimentOrder.Charge || r.ChargeTarget != reach.Id) && CmdOn(r, reach.Id)) OrderCharge(r, reach.Id);
                return true;
            }
            // side by side round the spot (each its own place: by its rank among the feint's regiments)
            var at = _feintPoint[team];
            int k = 0, n = _feintMen[team].Count;
            foreach (int id in _feintMen[team]) { if (id == r.Id) break; k++; }
            var toWall = math.normalizesafe(TownMiddle(team) - at, r.Facing);
            var side = new float2(-toWall.y, toWall.x);
            var spot = SnapWalkable(at + side * (k - (n - 1) * 0.5f) * 14f);
            bool there = (r.Order == RegimentOrder.Move || r.Order == RegimentOrder.Hold) && math.distance(r.Destination, spot) < 8f;
            if (!there && Cmd(r, spot, true)) OrderMove(r, spot, toWall);
            return true;
        }

        /// <summary>The middle of the other side's walls and gates (where its town is).</summary>
        private float2 TownMiddle(int team)
        {
            float2 c = 0f;
            int n = 0;
            foreach (var st in Structures) if (st.Team != team) { c += st.Center; n++; }
            return n > 0 ? c / n : 0f;
        }
    }
}
