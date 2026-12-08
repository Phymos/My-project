using System.Collections.Generic;
using Unity.Mathematics;

namespace HordeSimulator.War
{
    /// <summary>The attacking AI's assault, step by step (WarSim.SiegePlan).</summary>
    public enum SiegePhase : byte { Bombard, Towers, Ram, Storm }

    /// <summary>
    /// A siege as sieges went (2026-12-06, Yavuz; the "semi-scripted attacker" of M3): not everything at once but
    /// in steps the town can see coming and get ready for. First the catapults batter the walls while the army
    /// waits out of bow shot (Bombard); then the siege towers roll up to the walls (Towers); once a tower is at
    /// the wall (or they are gone, or it is taking too long) the ram goes for the gate and the foot gather behind
    /// it (Ram); when the gate or a wall gives way, or the ram is lost, everyone storms (Storm, the old all-in
    /// AI). Each step is announced. Deterministic: battle time and events only.
    /// </summary>
    public partial class WarSim
    {
        /// <summary>Seconds of battering before the towers set out; the most the towers get before the ram goes.</summary>
        public float BombardTime = 90f, TowersTime = 80f;
        /// <summary>
        /// A long siege after the first day (WarSim.SiegeDays): the engines are in place and the walls already
        /// knocked about, so the battering and the towers take half as long (in the Rothenburg trial the ram never
        /// reached the gate again on days 2 and 3: 170 s of every short day went on them).
        /// </summary>
        private float PlanPace => Siege != null && Day > 1 ? 0.5f : 1f;
        /// <summary>Off: the attacking AI storms at once (tests of its tactics, the field battle).</summary>
        public bool SiegePlanOn = true;

        private readonly SiegePhase[] _phase = new SiegePhase[2];
        private readonly float[] _phaseAt = { -1f, -1f };
        /// <summary>Wall cells of each side's that have fallen.</summary>
        private readonly int[] _wallsDown = new int[2];

        /// <summary>Where the side's assault has got to.</summary>
        public SiegePhase Phase(int team) => SiegePlanOn ? _phase[team] : SiegePhase.Storm;

        /// <summary>Move the plan on if it is time (called each thinking round of the attacking AI).</summary>
        private void StepSiegePlan(int team, Structure gate, bool breached)
        {
            if (!SiegePlanOn || _phase[team] == SiegePhase.Storm) return;
            if (Structures.Count == 0) { _phase[team] = SiegePhase.Storm; return; } // a field battle: no siege
            var at = gate != null ? gate.Center : (Structures.Count > 0 ? Structures[0].Center : 0f);
            if (_phaseAt[team] < 0f)
            {
                _phaseAt[team] = Time;
                _phase[team] = SiegePhase.Bombard;
                if (HasAlive(team, UnitType.Catapult)) Raise(AlertKind.Plan, team, at, -1, "Mancınıklar surları dövüyor: ordu ok menzili dışında bekliyor", 0f);
            }
            if (gate == null || breached || _wallsDown[1 - team] > 0) { Enter(team, SiegePhase.Storm, at); return; }
            float since = Time - _phaseAt[team];
            switch (_phase[team])
            {
                case SiegePhase.Bombard:
                    if (since >= BombardTime * PlanPace || !HasAlive(team, UnitType.Catapult)) Enter(team, SiegePhase.Towers, at);
                    break;
                case SiegePhase.Towers:
                {
                    bool docked = false;
                    foreach (var r in Regiments) if (r.Team == team && r.Type == UnitType.SiegeTower && r.Docked) docked = true;
                    if (docked || since >= TowersTime * PlanPace || !HasAlive(team, UnitType.SiegeTower)) Enter(team, SiegePhase.Ram, at);
                    break;
                }
                case SiegePhase.Ram:
                    if (!HasAlive(team, UnitType.Ram)) Enter(team, SiegePhase.Storm, at);
                    break;
            }
        }

        private void Enter(int team, SiegePhase p, float2 at)
        {
            if (_phase[team] >= p) return;
            // skip a step with nothing to do it with (no towers: straight on to the ram)
            if (p == SiegePhase.Towers && !HasAlive(team, UnitType.SiegeTower)) p = SiegePhase.Ram;
            if (p == SiegePhase.Ram && !HasAlive(team, UnitType.Ram)) p = SiegePhase.Storm;
            _phase[team] = p;
            _phaseAt[team] = Time;
            string text = p switch
            {
                SiegePhase.Towers => "Kuşatma kuleleri surlara yanaşıyor",
                SiegePhase.Ram => "Koçbaşı kapıya ilerliyor, piyade arkasında toplanıyor",
                _ => "Genel hücum!"
            };
            Raise(AlertKind.Plan, team, at, -1, text, 0f);
        }

        private bool HasAlive(int team, UnitType type)
        {
            foreach (var r in Regiments) if (r.Team == team && r.Type == type && r.Alive > 0) return true;
            return false;
        }

        // ---- the engines' guard and the sally against them (2026-12-06, Yavuz)

        /// <summary>Until the storm the foot only go for enemies this near (cells): a sally at the catapults
        /// meets their guard, not the whole army running out of its places.</summary>
        public const float ReactNear = 40f;
        /// <summary>The guard stands this far in front of the catapults (towards the town) and takes on enemies this near them.</summary>
        private const float GuardAhead = 9f, GuardReach = 35f;
        /// <summary>The foot waiting for the breach keep this far (cells) from the catapults.</summary>
        private const float EngineRoom = 24f;
        /// <summary>Men in the catapults' guard (split off a spear regiment).</summary>
        private const int EngineGuardMen = 150;

