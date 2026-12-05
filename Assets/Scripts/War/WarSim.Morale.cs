using Unity.Mathematics;

namespace HordeSimulator.War
{
    /// <summary>
    /// Morale (Docs/OYUN_FIKRI.md): a regiment is shaken by its losses, by blows from behind, by being swamped by
    /// more men than its own, and by friends running near it. At the bottom it breaks: it runs for home, deaf to
    /// orders, barely striking back and cut down from behind; away from the enemy it calms down and rallies. A
    /// regiment that breaks shakes those beside it, so one rout can roll down a line. Heavy losses lower how far it
    /// can recover. The attacking AI also counts its army: past a point it sounds the retreat (WithdrawIfBeaten).
    /// Deterministic: regiments in index order, no randomness.
    /// </summary>
    public partial class WarSim
    {
        /// <summary>Morale lost per share of the regiment killed (a tenth of the men falling costs about a quarter).</summary>
        private const float LossShock = 1.6f;
        /// <summary>Per second, when every blow it takes comes from behind.</summary>
        private const float RearDrain = 0.6f;
        /// <summary>Per second in a fight, for each friendly regiment running within RoutNear; and the one-off shock to those that near when one breaks.</summary>
        private const float RoutNearDrain = 0.03f, RoutShock = 0.08f, RoutNear = 14f;
        /// <summary>Per second, in a fight with more than OutnumberAt times its men around it (cells: OutnumberNear).</summary>
        private const float OutnumberDrain = 0.03f, OutnumberAt = 1.5f, OutnumberNear = 16f;
        /// <summary>Recovery per second out of the fight; quicker with no enemy within CalmNear.</summary>
        private const float Recover = 0.03f, RecoverCalm = 0.06f, CalmNear = 22f;
        /// <summary>A running regiment rallies with no enemy this near (cells).</summary>
        private const float RallyClear = 10f;
        /// <summary>It breaks at BreakAt and rallies (with no enemy within RallyClear) at RallyAt.</summary>
        public const float BreakAt = 0.15f, RallyAt = 0.5f;
        /// <summary>How often morale is worked out (s).</summary>
        private const float MoraleEvery = 0.25f;

        /// <summary>Morale on or off (tests of the old melee rules switch it off).</summary>
        public bool MoraleOn = true;
        /// <summary>The side gave up the attack and is marching off (the other side has won).</summary>
        public readonly bool[] Withdrawn = new bool[2];

        private float _moraleTimer;
        private int[] _blowAcc, _rearAcc;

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

                float drain = LossShock * lost / r.Initial;
                float rate = 0f;
                if (r.Engaged)
                {
                    if (blows > 0 && rear > 0) rate += RearDrain * math.min(1f, rear / (float)blows);
                    float odds = foes / (float)math.max(1, friends);
                    if (odds > OutnumberAt) rate += OutnumberDrain * math.min(2f, odds - OutnumberAt + 0.5f);
                    rate += RoutNearDrain * math.min(3, running); // friends running past in the middle of a fight
                }
                // behind merlons men hold on longer; at home (the defenders) a little longer; townsfolk under arms give way sooner
                float steady = r.Climbed || r.GarrisonOn >= 0 ? 0.6f : 1f;
                if (DefensePlans[r.Team] != null) steady *= 0.8f;
                if (r.Type == UnitType.Militia) steady *= 1.3f;
                r.Morale -= (drain + rate * step) * steady;

                // calm: back up, but never above what its losses leave it
                float ceiling = 0.35f + 0.65f * r.Alive / (float)r.Initial;
                bool calm = nearest > CalmNear;
                if (!r.Engaged && rate <= 0f && r.Morale < ceiling)
                    r.Morale = math.min(ceiling, r.Morale + (calm ? RecoverCalm : Recover) * step);
                r.Morale = math.clamp(r.Morale, 0f, 1f);

                if (!r.Routing && r.Morale <= BreakAt) Rout(r);
                else if (r.Routing && !r.Engaged && nearest > RallyClear && r.Morale >= RallyAt) Rally(r);
            }
        }

        /// <summary>The regiment breaks and runs for home; those near it are shaken.</summary>
        private void Rout(Regiment r)
        {
            if (r.Watch) { r.Morale = BreakAt + 0.05f; return; } // the town watch has nowhere to run: it stays on its wall
            OrderRetreat(r);
            r.Routing = true;
            foreach (var o in Regiments)
                if (o != r && o.Team == r.Team && o.Alive > 0 && !o.Routing && math.distance(o.Centroid, r.Centroid) < RoutNear)
                    o.Morale -= RoutShock;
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
                if (r.Team != team || UnitStats.IsEngine(r.Type) || r.Watch) continue;
                start += r.Initial;
                if (!r.Routing) standing += r.Alive;
            }
            if (start == 0 || standing > start * WithdrawAt) return false;
            Withdrawn[team] = true;
            foreach (var r in Regiments)
                if (r.Team == team && r.Alive > 0 && !r.Routing) OrderRetreat(r);
            return true;
        }

        /// <summary>The attackers give up when the foot still standing (not dead, not running) falls to this share.</summary>
        private const float WithdrawAt = 0.3f;
    }
}
