using System.Collections.Generic;
using HordeSimulator.Map;
using Unity.Mathematics;

namespace HordeSimulator.War
{
    /// <summary>
    /// The settings of a long siege (2026-12-08, Yavuz): picked before the battle from a preset (short / classic /
    /// long) or set by hand. The rules' own numbers (damage, morale...) are not here: only the shape of the siege.
    /// </summary>
    public class SiegeSettings
    {
        public string Name = "Klasik";
        /// <summary>Days of the siege; the town that holds to the end of the last one has won.</summary>
        public int Days = 3;
        /// <summary>A day's fighting (s of battle time).</summary>
        public float DayLength = 420f;
        /// <summary>Nights' food in the town and in the camp (one a night; half rations: half).</summary>
        public float TownFood = 2f, CampFood = 3f;
        /// <summary>The relief army: on, and the day it comes (at mid-day). The town knows the day, the camp only hears rumours.</summary>
        public bool Relief = true;
        public int ReliefDay = 3;
        /// <summary>The relief army's men (a share of the attackers' at the start).</summary>
        public float ReliefShare = 0.45f;
        /// <summary>The crews each side has for the night's work.</summary>
        public int Crews = 3;

        public static SiegeSettings Short() => new SiegeSettings { Name = "Kısa", Days = 2, DayLength = 360f, TownFood = 1f, CampFood = 2f, ReliefDay = 2 };
        public static SiegeSettings Classic() => new SiegeSettings();
        public static SiegeSettings Long() => new SiegeSettings { Name = "Uzun", Days = 5, DayLength = 480f, TownFood = 3f, CampFood = 4f, ReliefDay = 5 };
        public static SiegeSettings[] Presets() => new[] { Short(), Classic(), Long() };

        public SiegeSettings Copy() => (SiegeSettings)MemberwiseClone();
    }

    /// <summary>A line of the night's report; Team -1: both sides learn it.</summary>
    public struct NightNews
    {
        public int Team;
        public string Text;
        public bool Bad;
    }

    /// <summary>
    /// The long siege (2026-12-08, Yavuz: "first a long siege on one map; a campaign later"): the battle runs over
    /// several days on the same WarSim, so the dead stay dead and a breach stays open unless it is walled up in the
    /// night. A day ends at sunset (DayLength) or when the attackers call off the day's assault; then the sim stops
    /// (Night) until both sides' night orders come in (Morning): the night's work is resolved (WarSim.Night), the
    /// field is cleared (the attackers back in their camp, the town's men behind the walls, morale restored), and the
    /// next day begins. The town wins by holding to the last sunset or until the relief army comes; the attackers by
    /// taking it (or starving it into yielding).
    /// </summary>
    public partial class WarSim
    {
        /// <summary>Null: a single battle (the old trial). Set before Build with BeginSiegeDays after it.</summary>
        public SiegeSettings Siege;
        public int Day { get; private set; } = 1;
        public bool Night { get; private set; }
        public float DayStart { get; private set; }
        /// <summary>Food left (nights), town and camp: indexed by team.</summary>
        public readonly float[] Food = new float[2];
        /// <summary>The day the relief comes (the town's knowledge; a messenger brings it a day earlier).</summary>
        public int ReliefDay { get; private set; }
        public bool ReliefCame { get; private set; }
        /// <summary>Set when the siege ended in the night or by the relief; -1 while it goes on.</summary>
        public int SiegeWinner { get; private set; } = -1;
        public string SiegeEnd = "";
        /// <summary>This morning's news for each side (what the night brought).</summary>
        public readonly List<NightNews> News = new List<NightNews>();
        /// <summary>Bumped each morning: the view rebuilds the walls and gate doors.</summary>
        public int MorningVersion { get; private set; }
        /// <summary>Why the day ended (for the night screen).</summary>
        public string DayEndWhy = "";

        /// <summary>The share of the foot standing at dawn the attackers may lose in a day before they call it off.</summary>
        private const float DayWithdrawShare = 0.55f;
        /// <summary>The attackers' quiet hour at dawn (s): the town gets to its posts.</summary>
        private const float MorningHold = 25f;

        private readonly Dictionary<int, (float2 at, float2 face)> _camp = new Dictionary<int, (float2, float2)>();
        private readonly int[] _dawnStanding = new int[2];
        private readonly List<int> _reliefIds = new List<int>();
        private float _reliefThink;
        private float _feintChanceDefault = -1f;

