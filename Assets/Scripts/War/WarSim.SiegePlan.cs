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
                    if (since >= BombardTime || !HasAlive(team, UnitType.Catapult)) Enter(team, SiegePhase.Towers, at);
                    break;
                case SiegePhase.Towers:
                {
                    bool docked = false;
                    foreach (var r in Regiments) if (r.Team == team && r.Type == UnitType.SiegeTower && r.Docked) docked = true;
                    if (docked || since >= TowersTime || !HasAlive(team, UnitType.SiegeTower)) Enter(team, SiegePhase.Ram, at);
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
