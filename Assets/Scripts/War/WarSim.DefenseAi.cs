using System.Collections.Generic;
using HordeSimulator.Map;
using Unity.Mathematics;

namespace HordeSimulator.War
{
    /// <summary>
    /// The scenario's orders for a defending AI: where in from out is, the gate expected, where the reserve waits,
    /// whether it may ride out and how it plays (its temper). The AI keeps to these and reacts within them.
    /// </summary>
    public class DefensePlan
    {
        /// <summary>A point well inside the walls (tells the town side of a gate from the country side).</summary>
        public float2 TownCenter;
        /// <summary>Structure id of the gate expected to be attacked (-1: whichever the enemy goes for).</summary>
        public int MainGate = -1;
        /// <summary>Move the weight of the defence to wherever the enemy really is (else it stays at MainGate).</summary>
        public bool FollowThreat = true;
        /// <summary>Where the reserve waits (null: behind the main gate).</summary>
        public float2? Reserve;
        /// <summary>May ride out against weakly guarded engines (open the gate, strike, come back, shut it).</summary>
        public bool Sorties = true;
        /// <summary>How it plays: the share kept in reserve, how many it sends where, whether it rides out.</summary>
        public DefenseStyle Style = DefenseStyle.Balanced;
    }

    /// <summary>
    /// The defending AI (M3), soldiers only. Every round it reads the enemy: how many of his men are making for
    /// each front (each gate, a siege tower at the wall, a breach), and shares its foot out to the fronts by that
    /// threat (enough, not everything: the main gate always keeps its share), keeping a reserve (horse first)
    /// behind the main gate. Archers all go up on the walls, more of them where the enemy is thicker. A front's
    /// regiments only fight enemies inside the town near their place; a regiment moves to another front only when
    /// its own has clearly more than it needs. It may sally against weakly guarded engines and falls back to the
    /// town's middle when the gate is lost. Its temper (DefensePlan.Style) changes the shares. Numbers:
    /// DefenseRules.
    /// </summary>
    public partial class WarSim
    {
        /// <summary>Per team: the scenario's defence plan; a team with a plan (and the AI on) defends.</summary>
        public readonly DefensePlan[] DefensePlans = new DefensePlan[2];

        private enum DefRole : byte { Wall, Front, Reserve, Sortie }
        private enum FrontKind : byte { Gate, Tower, Breach }

        /// <summary>A place the enemy can come in by, and what it needs.</summary>
        private class Front
        {
            public int Key;
            public FrontKind Kind;
            public float2 Point, In;          // where it is; the way into the town from it
            public Structure Gate, Wall;      // the gate (Gate) / the wall the tower lands on (Tower)
            public float Threat, Need;
            public int Have;
            public readonly List<Regiment> Men = new List<Regiment>();
            public readonly List<Regiment> Archers = new List<Regiment>();
        }

        private const int TowerKey = 100000, BreachKey = 200000, ClimbKey = 300000;

        private class SortieRun
        {
            public int Reg, Target, Gate, StartAlive;
            public float Start;
            public bool Out, Back;
        }

        private readonly Dictionary<int, DefRole>[] _defRole = { new Dictionary<int, DefRole>(), new Dictionary<int, DefRole>() };
        private readonly Dictionary<int, int>[] _defFront = { new Dictionary<int, int>(), new Dictionary<int, int>() };
        private readonly Dictionary<int, int>[] _defArcherFront = { new Dictionary<int, int>(), new Dictionary<int, int>() };
        private readonly Dictionary<int, FrontKind>[] _defFrontKind = { new Dictionary<int, FrontKind>(), new Dictionary<int, FrontKind>() };
        private readonly HashSet<int>[] _defNoWall = { new HashSet<int>(), new HashSet<int>() };
        private readonly int[] _defGate = { -1, -1 };
        private readonly Dictionary<int, int>[] _defStartAlive = { new Dictionary<int, int>(), new Dictionary<int, int>() };
        private readonly bool[] _defLastStand = new bool[2];
        private readonly float[] _sortieNext = new float[2];
        private readonly float[] _defNoWallRetry = new float[2];
        private readonly SortieRun[] _sortie = new SortieRun[2];

        /// <summary>What the AI is doing with a regiment (for the view): "sur", "kapı", "kule", "gedik", "yedek", "çıkış", "son hat".</summary>
        public string DefenseRoleOf(Regiment r)
        {
            if (r == null || DefensePlans[r.Team] == null || !_defRole[r.Team].TryGetValue(r.Id, out var role)) return null;
            if (_defLastStand[r.Team] && role != DefRole.Wall) return "son hat";
            if (role == DefRole.Front)
            {
                if (!_defFront[r.Team].TryGetValue(r.Id, out int key) || !_defFrontKind[r.Team].TryGetValue(key, out var kind)) return "hazırda";
                return kind == FrontKind.Tower ? "kule" : kind == FrontKind.Breach ? "gedik" : "kapı";
            }
            return role switch { DefRole.Wall => "sur", DefRole.Sortie => "çıkış", _ => "yedek" };
        }

        /// <summary>The gate the defence weighs most now (null if none).</summary>
        public Structure DefendedGate(int team) => _defGate[team] >= 0 ? Structures[_defGate[team]] : null;