        public int TownTeam => Structures.Count > 0 ? Structures[0].Team : 0;
        public int CampTeam => 1 - TownTeam;
        public bool SiegeDays => Siege != null;
        /// <summary>The day's battle time left (s).</summary>
        public float DayLeft => Siege == null ? 0f : math.max(0f, Siege.DayLength - (Time - DayStart));

        /// <summary>
        /// The relief army, set out before Build (it is parked off the field until it comes): a share of the
        /// attackers' foot and horse, in regiments of about 500.
        /// </summary>
        public void AddReliefArmy(int team, int men, float2 anywhere)
        {
            (UnitType type, float share)[] mix = { (UnitType.Spear, 0.3f), (UnitType.Shield, 0.35f), (UnitType.Cavalry, 0.35f) };
            foreach (var (type, share) in mix)
            {
                int m = (int)(men * share);
                int n = math.max(1, (int)math.round(m / 500f));
                for (int k = 0; k < n; k++)
                {
                    _reliefIds.Add(Regiments.Count + _pending.Count);
                    int count = m / n;
                    AddRegiment(team, type, count, anywhere, new float2(0f, 1f), math.clamp((int)math.sqrt(count * 2f), 8, 40));
                }
            }
        }

        /// <summary>After Build and the deployment: the first morning (the relief parked, each regiment's camp spot noted).</summary>
        public void BeginSiegeDays()
        {
            if (Siege == null) return;
            Day = 1;
            DayStart = Time;
            Food[TownTeam] = Siege.TownFood;
            Food[CampTeam] = Siege.CampFood;
            ReliefDay = Siege.Relief ? math.clamp(Siege.ReliefDay, 1, Siege.Days) : 0;
            if (_feintChanceDefault < 0f) _feintChanceDefault = FeintChance;
            foreach (int id in _reliefIds)
            {
                var r = Regiments[id];
                r.Relief = true;
                Park(r);
            }
            foreach (var r in Regiments) _camp[r.Id] = (r.Anchor, r.Facing);
            NoteDawn();
            Raise(AlertKind.Day, TownTeam, Structures.Count > 0 ? Structures[0].Center : 0f, -1, $"1. gün başladı ({Siege.Days} gün)", 0f);
        }

        private void NoteDawn()
        {
            for (int t = 0; t < 2; t++) _dawnStanding[t] = 0;
            foreach (var r in Regiments)
                if (r.Alive > 0 && !UnitStats.IsEngine(r.Type) && !r.Watch && !r.Parked) _dawnStanding[r.Team] += r.Alive;
        }

        /// <summary>Each step of a siege day (after the battle's own step): the relief, sunset.</summary>
        private void StepSiegeDay(float dt)
        {
            if (Siege == null || Night || SiegeWinner >= 0) return;
            float t = Time - DayStart;
            if (ReliefDay > 0 && Day == ReliefDay && !ReliefCame && t >= Siege.DayLength * 0.4f) ReliefArrives();
            if (ReliefCame) ReliefAi(dt);
            bool calledOff = Withdrawn[CampTeam];
            if (t >= Siege.DayLength || calledOff) Sunset(calledOff);
        }

        /// <summary>The attackers call off the day's assault when this many of the foot standing at dawn are down (or running).</summary>
        private int DayWithdrawLine(int team) => Siege != null && team == CampTeam ? (int)(_dawnStanding[team] * DayWithdrawShare) : 0;

        private void Sunset(bool calledOff)
        {
            Night = true;
            DayEndWhy = calledOff ? "Saldıranlar günün saldırısından vazgeçip ordugâha çekildi." : "Güneş battı: iki ordu da yerine çekiliyor.";
            int camp = CampTeam, town = TownTeam;
            // the camp's strength against what it set out with
            int start = 0, standing = 0, relief = 0;
            foreach (var r in Regiments)
            {
                if (r.Parked || UnitStats.IsEngine(r.Type) || r.Watch) continue;
                if (r.Team == camp) { start += r.Initial; standing += r.Alive; }
                else if (r.Relief) relief += r.Alive;
            }
            if (ReliefCame && relief > standing * 0.5f)
                EndSiege(town, "Yardım ordusu geldi: saldıranlar kuşatmayı kaldırıp çekildi.");
            else if (start > 0 && standing <= start * WithdrawAt)
                EndSiege(town, "Saldıranlar askerinin çoğunu yitirdi: kuşatma kaldırıldı.");
            else if (Day >= Siege.Days)
                EndSiege(town, $"Şehir {Siege.Days} gün dayandı: saldıranlar kuşatmayı kaldırdı.");
            Raise(AlertKind.Day, town, Structures.Count > 0 ? Structures[0].Center : 0f, -1, $"{Day}. gün bitti", 0f);
        }

