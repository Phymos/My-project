using Unity.Mathematics;

namespace HordeSimulator.War
{
    /// <summary>
    /// Morale (Docs/OYUN_FIKRI.md). For now (2026-12-05, Yavuz): it wears down slowly while the regiment is in a
    /// melee, and its effect is that the men strike softer (Might: half as hard at none). Out of the fight it comes
    /// back slowly. Behind merlons and at home it wears down slower, townsfolk under arms faster.
    ///
    /// The older rules (shaken by losses, blows from behind, being swamped, friends running; breaking and running
    /// for home at the bottom, rallying when safe) are kept behind RoutOn, off by default, for later.
    /// The attacking AI still counts its army and sounds the retreat past a point (WithdrawIfBeaten).
    /// Deterministic: regiments in index order, no randomness.
    /// </summary>
    public partial class WarSim
    {
        /// <summary>Morale lost per second of melee (from full to none in about three minutes of fighting).</summary>
        private const float MeleeWear = 0.0055f;
        /// <summary>Back per second out of the fight; quicker with no enemy within CalmNear.</summary>
        private const float Recover = 0.01f, RecoverCalm = 0.025f, CalmNear = 22f;
        /// <summary>How hard the men strike at no morale (at full: 1).</summary>
        private const float MightAtNone = 0.5f;

        // ---- the older rules (RoutOn)
        /// <summary>Morale lost per share of the regiment killed (a tenth of the men falling costs about a quarter).</summary>
        private const float LossShock = 1.6f;
        /// <summary>Per second, when every blow it takes comes from behind.</summary>
        private const float RearDrain = 0.6f;
        /// <summary>Per second in a fight, for each friendly regiment running within RoutNear; and the one-off shock to those that near when one breaks.</summary>
        private const float RoutNearDrain = 0.03f, RoutShock = 0.08f, RoutNear = 14f;
        /// <summary>Per second, in a fight with more than OutnumberAt times its men around it (cells: OutnumberNear).</summary>
        private const float OutnumberDrain = 0.03f, OutnumberAt = 1.5f, OutnumberNear = 16f;
        /// <summary>A running regiment rallies with no enemy this near (cells).</summary>
        private const float RallyClear = 10f;
        /// <summary>It breaks at BreakAt and rallies (with no enemy within RallyClear) at RallyAt.</summary>
        public const float BreakAt = 0.15f, RallyAt = 0.5f;
        /// <summary>How often morale is worked out (s).</summary>
        private const float MoraleEvery = 0.25f;

        /// <summary>Morale on or off (tests of the old melee rules switch it off).</summary>
        public bool MoraleOn = true;
        /// <summary>The older, harsher rules: losses, rear blows, odds and fleeing friends shake it; at the bottom it runs.</summary>
        public bool RoutOn = false;
        /// <summary>The side gave up the attack and is marching off (the other side has won).</summary>
        public readonly bool[] Withdrawn = new bool[2];

        private float _moraleTimer, _guardTimer;
        private int[] _blowAcc, _rearAcc;

        /// <summary>How hard the regiment's men strike, by its morale (1 at full).</summary>
        public float Might(Regiment r) => MoraleOn ? math.lerp(MightAtNone, 1f, math.saturate(r.Morale)) : 1f;

        private void CountBlows(int reg, int hits, int rear)
        {
            if (_blowAcc == null || _blowAcc.Length < _capacity) { _blowAcc = new int[_capacity]; _rearAcc = new int[_capacity]; }
            _blowAcc[reg] += hits;
            _rearAcc[reg] += rear;
        }