        /// <summary>
        /// The defence laid out once by the plan, whoever commands the side (the battle's starting positions):
        /// archers up on the walls, the fronts manned by the threat, the reserve back. False if it has no plan or gate.
        /// </summary>
        /// <param name="walls">False (the player's side): nobody starts up on the walls; the regiments meant for
        /// them stand below, by their flights, and the player sends them up (2026-12-06, Yavuz).</param>
        public bool ArrangeDefense(int team, bool walls = true)
        {
            if (DefensePlans[team] == null) return false;
            bool gate = false;
            foreach (var st in Structures) if (st.Kind == Fortification.Gate && st.Team == team) gate = true;
            if (!gate) return false;
            _cmdFree = true; // setting out before the battle costs no commands (WarSim.Command)
            RunDefenseAi(team);
            _cmdFree = false;
            DeployNow(team, walls);
            return true;
        }

        /// <summary>
        /// The battle's starting positions: every regiment of the side that has just been sent somewhere stands
        /// there already (its men in their places, up on the wall if it was sent to hold one), instead of opening
        /// the battle with marching columns and route lines the player never drew.
        /// </summary>
        public void DeployNow(int team, bool walls = true)
        {
            // the ground the regiments that stay put stand on is taken (WarSim.Stance)
            _taken = new HashSet<int>();
            foreach (var r in Regiments)
            {
                if (r.Alive == 0 || (r.Team == team && r.Order == RegimentOrder.Move)) continue;
                foreach (int i in r.Members) if (Alive[i] == 1 && OnWall[i] == 0) _taken.Add(CellOf(Pos[i]));
            }
            foreach (var r in Regiments)
            {
                if (r.Team != team || r.Alive == 0 || r.Order != RegimentOrder.Move || r.Routing) continue;
                if (!walls && r.GarrisonOn >= 0)
                {
                    // below the wall, by the foot of its flight: up it only when the player says
                    if (Structures[r.GarrisonOn].Garrison == r.Id) Structures[r.GarrisonOn].Garrison = -1;
                    r.GarrisonOn = -1;
                    r.Stair = -1;
                }
                var dest = r.Destination;
                r.Waypoints.Clear();
                r.Anchor = dest;
                // its own block, whole, near the spot (not a thin line squeezed in, nobody in a house)
                if (r.GarrisonOn < 0) ChooseStance(r);
                dest = r.Anchor;
                r.Target = dest;
                r.Facing = r.TargetFacing;
                r.Snake = false;
                r.Trail.Clear();
                BuildFormField(r);
                SetFieldTo(r, dest);
                FitFiles(r);
                ReorderSlots(r);
                AssignSlots(r);
                foreach (int i in r.Members)
                {
                    if (Alive[i] == 0 || OnWall[i] == 1) continue;
                    Pos[i] = Walkable(Slot[i]) ? Slot[i] : SnapWalkable(Slot[i]); // never inside a house
                    Vel[i] = 0f;
                }
                // arrived (as MarchAnchor does it)
                var keep = r.TargetFacing;
                int garrison = r.GarrisonOn;
                if (garrison >= 0) r.GarrisonOn = -1;
                HoldNow(r);
                r.TargetFacing = keep;
                if (garrison >= 0)
                {
                    r.GarrisonOn = garrison;
                    Structures[garrison].Garrison = r.Id;
                    Climb(r, Structures[garrison], true); // the starting positions: up there already
                }
            }
        }