        private readonly int[] _engineGuard = { -1, -1 };
        private readonly HashSet<int> _burned = new HashSet<int>();

        /// <summary>Where the side's catapults stand (the middle of those alive); false if none are left.</summary>
        private bool CatapultsAt(int team, out float2 at)
        {
            at = 0f;
            int n = 0;
            foreach (var r in Regiments)
                if (r.Team == team && r.Type == UnitType.Catapult && r.Alive > 0) { at += r.Centroid; n++; }
            if (n == 0) return false;
            at /= n;
            return true;
        }

        /// <summary>
        /// The catapults' guard: a spear regiment (the best against horse) set in front of them until the storm,
        /// taking on whoever comes near them. True if r is the guard and has been seen to.
        /// </summary>
        private bool GuardEngines(int team, Regiment r, Structure gate)
        {
            if (!SiegePlanOn || Phase(team) == SiegePhase.Storm || !CatapultsAt(team, out var engines)) return false;
            int g = _engineGuard[team];
            if (g >= 0 && (Regiments[g].Alive == 0 || Regiments[g].Routing)) g = _engineGuard[team] = -1;
            if (g < 0)
            {
                // the spear regiment nearest the catapults (any foot if there is no spear)
                Regiment pick = null;
                float bd = float.MaxValue;
                foreach (var o in Regiments)
                {
                    if (o.Team != team || o.Alive < 20 || o.Routing || o.Guard || UnitStats.IsEngine(o.Type) || o.Type == UnitType.Archer || o.Type == UnitType.Cavalry || OnFeint(o)) continue;
                    float d = math.distance(o.Centroid, engines) - (o.Type == UnitType.Spear ? 1000f : 0f);
                    if (d < bd) { bd = d; pick = o; }
                }
                if (pick == null) return false;
                // a detachment of it, not the whole regiment (a sally of the town's few horse must stand a chance)
                if (pick.Alive > EngineGuardMen + 40)
                {
                    var men = new List<int>();
                    foreach (int i in pick.Members) if (Alive[i] == 1) men.Add(i);
                    var at = engines;
                    men.Sort((a, b) => math.distancesq(Pos[a], at).CompareTo(math.distancesq(Pos[b], at)));
                    var det = Detach(pick, men.GetRange(0, EngineGuardMen));
                    if (det != null) pick = det;
                }
                g = _engineGuard[team] = pick.Id;
            }
            if (r.Id != g) return false;
            // an enemy near the engines: at him
            Regiment foe = null;
            float fd = GuardReach;
            foreach (var e in Regiments)
            {
                if (e.Team == team || e.Alive == 0 || e.Climbed || Hidden(team, e)) continue;
                float d = math.distance(e.Centroid, engines);
                if (d < fd) { fd = d; foe = e; }
            }
            if (foe != null)
            {
                if ((r.Order != RegimentOrder.Charge || r.ChargeTarget != foe.Id) && CmdOn(r, foe.Id)) OrderCharge(r, foe.Id);
                return true;
            }
            // else: in front of them, towards the town
            var toward = gate != null ? math.normalizesafe(gate.Center - engines, r.Facing) : r.Facing;
            var spot = SnapWalkable(engines + toward * GuardAhead);
            bool there = (r.Order == RegimentOrder.Move || r.Order == RegimentOrder.Hold) && math.distance(r.Destination, spot) < 6f;
            if (!there && Cmd(r, spot, true)) OrderMove(r, spot, toward);
            return true;
        }

        /// <summary>A catapult or tower lost (its crew dead): news for both sides, once.</summary>
        private void EnginesLost()
        {
            foreach (var r in Regiments)
            {
                if (r.Alive > 0 || (r.Type != UnitType.Catapult && r.Type != UnitType.SiegeTower && r.Type != UnitType.Ram)) continue;
                if (!_burned.Add(r.Id)) continue;
                string what = r.Type == UnitType.Catapult ? "Mancınık" : r.Type == UnitType.Ram ? "Koçbaşı" : "Kuşatma kulesi";
                Raise(AlertKind.EngineLost, r.Team, r.Centroid, r.Id, $"{what} yandı", 0f);
            }
        }

        private readonly float2[] _batter = new float2[2];
        private readonly bool[] _hasBatter = new bool[2];

        /// <summary>The stretch of wall the catapults batter: a wall cell 10..35 cells from the gate, the nearest the catapults (chosen once).</summary>
        private bool BatterPoint(int team, Structure gate, Regiment from, out float2 at)
        {
            if (!_hasBatter[team])
            {
                float bd = float.MaxValue;
                foreach (var st in Structures)
                {
                    if (st.Team == team || st.Kind == HordeSimulator.Map.Fortification.Gate) continue;
                    foreach (int c in st.Cells)
                    {
                        var p = new float2(c % W + 0.5f, c / W + 0.5f);
                        float dg = math.distance(p, gate.Center);
                        if (dg < 10f || dg > 35f) continue;
                        float d = math.distance(p, from.Centroid);
                        if (d < bd) { bd = d; _batter[team] = p; }
                    }
                }
                _hasBatter[team] = bd < float.MaxValue;
            }
            at = _batter[team];
            return _hasBatter[team];
        }

        /// <summary>A short line for the screen: what the assault is doing now and what comes next.</summary>
        public string PhaseText(int team) => Phase(team) switch
        {
            SiegePhase.Bombard => "mancınıklar surları dövüyor (sırada kuleler)",
            SiegePhase.Towers => "kuleler surlara yanaşıyor (sırada koçbaşı)",
            SiegePhase.Ram => "koçbaşı kapıda, piyade arkasında (sırada genel hücum)",
            _ => "genel hücum"
        };
    }
}