        private void EndSiege(int winner, string why)
        {
            SiegeWinner = winner;
            SiegeEnd = why;
        }

        /// <summary>
        /// The night's orders of both sides (action ids, WarSim.Night) resolved at once; then the next morning. An AI
        /// side's orders can be left null: its night AI picks them.
        /// </summary>
        public void Morning(List<string> townOrders, List<string> campOrders)
        {
            if (Siege == null || !Night || SiegeWinner >= 0) return;
            int town = TownTeam, camp = CampTeam;
            var orders = new List<string>[2];
            orders[town] = townOrders ?? NightAi(town);
            orders[camp] = campOrders ?? NightAi(camp);
            News.Clear();
            ResolveNight(orders); // (WarSim.Night)
            if (SiegeWinner >= 0) { MorningVersion++; return; }
            ClearField();
            Day++;
            DayStart = Time;
            Night = false;
            Withdrawn[camp] = false;
            ResetAssault(camp);
            AttackHold = Time + MorningHold;
            NoteDawn();
            MorningVersion++;
            Raise(AlertKind.Day, town, Structures.Count > 0 ? Structures[0].Center : 0f, -1,
                $"{Day}. gün başladı" + (Day == Siege.Days ? " (son gün)" : ""), 0f);
        }

        /// <summary>The field at dawn: the camp back at its spots, the town's men behind the walls, morale restored, no arrows in the air.</summary>
        private void ClearField()
        {
            Arrows.Clear();
            Stones.Clear();
            int town = TownTeam, camp = CampTeam;
            if (_sortie[town] != null)
            {
                var s = _sortie[town];
                EndSortie(town, s, Structures[s.Gate]);
            }
            float townMorale = Food[town] < 0f ? 0.6f : _halfRation ? 0.85f : 1f;
            foreach (var r in Regiments)
            {
                if (r.Alive == 0 || r.Parked) continue;
                r.Routing = false;
                r.Wavering = false;
                r.Shock = 0;
                r.Morale = r.Team == town ? townMorale : 1f;
                r.MoraleSeen = r.Alive;
            }
            // the camp: every regiment to its spot of the first morning (a regiment split off in the day to its parent's)
            foreach (var r in Regiments)
            {
                if (r.Team != camp || r.Alive == 0 || r.Parked) continue;
                if (!_camp.TryGetValue(r.Id, out var spot))
                    spot = r.Parent >= 0 && _camp.TryGetValue(r.Parent, out var ps) ? (ps.at + new float2(6f, 6f), ps.face) : (r.Anchor, r.Facing);
                OrderMove(r, spot.at, spot.face);
                r.Climbed = false;
                foreach (int i in r.Members) OnWall[i] = 0;
            }
            DeployNow(camp, false);
            // the town: whoever is outside the walls comes in (the relief stays where it is)
            if (TownSide != null)
            {
                var mid = TownMiddle(camp);
                foreach (var r in Regiments)
                {
                    if (r.Team != town || r.Alive == 0 || r.Parked || r.Relief || r.Climbed) continue;
                    if (TownSide[CellOf(r.Centroid)]) continue;
                    OrderMove(r, mid, r.Facing);
                }
                DeployNow(town, true);
            }
            // the outer gates shut for the night
            foreach (var st in Structures)
                if (st.Kind == Fortification.Gate && !st.Broken && !st.Inner && st.Team == town && (st.Open || st.WantOpen)) SetGateOpen(st, false);
        }