        private void RunDefenseAi(int team)
        {
            var plan = DefensePlans[team];
            var style = plan.Style;
            NewRegiments(team);
            var fronts = BuildFronts(team, plan);
            Front main = null;
            foreach (var f in fronts) if (f.Kind == FrontKind.Gate) { main = f; break; }
            if (main == null) { RunAiTeam(team); return; } // no gate to hold: fight in the open
            ScoreThreats(team, fronts, plan);
            main = MainFront(plan, fronts);
            _defGate[team] = main.Gate.Id;
            var inDir = main.In;
            var side = new float2(-inDir.y, inDir.x);
            var lineAt = SnapWalkable(main.Gate.Center + inDir * DefenseRules.LineDepth(style));

            // what each front needs: its threat in men, a share of the foot always at the main gate
            int groundMen = 0;
            foreach (var r in Regiments) if (IsGround(r, team)) groundMen += r.Alive;
            foreach (var f in fronts)
                f.Need = f.Threat * DefenseRules.NeedMul(style) *
                         (f.Kind == FrontKind.Gate ? DefenseRules.NeedGate : f.Kind == FrontKind.Tower ? DefenseRules.NeedTower : DefenseRules.NeedBreach);
            main.Need = math.max(main.Need, DefenseRules.MainGateShare * groundMen);

            bool lastStand = UpdateLastStand(team);
            if (!lastStand) StepSortie(team, plan, main.Gate, inDir, lineAt);
            var reserves = lastStand ? new List<Regiment>() : PickReserve(team, style);
            var standby = lastStand ? new List<Regiment>() : Allocate(team, fronts, main);
            // the reserve and the regiments no front needs now stand together behind the main gate
            var back = new List<Regiment>(reserves);
            back.AddRange(standby);
            // archers that found no way up try again now and then (a breach mended, a stair cleared, a new front)
            if ((_defNoWallRetry[team] -= 1.5f) <= 0f) { _defNoWallRetry[team] = DefenseRules.WallRetry; _defNoWall[team].Clear(); }
            PostArchers(team, fronts, main, lineAt, inDir);

            // the reserve behind the main gate (as a second line when the gate is giving way)
            bool failing = main.Gate.Broken || main.Gate.Hp < DefenseRules.SecondLineHp * main.Gate.MaxHp || RamAt(team, main.Gate);
            var reserveMid = plan.Reserve ?? main.Gate.Center + inDir *
                (failing ? DefenseRules.LineDepth(style) + DefenseRules.SecondLineDepth : DefenseRules.ReserveDepth);
            if (!lastStand) BarricadeAi(team, fronts, main, failing, inDir); // (WarSim.DefenseTools)
            MilitiaAi(team, plan, main);
            var standers = new List<Regiment>();
            if (lastStand) foreach (var r in Regiments) if (IsGround(r, team)) standers.Add(r);

            foreach (var r in Regiments)
            {
                if (!IsGround(r, team)) continue;
                if (!_defRole[team].TryGetValue(r.Id, out var role)) continue; // new this round (a militia band): placed next round
                if (role == DefRole.Sortie) continue;
                if (r.BuildBarricade >= 0) continue; // throwing up a barricade (WarSim.DefenseTools)

                float2 home, face;
                float leash;
                bool holdWall = false;
                if (lastStand)
                {
                    int k = standers.IndexOf(r);
                    home = SnapWalkable(plan.TownCenter + side * (k % 3 - 1) * DefenseRules.ReserveSpacing - inDir * (k / 3) * 8f);
                    face = -inDir;
                    leash = DefenseRules.ReserveLeash;
                }
                else if (role == DefRole.Reserve || standby.Contains(r))
                {
                    int k = back.IndexOf(r);
                    home = SnapWalkable(reserveMid + side * (k - (back.Count - 1) * 0.5f) * DefenseRules.ReserveSpacing);
                    face = -inDir;
                    leash = DefenseRules.ReserveLeash;
                }
                else
                {
                    var f = FrontOf(team, r, fronts) ?? main; // (a regiment new this round)
                    int k = f.Men.IndexOf(r);
                    leash = DefenseRules.GateLeash;
                    face = -f.In;
                    var fSide = new float2(-f.In.y, f.In.x);
                    int cols = math.min(3, f.Men.Count);
                    float col = (k % 3) - (cols - 1) * 0.5f;
                    if (f.Kind == FrontKind.Gate)
                        home = SnapWalkable(f.Gate.Center + f.In * (DefenseRules.LineDepth(style) + (k / 3) * 8f) + fSide * col * DefenseRules.FrontSpacing);
                    else if (f.Kind == FrontKind.Breach)
                        home = SnapWalkable(f.Point + f.In * (DefenseRules.BreachInset + (k / 3) * 8f) + fSide * col * DefenseRules.FrontSpacing);
                    else
                    {
                        // a tower: the first regiment up on the wall where the bridge lands, the others at the stairs below
                        if (k == 0 && f.Wall != null)
                        {
                            if (r.GarrisonOn == f.Wall.Id) holdWall = true;
                            else if (CmdCan(r, f.Point) && OrderGarrison(r, f.Wall, f.Point)) { holdWall = true; CmdUse(r, f.Point); }
                        }
                        home = TownSide != null && TownStairs(f.Point, out var foot) ? foot : SnapWalkable(f.Point + f.In * 4f);
                        home = SnapWalkable(home + f.In * 3f + fSide * col * DefenseRules.FrontSpacing * 0.6f);
                    }
                }
                if (holdWall) continue; // up there while the tower stands at the wall

                // an enemy inside the town, near enough their place, is fought; nobody follows him out of the town
                var e = NearestReachableEnemy(r);
                bool fight = e != null && math.distance(e.Centroid, home) <= leash &&
                             (InTown(e.Centroid, plan, main.Gate) || NearGateway(e.Centroid, team));
                if (fight)
                {
                    if ((r.Order != RegimentOrder.Charge || r.ChargeTarget != e.Id) && CmdOn(r, e.Id)) OrderCharge(r, e.Id);
                    continue;
                }
                GoTo(r, home, face); // to its place (and back inside, if a chase took it out)
            }
        }

        private static bool IsGroundType(Regiment r) => r.Type != UnitType.Archer && !UnitStats.IsEngine(r.Type);
        private bool IsGround(Regiment r, int team) => r.Team == team && r.Alive > 0 && IsGroundType(r) && !r.Watch && !r.Guard && !r.Relief;

        /// <summary>Regiments not seen before: archers to the walls, the rest to the fronts (the reserve is picked each round).</summary>
        private void NewRegiments(int team)
        {
            foreach (var r in Regiments)
            {
                if (r.Team != team || UnitStats.IsEngine(r.Type) || r.Watch || r.Guard || r.Relief || _defRole[team].ContainsKey(r.Id)) continue;
                _defStartAlive[team][r.Id] = r.Alive;
                _defRole[team][r.Id] = r.Type == UnitType.Archer ? DefRole.Wall : DefRole.Front;
            }
        }