        private void UpdateMorale(float dt)
        {
            if (!MoraleOn) return;
            if ((_moraleTimer -= dt) > 0f) return;
            float step = MoraleEvery - _moraleTimer; // the time since the last update
            _moraleTimer = MoraleEvery;
            if (_blowAcc == null || _blowAcc.Length < _capacity) { _blowAcc = new int[_capacity]; _rearAcc = new int[_capacity]; }
            bool breaking = BreakOn && !RoutOn;
            if (breaking) StepLeadership();
            YieldIfBeaten();
            EnginesLost(); // a catapult burnt by a sally (WarSim.SiegePlan)
            if ((_guardTimer -= step) <= 0f)
            {
                _guardTimer = 2f;
                for (int t = 0; t < 2; t++) if (AiTeam[t]) GuardAi(t);
            }

            for (int k = 0; k < Regiments.Count; k++)
            {
                var r = Regiments[k];
                int blows = _blowAcc[k], rear = _rearAcc[k];
                _blowAcc[k] = 0;
                _rearAcc[k] = 0;
                if (r.MoraleSeen < 0) r.MoraleSeen = r.Alive;
                int lost = math.max(0, r.MoraleSeen - r.Alive);
                r.MoraleSeen = r.Alive;
                if (r.Alive == 0 || UnitStats.IsEngine(r.Type) || r.Initial == 0) continue;

                // what is around it: enemy and friendly men near, the nearest enemy, friends running
                int foes = 0, friends = r.Alive, running = 0;
                float nearest = float.MaxValue;
                foreach (var o in Regiments)
                {
                    if (o == r || o.Alive == 0 || UnitStats.IsEngine(o.Type)) continue;
                    float d = math.distance(o.Centroid, r.Centroid);
                    if (o.Team != r.Team)
                    {
                        nearest = math.min(nearest, d);
                        if (d < OutnumberNear) foes += o.Alive;
                    }
                    else
                    {
                        if (d < OutnumberNear && !o.Routing) friends += o.Alive;
                        if (o.Routing && d < RoutNear) running++;
                    }
                }

                // behind merlons men hold on longer; at home (the defenders) a little longer; townsfolk under arms give way sooner
                float steady = r.Climbed || r.GarrisonOn >= 0 ? 0.6f : 1f;
                if (DefensePlans[r.Team] != null) steady *= 0.8f;
                if (r.Type == UnitType.Militia) steady *= 1.3f;

                bool nearCmd = breaking && NearCommander(r);
                float rate = 0f, drain = 0f;
                if (r.Engaged) rate += MeleeWear * (nearCmd ? CommandWear : 1f);
                if (breaking && !r.Routing)
                {
                    // blows of fate: struck in the flank or the rear, or a sudden heap of dead (a stone, the oil)
                    if (rear >= math.max(4, r.Alive / 40) && rear >= 0.35f * blows) Shake(r, "yandan/arkadan vuruldu"); // (a big block shrugs off a few: 2026-12-06)
                    if (lost >= math.max(4, (int)(r.Initial * 0.05f))) Shake(r, "ağır kayıp");
                }
                if (RoutOn)
                {
                    drain = LossShock * lost / r.Initial;
                    if (r.Engaged)
                    {
                        if (blows > 0 && rear > 0) rate += RearDrain * math.min(1f, rear / (float)blows);
                        float odds = foes / (float)math.max(1, friends);
                        if (odds > OutnumberAt) rate += OutnumberDrain * math.min(2f, odds - OutnumberAt + 0.5f);
                        rate += RoutNearDrain * math.min(3, running); // friends running past in the middle of a fight
                    }
                }
                // (breaking: the dead weigh on it too, slowly: half the regiment gone is about half its spirit)
                if (breaking) drain += LossWear * lost / r.Initial;
                r.Morale -= (drain + rate * step) * steady;

                // out of the fight: back up (with the older rules, never above what its losses leave it)
                float ceiling = RoutOn ? 0.35f + 0.65f * r.Alive / (float)r.Initial : 1f;
                bool calm = nearest > CalmNear;
                bool atRally = r.Routing && AtRally(r); // at the rally point: they pull themselves together sooner (WarSim.Rally)
                if (!r.Engaged && r.Morale < ceiling)
                    r.Morale = math.min(ceiling, r.Morale + (calm ? RecoverCalm : Recover) * (atRally ? RallyRecover : 1f) * step);
                r.Morale = math.clamp(r.Morale, 0f, 1f);

                if (breaking)
                {
                    if (WaverOrBreak(r, nearCmd)) continue;
                    if (r.Routing && !r.Engaged && nearest > RallyClear && (atRally || nearCmd || !_hasRally[r.Team] || Withdrawn[r.Team]) &&
                        r.Morale >= (nearCmd || atRally ? CommandRallyAt : RallyAt)) // with a rally point: there (or by the commander)
                    {
                        Rally(r);
                        Raise(AlertKind.Rallied, r.Team, r.Centroid, r.Id, $"{UnitStats.NameTr(r.Type)} bölüğü toparlandı", 10f);
                    }
                    continue;
                }
                if (!RoutOn) continue;
                if (!r.Routing && r.Morale <= BreakAt) Rout(r);
                else if (r.Routing && !r.Engaged && nearest > RallyClear && r.Morale >= RallyAt) Rally(r);
            }
        }