        /// <summary>The attacking AI plans the day afresh (the gate, the battering, a feint or none).</summary>
        private void ResetAssault(int team)
        {
            _phase[team] = SiegePhase.Bombard;
            _phaseAt[team] = -1f;
            _aiFocus[team] = null;
            _engineGuard[team] = -1;
            _aiBoarder[team] = -1;
            _aiBoardDone[team] = false;
            _aiClearer[team] = -1;
            _hasBatter[team] = false;
            _feint[team] = FeintState.Undecided;
            _feintRamAt[team] = -1f;
            _feintThere[team] = -1f;
            _feintMen[team].Clear();
            BattleSeed = (BattleSeed * 747796405u + 2891336453u) | 1u; // another day, another plan
            FeintChance = _forceFeint ? 1f : _feintChanceDefault;
            _forceFeint = false;
        }

        // ------------------------------------------------------------ helpers of the night's work

        /// <summary>Off the field, silently (no corpses, no losses): an engine not yet built, the relief on its way.</summary>
        private void Park(Regiment r)
        {
            r.Parked = true;
            foreach (int i in r.Members) { Alive[i] = 0; OnWall[i] = 0; }
            r.Alive = 0;
            if (_burned != null) _burned.Add(r.Id); // (not "burned" news when it was never there)
        }

        /// <summary>A regiment back on the field at `at`: its men whole (a rebuilt engine, the relief army).</summary>
        private void Revive(Regiment r, float2 at, float2 face)
        {
            var st = UnitStats.For(r.Type);
            int n = 0;
            foreach (int i in r.Members)
            {
                Alive[i] = 1;
                Hp[i] = st.Health;
                OnWall[i] = 0;
                Free[i] = 0;
                Vel[i] = 0f;
                n++;
            }
            r.Alive = n;
            r.Initial = math.max(r.Initial, n);
            r.Parked = false;
            r.Routing = false;
            r.Wavering = false;
            r.Morale = 1f;
            r.MoraleSeen = n;
            r.Climbed = false;
            r.GarrisonOn = -1;
            r.Docked = false;
            r.SiegeOn = -1;
            r.RamGate = -1;
            r.Ramming = false;
            r.Bombarding = false;
            r.Order = RegimentOrder.Move;
            r.Anchor = r.Target = SnapWalkable(at);
            r.Facing = r.TargetFacing = math.normalizesafe(face, new float2(0f, 1f));
            r.Waypoints.Clear();
            r.Trail.Clear();
            r.Snake = false;
            BuildFormField(r);
            SetFieldTo(r, r.Anchor);
            FitFiles(r);
            AssignSlots(r);
            foreach (int i in r.Members) Pos[i] = Walkable(Slot[i]) ? Slot[i] : SnapWalkable(Slot[i]);
            HoldNow(r);
            _burned.Remove(r.Id);
            Recount();
        }

        /// <summary>Men of a regiment lost in the night (a raid gone wrong): the nearest the enemy first does not matter here.</summary>
        private int KillMen(Regiment r, int men)
        {
            int k = 0;
            foreach (int i in r.Members)
            {
                if (k >= men) break;
                if (Alive[i] == 0) continue;
                Alive[i] = 0;
                OnWall[i] = 0;
                Losses[Team[i]]++;
                Corpses.Add((Pos[i], Team[i]));
                k++;
            }
            Recount();
            return k;
        }

        /// <summary>A breach walled up in the night (the cells of one breach, the nearest first; timber and rubble: weaker than stone).</summary>
        private int WallUpBreach(int most)
        {
            var open = new List<int>();
            for (int c = 0; c < W * H; c++) if (_breached != null && _breached[c] && StructureAt(c) != null && StructureAt(c).Team == TownTeam) open.Add(c);
            if (open.Count == 0) return 0;
            int first = open[0];
            var at = new float2(first % W, first / W);
            open.Sort((a, b) => math.distancesq(new float2(a % W, a / W), at).CompareTo(math.distancesq(new float2(b % W, b / W), at)));
            int n = 0;
            foreach (int c in open)
            {
                if (n >= most) break;
                if (CellCrowded(c)) continue;
                var st = StructureAt(c);
                WallUp(c);
                _cellHeight[c] = st.Height;
                _wallsDown[st.Team] = math.max(0, _wallsDown[st.Team] - 1);
                n++;
            }
            _wallGraphDirty = true;
            return n;
        }

        private bool CellCrowded(int c)
        {
            var p = new float2(c % W + 0.5f, c / W + 0.5f);
            for (int i = 0; i < Count; i++)
                if (Alive[i] == 1 && OnWall[i] == 0 && math.distancesq(Pos[i], p) < 0.8f) return true;
            return false;
        }