        /// <summary>Every gate of ours; every enemy tower at (or nearly at) our wall; a breach; enemies already up on our walls.</summary>
        private List<Front> BuildFronts(int team, DefensePlan plan)
        {
            var l = new List<Front>();
            foreach (var st in Structures)
                if (st.Kind == Fortification.Gate && st.Team == team && !st.Inner)
                    l.Add(new Front { Key = st.Id, Kind = FrontKind.Gate, Gate = st, Point = st.Center, In = InDir(plan, st) });
            bool towerFront = false;
            foreach (var t in Regiments)
            {
                if (t.Team == team || t.Type != UnitType.SiegeTower || t.SiegeOn < 0 || Structures[t.SiegeOn].Team != team) continue;
                if (!t.Docked && (t.Alive == 0 || math.distance(t.Centroid, t.SiegeAccess) > DefenseRules.TowerPreempt)) continue;
                var wall = Structures[t.SiegeOn];
                var at = BridgeLanding(t, wall);
                l.Add(new Front { Key = TowerKey + t.Id, Kind = FrontKind.Tower, Wall = wall, Point = at, In = math.normalizesafe(plan.TownCenter - at, new float2(0f, 1f)) });
                towerFront = true;
            }
            if (!towerFront)
            {
                // the tower is gone but its men are up on our wall: still a front there
                var climbed = ClimbedEnemy(team);
                var wall = climbed != null ? OurWallNear(team, climbed.Centroid) : null;
                if (wall != null)
                    l.Add(new Front { Key = ClimbKey, Kind = FrontKind.Tower, Wall = wall, Point = climbed.Centroid, In = math.normalizesafe(plan.TownCenter - climbed.Centroid, new float2(0f, 1f)) });
            }
            int breach = NearestBreach(team);
            if (breach >= 0)
            {
                var b = new float2(breach % W + 0.5f, breach / W + 0.5f);
                l.Add(new Front { Key = BreachKey, Kind = FrontKind.Breach, Point = b, In = math.normalizesafe(plan.TownCenter - b, new float2(0f, 1f)) });
            }
            foreach (var f in l) _defFrontKind[team][f.Key] = f.Kind;
            return l;
        }

        /// <summary>
        /// Each enemy man counts against the front nearest him (fully when near, less when far off); the men waiting
        /// to board a tower against that tower; a ram against the gate it makes for. Men already inside the town are
        /// fought where they are, not counted.
        /// </summary>
        private void ScoreThreats(int team, List<Front> fronts, DefensePlan plan)
        {
            foreach (var e in Regiments)
            {
                if (e.Team == team || e.Alive == 0 || Hidden(team, e)) continue; // (unseen: not known to be there, WarSim.Vision)
                if (e.Type == UnitType.Catapult) continue; // nothing to meet from inside
                Front f = null;
                float w = 1f;
                if (e.Type == UnitType.Ram)
                {
                    if (e.RamGate >= 0) f = fronts.Find(x => x.Kind == FrontKind.Gate && x.Gate.Id == e.RamGate);
                    f ??= NearestFront(fronts, e.Centroid, true);
                    if (f != null) f.Threat += DefenseRules.RamThreat;
                    continue;
                }
                if (e.Type == UnitType.SiegeTower)
                {
                    f = fronts.Find(x => x.Key == TowerKey + e.Id);
                    if (f != null) f.Threat += e.Alive;
                    continue;
                }
                if (e.BoardTower >= 0) f = fronts.Find(x => x.Key == TowerKey + e.BoardTower);
                if (f == null)
                {
                    if (e.Climbed) { f = fronts.Find(x => x.Kind == FrontKind.Tower); if (f != null) f.Threat += e.Alive; continue; }
                    if (TownSide != null && TownSide[CellOf(e.Centroid)]) continue; // inside: fought on the spot
                    f = NearestFront(fronts, e.Centroid, false);
                    if (f == null) continue;
                    float d = math.distance(f.Point, e.Centroid);
                    w = math.clamp(1f - (d - DefenseRules.ThreatNear) / (DefenseRules.ThreatFar - DefenseRules.ThreatNear) * (1f - DefenseRules.ThreatMinWeight),
                                   DefenseRules.ThreatMinWeight, 1f);
                }
                f.Threat += e.Alive * w;
            }
        }

        private static Front NearestFront(List<Front> fronts, float2 p, bool gatesOnly)
        {
            Front best = null;
            float bd = float.MaxValue;
            foreach (var f in fronts)
            {
                if (gatesOnly && f.Kind != FrontKind.Gate) continue;
                float d = math.distancesq(f.Point, p);
                if (d < bd) { bd = d; best = f; }
            }
            return best;
        }

        /// <summary>The gate the defence weighs most: the most threatened (FollowThreat), else the scenario's.</summary>
        private Front MainFront(DefensePlan plan, List<Front> fronts)
        {
            Front planned = null, most = null;
            foreach (var f in fronts)
            {
                if (f.Kind != FrontKind.Gate) continue;
                if (f.Gate.Id == plan.MainGate) planned = f;
                if (most == null || f.Threat > most.Threat) most = f;
            }
            if (!plan.FollowThreat && planned != null) return planned;
            if (planned != null && most.Threat <= planned.Threat * 1.2f) return planned; // not clearly elsewhere: keep to the plan
            return most;
        }