        /// <summary>The regiment breaks and runs for home; those near it are shaken.</summary>
        private void Rout(Regiment r)
        {
            if (r.Watch) { r.Morale = BreakAt + 0.05f; return; } // the town watch has nowhere to run: it stays on its wall
            RunForIt(r); // home, or the rally point (WarSim.Rally)
            r.Routing = true;
            foreach (var o in Regiments)
                if (o != r && o.Team == r.Team && o.Alive > 0 && !o.Routing && math.distance(o.Centroid, r.Centroid) < RoutNear)
                {
                    o.Morale -= RoutShock;
                    Shake(o, "yanındaki bölük kaçtı");
                }
        }

        /// <summary>Safe again: it stops where it is and takes orders.</summary>
        private void Rally(Regiment r)
        {
            r.Routing = false;
            if (Withdrawn[r.Team]) OrderRetreat(r); // the army is marching off: it follows, in order now
            else HoldNow(r);
        }

        /// <summary>
        /// The attacking AI's judgement of the whole assault: with most of its foot dead or running it sounds the
        /// retreat and every regiment marches off (the defenders have held). True once withdrawn.
        /// </summary>
        private bool WithdrawIfBeaten(int team)
        {
            if (!MoraleOn) return false;
            if (Withdrawn[team]) return true;
            int start = 0, standing = 0;
            foreach (var r in Regiments)
            {
                if (r.Team != team || UnitStats.IsEngine(r.Type) || r.Watch || r.Parked) continue;
                start += r.Initial;
                if (!r.Routing) standing += r.Alive;
            }
            // a long siege: the day's assault is called off sooner (WarSim.SiegeDays), the siege itself goes on
            if (start == 0 || standing > math.max(start * WithdrawAt, DayWithdrawLine(team))) return false;
            Withdrawn[team] = true;
            foreach (var r in Regiments)
                if (r.Team == team && r.Alive > 0 && !r.Routing) OrderRetreat(r);
            return true;
        }

        /// <summary>The attackers give up when the foot still standing (not dead, not running) falls to this share.</summary>
        private const float WithdrawAt = 0.3f;

        /// <summary>
        /// The town gives up (2026-12-06): with the enemy inside the walls and its soldiers still standing (not
        /// dead, not running; the townsfolk under arms not counted) down to YieldAt of those it began with, it
        /// yields, as towns did once the walls were breached. The side that holds the walls, AI or player.
        /// </summary>
        private void YieldIfBeaten()
        {
            if (TownSide == null || Structures.Count == 0) return;
            int team = Structures[0].Team;
            if (Withdrawn[team] || Withdrawn[1 - team]) return;
            int start = 0, standing = 0;
            bool inside = false;
            foreach (var r in Regiments)
            {
                if (r.Team != team)
                {
                    if (r.Alive > 0 && !r.Routing && !UnitStats.IsEngine(r.Type) && TownSide[CellOf(r.Centroid)]) inside = true;
                    continue;
                }
                if (UnitStats.IsEngine(r.Type) || r.Type == UnitType.Militia || r.Parked || r.Relief) continue;
                start += r.Initial;
                if (!r.Routing) standing += r.Alive;
            }
            if (!inside || start == 0 || standing > start * YieldAt) return;
            Withdrawn[team] = true;
            Raise(AlertKind.Yielded, team, Structures[0].Center, -1, "Şehir teslim oldu", 0f);
        }

        /// <summary>The town yields when its soldiers still standing fall to this share (and the enemy is inside).</summary>
        public const float YieldAt = 0.15f;
    }
}