        /// <summary>Breached wall cells of the town (still open).</summary>
        public int OpenBreaches()
        {
            if (_breached == null) return 0;
            int n = 0;
            for (int c = 0; c < W * H; c++) if (_breached[c] && StructureAt(c) != null && StructureAt(c).Team == TownTeam) n++;
            return n;
        }

        /// <summary>A broken gate of the town shut again with timber (weaker than it was).</summary>
        private Structure RebuildGate()
        {
            foreach (var st in Structures)
            {
                if (st.Kind != Fortification.Gate || !st.Broken || st.Team != TownTeam) continue;
                st.Hp = st.MaxHp * 0.6f;
                Reclose(st);
                BuildGateAdjacency();
                return st;
            }
            return null;
        }

        /// <summary>The mine fired: a stretch of wall (`cells` of it) comes down where it was dug.</summary>
        private int Collapse(float2 at, int cells)
        {
            var list = new List<int>();
            foreach (var st in Structures)
            {
                if (st.Team != TownTeam || st.Kind == Fortification.Gate) continue;
                foreach (int c in st.Cells) if (!_breached[c]) list.Add(c);
            }
            if (list.Count == 0) return 0;
            list.Sort((a, b) => math.distancesq(new float2(a % W, a / W), at).CompareTo(math.distancesq(new float2(b % W, b / W), at)));
            int n = 0;
            foreach (int c in list)
            {
                if (n >= cells) break;
                Breach(c);
                n++;
            }
            return n;
        }

        // ------------------------------------------------------------ the relief army

        private void ReliefArrives()
        {
            ReliefCame = true;
            int town = TownTeam, camp = CampTeam;
            // from the edge of the map behind the camp: the far side of the camp from the town
            float2 campMid = 0f;
            int n = 0;
            foreach (var r in Regiments) if (r.Team == camp && r.Alive > 0) { campMid += r.Centroid; n++; }
            if (n == 0) return;
            campMid /= n;
            var townMid = TownMiddle(camp);
            var dir = math.normalizesafe(campMid - townMid, new float2(1f, 0f));
            float2 edge = campMid;
            for (int k = 0; k < 400; k++)
            {
                var q = edge + dir;
                if (q.x < 8f || q.y < 8f || q.x > W - 8f || q.y > H - 8f) break;
                edge = q;
            }
            edge = SnapWalkable(edge);
            var side = new float2(-dir.y, dir.x);
            int k2 = 0;
            foreach (int id in _reliefIds)
            {
                var r = Regiments[id];
                var spot = SnapWalkable(edge + side * ((k2 - (_reliefIds.Count - 1) * 0.5f) * 30f));
                Revive(r, spot, -dir);
                k2++;
            }
            _reliefThink = 0f;
            Raise(AlertKind.Relief, town, edge, -1, "Yardım ordusu geldi! Ordugâhın arkasından saldırıyor", 0f);
            Raise(AlertKind.Relief, camp, edge, -1, "Arkamızda bir ordu belirdi!", 0f);
        }

        /// <summary>The relief's own simple mind: each regiment at the nearest enemy it can see (or the camp's middle).</summary>
        private void ReliefAi(float dt)
        {
            if ((_reliefThink -= dt) > 0f) return;
            _reliefThink = 1.5f;
            int camp = CampTeam;
            foreach (int id in _reliefIds)
            {
                var r = Regiments[id];
                if (r.Alive == 0 || r.Routing) continue;
                Regiment foe = null;
                float bd = float.MaxValue;
                foreach (var e in Regiments)
                {
                    if (e.Team != camp || e.Alive == 0 || e.Climbed || e.Parked) continue;
                    if (TownSide != null && TownSide[CellOf(e.Centroid)]) continue; // the camp's men inside the town: the town's
                    float d = math.distancesq(e.Centroid, r.Centroid) * (UnitStats.IsEngine(e.Type) ? 0.6f : 1f);
                    if (d < bd) { bd = d; foe = e; }
                }
                if (foe == null) continue;
                if (r.Order == RegimentOrder.Charge && r.ChargeTarget == foe.Id) continue;
                OrderCharge(r, foe.Id);
            }
        }

        /// <summary>The relief's men alive (0 before it comes).</summary>
        public int ReliefStrength()
        {
            int n = 0;
            foreach (int id in _reliefIds) n += Regiments[id].Alive;
            return n;
        }
    }
}