        /// <summary>The reserve: a share of the foot and horse (horse first, then the smallest foot), kept as long as it still fits.</summary>
        private List<Regiment> PickReserve(int team, DefenseStyle style)
        {
            var ground = new List<Regiment>();
            foreach (var r in Regiments)
                if (IsGround(r, team) && _defRole[team][r.Id] != DefRole.Sortie) ground.Add(r);
            int want = ground.Count <= 1 ? 0 : math.max(1, (int)math.round(ground.Count * DefenseRules.ReserveShare(style)));
            var res = ground.FindAll(r => _defRole[team][r.Id] == DefRole.Reserve);
            // too many: the biggest go to the fronts
            res.Sort((a, b) => a.Alive.CompareTo(b.Alive));
            while (res.Count > want) { var r = res[res.Count - 1]; res.RemoveAt(res.Count - 1); _defRole[team][r.Id] = DefRole.Front; }
            if (res.Count < want)
            {
                var cand = ground.FindAll(r => _defRole[team][r.Id] == DefRole.Front);
                cand.Sort((a, b) =>
                {
                    int ca = a.Type == UnitType.Cavalry ? 0 : 1, cb = b.Type == UnitType.Cavalry ? 0 : 1;
                    return ca != cb ? ca.CompareTo(cb) : a.Alive.CompareTo(b.Alive);
                });
                for (int i = 0; i < cand.Count && res.Count < want; i++)
                {
                    _defRole[team][cand[i].Id] = DefRole.Reserve;
                    _defFront[team].Remove(cand[i].Id);
                    res.Add(cand[i]);
                }
            }
            return res;
        }

        /// <summary>
        /// The fronts' regiments: each keeps its front while it is needed there; a front with clearly more than it
        /// needs gives its smallest back; the free ones go where the shortfall is greatest (the nearest first). Those
        /// no front needs are returned: they wait behind the main gate ("hazırda").
        /// </summary>
        private List<Regiment> Allocate(int team, List<Front> fronts, Front main)
        {
            var free = new List<Regiment>();
            foreach (var r in Regiments)
            {
                if (!IsGround(r, team) || _defRole[team][r.Id] != DefRole.Front) continue;
                var f = _defFront[team].TryGetValue(r.Id, out int key) ? fronts.Find(x => x.Key == key) : null;
                if (f == null) { free.Add(r); continue; }
                f.Men.Add(r);
                f.Have += r.Alive;
            }
            foreach (var f in fronts)
            {
                f.Men.Sort((a, b) => a.Alive.CompareTo(b.Alive));
                int keep = f == main ? 1 : 0;
                while (f.Men.Count > keep)
                {
                    var s = f.Men[0];
                    bool spare = f.Need <= 0.5f ? f != main : f.Have - s.Alive >= f.Need * DefenseRules.ReleaseSlack;
                    if (f.Men.Count > MaxRegiments(f)) spare = true; // no room for more there
                    if (!spare) break;
                    f.Men.RemoveAt(0);
                    f.Have -= s.Alive;
                    free.Add(s);
                }
            }
            while (free.Count > 0)
            {
                Front worst = null;
                float gap = 0f;
                foreach (var f in fronts)
                    if (f.Need - f.Have > gap && f.Men.Count < MaxRegiments(f)) { gap = f.Need - f.Have; worst = f; }
                if (worst == null) break;
                Regiment pick = null;
                float bd = float.MaxValue;
                foreach (var r in free)
                {
                    float d = math.distancesq(r.Centroid, worst.Point);
                    if (d < bd) { bd = d; pick = r; }
                }
                free.Remove(pick);
                worst.Men.Add(pick);
                worst.Have += pick.Alive;
            }
            // no front needs the rest now: they wait behind the main gate with the reserve, ready to be sent
            foreach (var r in free) _defFront[team].Remove(r.Id);
            foreach (var f in fronts)
            {
                // the line keeps its order (the biggest in the middle of the first row)
                f.Men.Sort((a, b) => b.Alive.CompareTo(a.Alive));
                foreach (var r in f.Men) _defFront[team][r.Id] = f.Key;
            }
            return free;
        }

        private static int MaxRegiments(Front f) =>
            f.Kind == FrontKind.Gate ? DefenseRules.MaxGateRegiments : f.Kind == FrontKind.Tower ? DefenseRules.MaxTowerRegiments : DefenseRules.MaxBreachRegiments;

        private Front FrontOf(int team, Regiment r, List<Front> fronts)
        {
            foreach (var f in fronts) if (f.Men.Contains(r)) return f;
            return null;
        }

        /// <summary>
        /// Every archer regiment up on the walls: shared out to the gates and towers by their threat (the main gate
        /// never goes without), moved only when a front has more than its share and another fewer. With no way up:
        /// behind the main gate's line.
        /// </summary>
        private void PostArchers(int team, List<Front> fronts, Front main, float2 lineAt, float2 inDir)
        {
            var archers = new List<Regiment>();
            foreach (var r in Regiments)
                if (r.Team == team && r.Alive > 0 && r.Type == UnitType.Archer && !r.Watch && !r.Relief && !_defNoWall[team].Contains(r.Id)) archers.Add(r);
            var walled = fronts.FindAll(f => f.Kind != FrontKind.Breach);
            float sum = 0f;
            foreach (var f in walled) sum += f.Threat + (f == main ? 1f : 0f);
            // the share each front should have
            var wanted = new Dictionary<Front, int>();
            int given = 0;
            foreach (var f in walled)
            {
                int n = (int)math.floor(archers.Count * (f.Threat + (f == main ? 1f : 0f)) / math.max(1f, sum));
                wanted[f] = n;
                given += n;
            }
            while (given < archers.Count) { wanted[main]++; given++; } // the rest to the main gate
            var loose = new List<Regiment>();
            foreach (var r in archers)
            {
                var f = _defArcherFront[team].TryGetValue(r.Id, out int key) ? walled.Find(x => x.Key == key) : null;
                if (f == null) loose.Add(r);
                else f.Archers.Add(r);
            }
            foreach (var f in walled)
                while (f.Archers.Count > wanted[f]) { loose.Add(f.Archers[f.Archers.Count - 1]); f.Archers.RemoveAt(f.Archers.Count - 1); }
            foreach (var r in loose)
            {
                Front to = main;
                foreach (var f in walled) if (f.Archers.Count < wanted[f]) { to = f; break; }
                to.Archers.Add(r);
            }
            foreach (var f in walled)
            {
                var posts = WallsNear(team, f.Point);
                for (int k = 0; k < f.Archers.Count; k++)
                {
                    var r = f.Archers[k];
                    bool moved = !_defArcherFront[team].TryGetValue(r.Id, out int was) || was != f.Key;
                    _defArcherFront[team][r.Id] = f.Key;
                    if (posts.Count == 0) continue;
                    if (!moved && r.GarrisonOn >= 0) continue; // up there already, for this front
                    if (!Cmd(r, f.Point))
                    {
                        // no command to spare: it goes in a later round (still to be moved then)
                        if (moved) _defArcherFront[team].Remove(r.Id);
                        continue;
                    }
                    // its own stretch of wall (spread out), else the next one it can climb (some have no stairs on
                    // the town side: an outer gate's yard)
                    bool up = false;
                    for (int j = 0; j < posts.Count && !up; j++)
                    {
                        var post = posts[(k + j) % posts.Count];
                        up = r.GarrisonOn == post.Id || OrderGarrison(r, post, post.Center);
                    }
                    if (!up) _defNoWall[team].Add(r.Id);
                }
            }
            // archers with no way up: behind the main gate's line, shooting over it
            foreach (var r in Regiments)
                if (r.Team == team && r.Alive > 0 && r.Type == UnitType.Archer && _defNoWall[team].Contains(r.Id))
                    GoTo(r, SnapWalkable(lineAt + inDir * 5f), -inDir);
        }

        /// <summary>Our walls and towers near a point, nearest first.</summary>
        private List<Structure> WallsNear(int team, float2 p)
        {
            var l = new List<Structure>();
            foreach (var st in Structures)
                if (st.Team == team && st.Kind != Fortification.Gate && math.distance(st.Center, p) < DefenseRules.WallPostRange) l.Add(st);
            l.Sort((a, b) => math.distancesq(a.Center, p).CompareTo(math.distancesq(b.Center, p)));
            return l;
        }

        /// <summary>From the gate towards the town's middle.</summary>
        private static float2 InDir(DefensePlan plan, Structure gate) => math.normalizesafe(plan.TownCenter - gate.Center, new float2(0f, 1f));

        /// <summary>Inside the walls (the town side map if the scenario gave one, else this side of the gate held).</summary>
        private bool InTown(float2 p, DefensePlan plan, Structure gate)
        {
            if (TownSide != null) return TownSide[CellOf(p)];
            return math.dot(p - gate.Center, InDir(plan, gate)) > 1f;
        }

        /// <summary>In the mouth of one of our gates (the enemy pouring through it is fought there).</summary>
        private bool NearGateway(float2 p, int team)
        {
            foreach (var st in Structures)
                if (st.Kind == Fortification.Gate && st.Team == team && math.distance(st.Center, p) < 4f) return true;
            return false;
        }

        /// <summary>March there and stand facing `facing`, unless already there or on the way.</summary>
        private void GoTo(Regiment r, float2 at, float2 facing)
        {
            bool there = (r.Order == RegimentOrder.Move || r.Order == RegimentOrder.Hold) && r.GarrisonOn < 0 &&
                         (math.distance(r.Destination, at) < 4f || SetOutFor(r, at)); // set out near it at the start (WarSim.Stance)
            // standing near it already: not worth a command (WarSim.Command); else a minor one (reactions first)
            if (!there && r.Order == RegimentOrder.Hold && r.GarrisonOn < 0 && math.distance(r.Anchor, at) < 8f) return;
            if (!there && Cmd(r, at, true)) OrderMove(r, at, facing);
        }

        /// <summary>An enemy ram battering this gate.</summary>
        private bool RamAt(int team, Structure gate)
        {
            foreach (var r in Regiments)
                if (r.Team != team && r.Alive > 0 && r.Type == UnitType.Ram && r.RamGate == gate.Id && math.distance(r.Centroid, gate.Center) < 8f) return true;
            return false;
        }

        /// <summary>A gate down (or a breach) and our foot below LastStandShare of their start: the last stand (it lasts).</summary>
        private bool UpdateLastStand(int team)
        {
            if (_defLastStand[team]) return true;
            bool open = NearestBreach(team) >= 0;
            foreach (var st in Structures) if (st.Kind == Fortification.Gate && st.Team == team && st.Broken) open = true;
            if (!open) return false;
            int start = 0, now = 0;
            foreach (var r in Regiments)
            {
                if (r.Team != team || !IsGroundType(r)) continue;
                start += _defStartAlive[team].TryGetValue(r.Id, out int a) ? a : r.Alive;
                now += r.Alive;
            }
            if (start > 0 && now < DefenseRules.LastStandShare * start) _defLastStand[team] = true;
            return _defLastStand[team];
        }

        private Structure OurWallNear(int team, float2 p)
        {
            Structure best = null;
            float bd = 30f * 30f;
            foreach (var st in Structures)
            {
                if (st.Team != team || st.Kind == Fortification.Gate) continue;
                foreach (int c in st.Cells)
                {
                    float d = math.distancesq(new float2(c % W + 0.5f, c / W + 0.5f), p);
                    if (d < bd) { bd = d; best = st; }
                }
            }
            return best;
        }

        /// <summary>An enemy regiment up on our walls (off a siege tower's bridge).</summary>
        private Regiment ClimbedEnemy(int team)
        {
            foreach (var e in Regiments)
                if (e.Team != team && e.Alive > 0 && e.Climbed && e.GarrisonOn >= 0 && Structures[e.GarrisonOn].Team == team) return e;
            return null;
        }

        /// <summary>A breached cell of our walls, the one nearest the enemy's army (-1 if none).</summary>
        private int NearestBreach(int team)
        {
            if (_breached == null) return -1;
            float2 c = 0f;
            int n = 0;
            foreach (var r in Regiments)
                if (r.Team != team && r.Alive > 0 && !Hidden(team, r)) { c += r.Centroid * r.Alive; n += r.Alive; }
            if (n > 0) c /= n;
            int best = -1;
            float bd = float.MaxValue;
            foreach (var st in Structures)
            {
                if (st.Team != team) continue;
                foreach (int cell in st.Cells)
                {
                    if (!_breached[cell]) continue;
                    float d = math.distancesq(new float2(cell % W + 0.5f, cell / W + 0.5f), c);
                    if (d < bd) { bd = d; best = cell; }
                }
            }
            return best;
        }

        // ------------------------------------------------------------------ sorties

        private void StepSortie(int team, DefensePlan plan, Structure gate, float2 inDir, float2 lineAt)
        {
            var s = _sortie[team];
            if (s == null)
            {
                if (gate.WantOpen) OrderGate(gate, false); // open with nobody out: shut it
                if (!plan.Sorties || !DefenseRules.Sallies(plan.Style) || gate.Broken || Time < _sortieNext[team])
                {
                    SortieWhy = $"off {plan.Sorties} {plan.Style} {gate.Broken} next {_sortieNext[team]:0}";
                    return;
                }
                s = PlanSortie(team, plan);
                if (s == null) return;
                var door = Structures[s.Gate];
                if (!Cmd(Regiments[s.Reg], door.Center)) return; // the sally is one command (its steps follow)
                _sortie[team] = s;
                _defRole[team][s.Reg] = DefRole.Sortie;
                var r0 = Regiments[s.Reg];
                var dIn = InDir(plan, door);
                OrderMove(r0, SnapWalkable(door.Center + dIn * 3f), -dIn); // to the door
                OrderGate(door, true);
                return;
            }
            var r = Regiments[s.Reg];
            var st = Structures[s.Gate];
            var target = Regiments[s.Target];
            var sIn = InDir(plan, st);
            if (r.Alive == 0 || st.Broken)
            {
                EndSortie(team, s, st);
                return;
            }
            if (!s.Out && !s.Back)
            {
                if (!st.Open) return; // the door is still swinging open
                s.Out = true;
                OrderCharge(r, s.Target);
                return;
            }
            if (s.Out)
            {
                bool recall = target.Alive == 0 || Time - s.Start > DefenseRules.SortieMaxTime ||
                              r.Alive < s.StartAlive * (1f - DefenseRules.SortieLossShare) ||
                              EnemyMenNear(team, r.Centroid, DefenseRules.SortieDangerRadius, s.Target) > r.Alive;
                if (!recall)
                {
                    if (r.Order != RegimentOrder.Charge || r.ChargeTarget != s.Target) OrderCharge(r, s.Target);
                    return;
                }
                s.Out = false;
                s.Back = true;
                OrderMove(r, SnapWalkable(st.Center + sIn * 8f), -sIn, -1, true);
                return;
            }
            // coming back: shut the gate once every man is through
            foreach (int i in r.Members)
                if (Alive[i] == 1 && math.dot(Pos[i] - st.Center, sIn) < DefenseRules.SortieInside) return;
            EndSortie(team, s, st);
        }

        private void EndSortie(int team, SortieRun s, Structure gate)
        {
            OrderGate(gate, false);
            _defRole[team][s.Reg] = DefRole.Reserve;
            _sortie[team] = null;
            _sortieNext[team] = Time + DefenseRules.SortieCooldown;
        }

        /// <summary>
        /// A weakly guarded enemy engine, a reserve regiment strong enough for it, and the gate to ride out of: any
        /// of ours (a side gate as a sally port, 2026-12-07) whose way out to the engine is clear of the enemy
        /// (their archers shooting at the walls and the foot waiting for the breach stood in the way of every ride
        /// out of the main gate) and does not run back through the town.
        /// </summary>
        /// <summary>Why the last sortie plan came to nothing (for the dev tools).</summary>
        public string SortieWhy = "";
        private int _wayMen;

        private SortieRun PlanSortie(int team, DefensePlan plan)
        {
            // who goes: horse first, then the strongest reserve
            Regiment pick = null;
            foreach (var r in Regiments)
            {
                if (r.Team != team || r.Guard || r.Alive < DefenseRules.SortieMinMen || !IsGroundType(r)) continue;
                if (!_defRole[team].TryGetValue(r.Id, out var role) || role != DefRole.Reserve) continue;
                if (pick == null || (r.Type == UnitType.Cavalry && pick.Type != UnitType.Cavalry) ||
                    (r.Type == pick.Type && r.Alive > pick.Alive)) pick = r;
            }
            SortieWhy = "no reserve";
            if (pick == null) return null;
            SortieWhy = $"t{Time:0} {pick.Id}:";
            // (horse at engines: in, cut down the crews, out: half the odds will do)
            float odds = DefenseRules.SortieOdds(plan.Style) * (pick.Type == UnitType.Cavalry ? 0.5f : 1f);
            Regiment target = null;
            Structure door = null;
            float bestScore = float.MaxValue;
            foreach (var gate in Structures)
            {
                if (gate.Team != team || gate.Kind != HordeSimulator.Map.Fortification.Gate || gate.Broken) continue;
                // enemy foot at the door: opening it would let them in
                bool blocked = false;
                foreach (var e in Regiments)
                    if (e.Team != team && e.Alive > 0 && !UnitStats.IsEngine(e.Type) && !Hidden(team, e) && math.distance(e.Centroid, gate.Center) < DefenseRules.SortieGateClear) blocked = true;
                if (blocked) { SortieWhy += $" g{gate.Id}:door"; continue; }
                var outside = gate.Center - InDir(plan, gate) * 4f;
                foreach (var e in Regiments)
                {
                    if (e.Team == team || e.Alive == 0 || !UnitStats.IsEngine(e.Type) || Hidden(team, e)) continue;
                    float d = math.distance(e.Centroid, gate.Center);
                    if (d > DefenseRules.SortieRange) continue;
                    int g = EnemyMenNear(team, e.Centroid, DefenseRules.SortieGuardRadius);
                    if (pick.Alive < g * odds) { SortieWhy += $" g{gate.Id}#{e.Id}:guard{g}"; continue; }
                    if (!SortieWayClear(team, outside, e, pick.Alive)) { SortieWhy += $" g{gate.Id}#{e.Id}:way{_wayMen}"; continue; }
                    float score = g * 10f + d;
                    if (score < bestScore) { bestScore = score; target = e; door = gate; }
                }
            }
            if (target == null) return null;
            return new SortieRun { Reg = pick.Id, Target = target.Id, Gate = door.Id, StartAlive = pick.Alive, Start = Time };
        }

        /// <summary>
        /// The straight ride from just outside a gate to an engine: not back through the town, and with few enemy
        /// men (the engine's own guard aside, weighed apart) near it.
        /// </summary>
        private bool SortieWayClear(int team, float2 from, Regiment engine, int riders)
        {
            var to = engine.Centroid;
            float len = math.distance(from, to);
            var dir = math.normalizesafe(to - from);
            float stop = len - DefenseRules.SortieGuardRadius; // the guard round the engine is counted apart
            if (stop <= 0f) return true;
            _wayMen = -1;
            for (float t = 10f; t < stop; t += 3f) // (past the gatehouse and any barbican in front of it)
            {
                var p = from + dir * t;
                int c = CellOf(p);
                if (c < 0 || (TownSide != null && TownSide[c])) return false;
            }
            float rad = DefenseRules.SortiePathRadius, rad2 = rad * rad;
            int men = 0;
            foreach (var e in Regiments)
            {
                if (e.Team == team || e.Alive == 0 || UnitStats.IsEngine(e.Type) || e.Climbed || Hidden(team, e)) continue;
                if (SegDist(e.Centroid, from, dir, stop) > rad + 30f) continue;
                foreach (int i in e.Members)
                    if (Alive[i] == 1 && OnWall[i] == 0 && SegDist(Pos[i], from, dir, stop) < rad) men++;
            }
            _wayMen = men;
            return men <= riders * DefenseRules.SortiePathShare;
        }

        private static float SegDist(float2 p, float2 from, float2 dir, float len)
        {
            float t = math.clamp(math.dot(p - from, dir), 0f, len);
            return math.distance(p, from + dir * t);
        }

        /// <summary>Enemy soldiers on the ground (not engine crews) within `radius` of p, not counting regiment `except`.</summary>
        private int EnemyMenNear(int team, float2 p, float radius, int except = -1)
        {
            int n = 0;
            foreach (var e in Regiments)
            {
                if (e.Team == team || e.Alive == 0 || UnitStats.IsEngine(e.Type) || e.Id == except || Hidden(team, e)) continue;
                if (math.distance(e.Centroid, p) > radius + 10f) continue;
                foreach (int i in e.Members)
                    if (Alive[i] == 1 && OnWall[i] == 0 && math.distancesq(Pos[i], p) < radius * radius) n++;
            }
            return n;
        }
    }
}
