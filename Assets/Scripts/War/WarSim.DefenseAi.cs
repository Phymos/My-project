using System.Collections.Generic;
using HordeSimulator.Map;
using Unity.Mathematics;

namespace HordeSimulator.War
{
    /// <summary>
    /// The scenario's orders for a defending AI: which gate to hold, where in from out is, where the reserve
    /// waits and whether it may ride out. The AI keeps to these and reacts within them.
    /// </summary>
    public class DefensePlan
    {
        /// <summary>A point well inside the walls (tells the town side of a gate from the country side).</summary>
        public float2 TownCenter;
        /// <summary>Structure id of the gate to hold (-1: the one the enemy goes for).</summary>
        public int MainGate = -1;
        /// <summary>Shift the defence to the gate the enemy really attacks (a ram at it, their army before it).</summary>
        public bool FollowThreat = true;
        /// <summary>Where the reserve waits (null: behind the gate held).</summary>
        public float2? Reserve;
        /// <summary>May ride out against weakly guarded engines (open the gate, strike, come back, shut it).</summary>
        public bool Sorties = true;
    }

    /// <summary>
    /// The defending AI (M3), soldiers only: archers man the walls by the gate held; the biggest foot form the
    /// gate line behind it and fight what comes through (not far from their place); the reserve waits further
    /// back and goes where the walls fail: a breach, a siege tower's bridge, enemies loose in the streets. Against
    /// a weakly guarded engine near the gate it may sally: the gate opens (DefenseRules.GateOpenTime), a regiment
    /// strikes and comes back, the gate shuts. Rules and numbers: DefenseRules.
    /// </summary>
    public partial class WarSim
    {
        /// <summary>Per team: the scenario's defence plan; a team with a plan (and the AI on) defends.</summary>
        public readonly DefensePlan[] DefensePlans = new DefensePlan[2];

        private enum DefRole : byte { Wall, GateLine, Reserve, Sortie, GateGuard }

        private class SortieRun
        {
            public int Reg, Target, Gate, StartAlive;
            public float Start;
            public bool Out, Back;
        }

        private readonly Dictionary<int, DefRole>[] _defRole = { new Dictionary<int, DefRole>(), new Dictionary<int, DefRole>() };
        private readonly Dictionary<int, int>[] _defGuardGate = { new Dictionary<int, int>(), new Dictionary<int, int>() };
        private readonly HashSet<int>[] _defNoWall = { new HashSet<int>(), new HashSet<int>() };
        private readonly int[] _defGate = { -1, -1 };
        private readonly int[] _defWallHelp = { -1, -1 };
        private readonly Dictionary<int, int>[] _defStartAlive = { new Dictionary<int, int>(), new Dictionary<int, int>() };
        private readonly bool[] _defLastStand = new bool[2];
        private readonly float[] _defReplan = new float[2];
        private readonly float[] _sortieNext = new float[2];
        private readonly SortieRun[] _sortie = new SortieRun[2];

        /// <summary>What the AI is doing with a regiment (for the view): "sur", "kapı", "yedek", "çıkış".</summary>
        public string DefenseRoleOf(Regiment r)
        {
            if (r == null || DefensePlans[r.Team] == null || !_defRole[r.Team].TryGetValue(r.Id, out var role)) return null;
            if (_defLastStand[r.Team] && role != DefRole.Wall) return "son hat";
            return role switch { DefRole.Wall => "sur", DefRole.GateLine => "kapı", DefRole.Sortie => "çıkış", DefRole.GateGuard => "muhafız", _ => "yedek" };
        }

        /// <summary>The gate the defence is holding now (null if none).</summary>
        public Structure DefendedGate(int team) => _defGate[team] >= 0 ? Structures[_defGate[team]] : null;

        private void RunDefenseAi(int team)
        {
            var plan = DefensePlans[team];
            var gate = PickDefendedGate(team, plan);
            if (gate == null) { RunAiTeam(team); return; } // nothing to hold: fight in the open
            var inDir = InDir(plan, gate);
            var lineAt = SnapWalkable(gate.Center + inDir * DefenseRules.GateLineDepth);
            AssignRoles(team);

            // the reserve: well back from the gate, towards the town's middle, side by side
            var reserves = new List<Regiment>();
            foreach (var r in Regiments)
                if (r.Team == team && r.Alive > 0 && _defRole[team].TryGetValue(r.Id, out var ro) && ro == DefRole.Reserve) reserves.Add(r);
            float back = math.max(DefenseRules.ReserveDepth, DefenseRules.ReserveTowardsMiddle * math.distance(gate.Center, plan.TownCenter));
            var reserveMid = plan.Reserve ?? gate.Center + inDir * back;
            var side = new float2(-inDir.y, inDir.x);
            var breach = NearestBreach(team);

            // the gate is giving way (or gone): the reserve comes up behind the gate line as a second line, and the
            // guards of quiet gates come to help
            bool failing = gate.Broken || gate.Hp < DefenseRules.SecondLineHp * gate.MaxHp || RamAt(team, gate);
            var secondAt = gate.Center + inDir * (DefenseRules.GateLineDepth + DefenseRules.SecondLineDepth);
            if (gate.Broken || breach >= 0)
                foreach (var r in Regiments)
                    if (r.Team == team && r.Alive > 0 && _defRole[team].TryGetValue(r.Id, out var ro) && ro == DefRole.GateGuard &&
                        _defGuardGate[team].TryGetValue(r.Id, out int g) && EnemyMenNear(team, Structures[g].Center, DefenseRules.GuardQuietRadius) == 0)
                        reserves.Add(r);
            // the gate line is beaten: everyone falls back to the town's middle and holds there together
            bool lastStand = UpdateLastStand(team, gate);
            var standers = new List<Regiment>();
            if (lastStand)
                foreach (var r in Regiments)
                    if (r.Team == team && r.Alive > 0 && r.Type != UnitType.Archer && !UnitStats.IsEngine(r.Type)) standers.Add(r);

            // where the walls fail: an enemy up on our wall, or a siege tower rolling up to it (meet it at the
            // spot its bridge will land, before it is down)
            var climbed = ClimbedEnemy(team);
            Structure threatWall = null;
            float2 threatAt = 0f;
            if (climbed != null) { threatWall = OurWallNear(team, climbed.Centroid); threatAt = climbed.Centroid; }
            else
            {
                var tower = IncomingTower(team);
                if (tower != null) { threatWall = Structures[tower.SiegeOn]; threatAt = BridgeLanding(tower, threatWall); }
            }
            if (_defWallHelp[team] >= 0 && (threatWall == null || lastStand || Regiments[_defWallHelp[team]].Alive == 0)) _defWallHelp[team] = -1;

            if (!lastStand) StepSortie(team, plan, gate, inDir, lineAt);

            var wallPosts = WallPosts(team, gate);
            int archer = 0;
            foreach (var r in Regiments)
            {
                if (r.Team != team || r.Alive == 0 || UnitStats.IsEngine(r.Type)) continue;
                var role = _defRole[team][r.Id];
                if (role == DefRole.Sortie) continue;
                if (role == DefRole.Wall && !_defNoWall[team].Contains(r.Id))
                {
                    // up on the walls by the gate, spread along them; they shoot by themselves at whoever is nearest
                    var post = wallPosts.Count > 0 ? wallPosts[archer++ % wallPosts.Count] : null;
                    if (post == null || (r.GarrisonOn >= 0 && math.distance(Structures[r.GarrisonOn].Center, post.Center) < 20f)) continue;
                    if (!OrderGarrison(r, post, post.Center)) _defNoWall[team].Add(r.Id); // no way up: behind the gate line instead
                    continue;
                }
                if (r.Type == UnitType.Archer)
                {
                    // archers with no wall: behind the gate line, they shoot over it
                    GoTo(r, SnapWalkable(lineAt + inDir * 5f), -inDir);
                    continue;
                }

                // this regiment's place and how far from it it fights
                float2 home, face;
                float leash;
                Structure held = gate;
                bool backing = reserves.Contains(r);
                if (lastStand)
                {
                    int k = standers.IndexOf(r);
                    int row = k / 3, col = k % 3;
                    home = SnapWalkable(plan.TownCenter + side * (col - 1) * DefenseRules.ReserveSpacing - inDir * row * 8f);
                    face = -inDir;
                    leash = DefenseRules.ReserveLeash;
                }
                else if (role == DefRole.GateLine) { home = lineAt; face = -inDir; leash = DefenseRules.GateLeash; }
                else if (role == DefRole.GateGuard && !backing && _defGuardGate[team].TryGetValue(r.Id, out int gid))
                {
                    held = Structures[gid];
                    var gIn = InDir(plan, held);
                    home = SnapWalkable(held.Center + gIn * DefenseRules.GateLineDepth);
                    face = -gIn;
                    leash = DefenseRules.GateLeash;
                }
                else
                {
                    int k = reserves.IndexOf(r);
                    var mid = failing ? secondAt : reserveMid;
                    home = SnapWalkable(mid + side * (k - (reserves.Count - 1) * 0.5f) * DefenseRules.ReserveSpacing);
                    face = -inDir;
                    leash = DefenseRules.ReserveLeash;
                }

                // the regiment holding the wall against a tower stays up there while the threat lasts
                if (r.GarrisonOn >= 0 && r.Id == _defWallHelp[team]) continue;
                // an enemy inside the town, near enough their place, is fought; nobody follows him out of the town
                var e = NearestReachableEnemy(r);
                bool fight = e != null && math.distance(e.Centroid, home) <= leash &&
                             (InTown(e.Centroid, plan, held) || math.distance(e.Centroid, held.Center) < 4f);
                if (fight)
                {
                    if (r.Order != RegimentOrder.Charge || r.ChargeTarget != e.Id) OrderCharge(r, e.Id);
                    continue;
                }
                if (role == DefRole.Reserve && !lastStand)
                {
                    // a tower at the wall (or its men up on it): one reserve regiment up onto that wall
                    if (threatWall != null && (_defWallHelp[team] < 0 || _defWallHelp[team] == r.Id))
                    {
                        if (r.GarrisonOn == threatWall.Id || OrderGarrison(r, threatWall, threatAt))
                        {
                            _defWallHelp[team] = r.Id;
                            continue;
                        }
                    }
                    // a breach: stand just inside it, facing out
                    if (breach >= 0)
                    {
                        var b = new float2(breach % W + 0.5f, breach / W + 0.5f);
                        var bIn = math.normalizesafe(plan.TownCenter - b, inDir);
                        GoTo(r, SnapWalkable(b + bIn * DefenseRules.BreachInset), -bIn);
                        continue;
                    }
                }
                GoTo(r, home, face); // back to its place (and back inside, if a chase took it out)
            }
        }

        /// <summary>From the gate towards the town's middle.</summary>
        private static float2 InDir(DefensePlan plan, Structure gate) => math.normalizesafe(plan.TownCenter - gate.Center, new float2(0f, 1f));

        /// <summary>Inside the walls (the town side map if the scenario gave one, else this side of the gate held).</summary>
        private bool InTown(float2 p, DefensePlan plan, Structure gate)
        {
            if (TownSide != null) return TownSide[CellOf(p)];
            return math.dot(p - gate.Center, InDir(plan, gate)) > 1f;
        }

        /// <summary>March there and stand facing `facing`, unless already there or on the way.</summary>
        private void GoTo(Regiment r, float2 at, float2 facing)
        {
            bool there = (r.Order == RegimentOrder.Move || r.Order == RegimentOrder.Hold) && r.GarrisonOn < 0 && math.distance(r.Destination, at) < 4f;
            if (!there) OrderMove(r, at, facing);
        }

        /// <summary>The scenario's gate, or (FollowThreat) the one the enemy really attacks.</summary>
        private Structure PickDefendedGate(int team, DefensePlan plan)
        {
            var cur = _defGate[team] >= 0 ? Structures[_defGate[team]] : null;
            if (cur == null && plan.MainGate >= 0 && plan.MainGate < Structures.Count) cur = Structures[plan.MainGate];
            if (cur == null || (plan.FollowThreat && (_defReplan[team] -= 1.5f) <= 0f))
            {
                _defReplan[team] = DefenseRules.ThreatReplan;
                var threat = ThreatenedGate(team);
                if (threat != null && (cur == null || plan.FollowThreat)) cur = threat;
            }
            if (cur != null && cur.Id != _defGate[team])
            {
                // the defence moves: the archers find their new walls
                _defGate[team] = cur.Id;
                _defNoWall[team].Clear();
            }
            return cur;
        }

        /// <summary>Our gate the enemy goes for: the one a ram is at, else the one nearest their army.</summary>
        private Structure ThreatenedGate(int team)
        {
            foreach (var r in Regiments)
                if (r.Team != team && r.Alive > 0 && r.Type == UnitType.Ram && r.RamGate >= 0 && Structures[r.RamGate].Team == team)
                    return Structures[r.RamGate];
            float2 c = 0f;
            int n = 0;
            foreach (var r in Regiments)
                if (r.Team != team && r.Alive > 0) { c += r.Centroid * r.Alive; n += r.Alive; }
            if (n == 0) return null;
            c /= n;
            Structure best = null;
            float bd = float.MaxValue;
            foreach (var st in Structures)
            {
                if (st.Kind != Fortification.Gate || st.Team != team) continue;
                float d = math.distancesq(st.Center, c);
                if (d < bd) { bd = d; best = st; }
            }
            return best;
        }

        /// <summary>Roles of regiments not seen before: archers to the walls, the biggest foot to the gate, the rest in reserve.</summary>
        private void AssignRoles(int team)
        {
            var roles = _defRole[team];
            var fresh = new List<Regiment>();
            int line = 0;
            foreach (var r in Regiments)
            {
                if (r.Team != team || UnitStats.IsEngine(r.Type)) continue;
                if (roles.TryGetValue(r.Id, out var role)) { if (role == DefRole.GateLine && r.Alive > 0) line++; continue; }
                _defStartAlive[team][r.Id] = r.Alive;
                if (r.Type == UnitType.Archer) roles[r.Id] = DefRole.Wall;
                else fresh.Add(r);
            }
            fresh.Sort((a, b) => b.Alive.CompareTo(a.Alive));
            int footLeft = 0;
            foreach (var r in fresh) if (IsLineFoot(r)) footLeft++;
            foreach (var r in fresh)
            {
                if (IsLineFoot(r) && line < DefenseRules.GateLineRegiments) { roles[r.Id] = DefRole.GateLine; line++; footLeft--; }
                else roles[r.Id] = DefRole.Reserve;
            }
            // the other gates: a guard each (the smallest foot first), as long as the reserve keeps some foot
            var guarded = new HashSet<int>(_defGuardGate[team].Values);
            var otherGates = new List<Structure>();
            foreach (var st in Structures)
                if (st.Kind == Fortification.Gate && st.Team == team && st.Id != _defGate[team] && !guarded.Contains(st.Id)) otherGates.Add(st);
            for (int k = fresh.Count - 1; k >= 0 && otherGates.Count > 0; k--)
            {
                var r = fresh[k];
                if (!IsLineFoot(r) || roles[r.Id] != DefRole.Reserve || footLeft <= DefenseRules.ReserveKeep) continue;
                roles[r.Id] = DefRole.GateGuard;
                _defGuardGate[team][r.Id] = otherGates[0].Id;
                otherGates.RemoveAt(0);
                footLeft--;
            }
        }

        /// <summary>An enemy ram battering this gate.</summary>
        private bool RamAt(int team, Structure gate)
        {
            foreach (var r in Regiments)
                if (r.Team != team && r.Alive > 0 && r.Type == UnitType.Ram && r.RamGate == gate.Id && math.distance(r.Centroid, gate.Center) < 8f) return true;
            return false;
        }

        /// <summary>An enemy siege tower against one of our walls: docked, or rolling up and this near its dock.</summary>
        private Regiment IncomingTower(int team)
        {
            foreach (var t in Regiments)
            {
                if (t.Team == team || t.Type != UnitType.SiegeTower || t.SiegeOn < 0 || Structures[t.SiegeOn].Team != team) continue;
                if (t.Docked || (t.Alive > 0 && math.distance(t.Centroid, t.SiegeAccess) < DefenseRules.TowerPreempt)) return t;
            }
            return null;
        }

        /// <summary>The gate is down and its line has lost most of its men: the last stand (it lasts).</summary>
        private bool UpdateLastStand(int team, Structure gate)
        {
            if (_defLastStand[team]) return true;
            if (!gate.Broken) return false;
            int start = 0, now = 0;
            foreach (var r in Regiments)
            {
                if (r.Team != team || !_defRole[team].TryGetValue(r.Id, out var role) || role != DefRole.GateLine) continue;
                start += _defStartAlive[team].TryGetValue(r.Id, out int a) ? a : r.Alive;
                now += r.Alive;
            }
            if (start > 0 && now < DefenseRules.LastStandShare * start) _defLastStand[team] = true;
            return _defLastStand[team];
        }

        private static bool IsLineFoot(Regiment r) => (r.Type == UnitType.Shield || r.Type == UnitType.Spear) && r.Parent < 0;

        /// <summary>Our walls and towers near the gate, nearest first (the archers' posts).</summary>
        private List<Structure> WallPosts(int team, Structure gate)
        {
            var l = new List<Structure>();
            foreach (var st in Structures)
                if (st.Team == team && st.Kind != Fortification.Gate && math.distance(st.Center, gate.Center) < DefenseRules.WallPostRange) l.Add(st);
            l.Sort((a, b) => math.distancesq(a.Center, gate.Center).CompareTo(math.distancesq(b.Center, gate.Center)));
            return l;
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
                if (e.Team != team && e.Alive > 0 && e.Climbed) return e;
            return null;
        }

        /// <summary>A breached cell of our walls, the one nearest the enemy's army (-1 if none).</summary>
        private int NearestBreach(int team)
        {
            if (_breached == null) return -1;
            float2 c = 0f;
            int n = 0;
            foreach (var r in Regiments)
                if (r.Team != team && r.Alive > 0) { c += r.Centroid * r.Alive; n += r.Alive; }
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
                if (!plan.Sorties || gate.Broken || Time < _sortieNext[team]) return;
                s = PlanSortie(team, gate);
                if (s == null) return;
                _sortie[team] = s;
                _defRole[team][s.Reg] = DefRole.Sortie;
                var r0 = Regiments[s.Reg];
                OrderMove(r0, SnapWalkable(gate.Center + inDir * 3f), -inDir); // to the door
                OrderGate(gate, true);
                return;
            }
            var r = Regiments[s.Reg];
            var st = Structures[s.Gate];
            var target = Regiments[s.Target];
            bool dead = r.Alive == 0;
            if (dead || st.Broken)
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
                              EnemyMenNear(team, r.Centroid, DefenseRules.SortieDangerRadius) > r.Alive;
                if (!recall)
                {
                    if (r.Order != RegimentOrder.Charge || r.ChargeTarget != s.Target) OrderCharge(r, s.Target);
                    return;
                }
                s.Out = false;
                s.Back = true;
                OrderMove(r, lineAt, -inDir, -1, true);
                return;
            }
            // coming back: shut the gate once every man is through
            foreach (int i in r.Members)
                if (Alive[i] == 1 && math.dot(Pos[i] - st.Center, inDir) < DefenseRules.SortieInside) return;
            EndSortie(team, s, st);
        }

        private void EndSortie(int team, SortieRun s, Structure gate)
        {
            OrderGate(gate, false);
            _defRole[team][s.Reg] = DefRole.Reserve;
            _sortie[team] = null;
            _sortieNext[team] = Time + DefenseRules.SortieCooldown;
        }

        /// <summary>A weakly guarded enemy engine near the gate and a reserve regiment strong enough for it.</summary>
        private SortieRun PlanSortie(int team, Structure gate)
        {
            // enemy foot at the door: opening it would let them in
            foreach (var e in Regiments)
                if (e.Team != team && e.Alive > 0 && !UnitStats.IsEngine(e.Type) && math.distance(e.Centroid, gate.Center) < DefenseRules.SortieGateClear) return null;
            Regiment engine = null;
            int guards = 0;
            float bestScore = float.MaxValue;
            foreach (var e in Regiments)
            {
                if (e.Team == team || e.Alive == 0 || !UnitStats.IsEngine(e.Type)) continue;
                float d = math.distance(e.Centroid, gate.Center);
                if (d > DefenseRules.SortieRange) continue;
                int g = EnemyMenNear(team, e.Centroid, DefenseRules.SortieGuardRadius);
                float score = g * 10f + d;
                if (score < bestScore) { bestScore = score; engine = e; guards = g; }
            }
            if (engine == null) return null;
            Regiment pick = null;
            foreach (var r in Regiments)
            {
                if (r.Team != team || r.Alive < DefenseRules.SortieMinMen || r.Type == UnitType.Archer || UnitStats.IsEngine(r.Type)) continue;
                if (!_defRole[team].TryGetValue(r.Id, out var role) || role != DefRole.Reserve || r.Alive < guards * DefenseRules.SortieOdds) continue;
                // horse first, then the strongest
                if (pick == null || (r.Type == UnitType.Cavalry && pick.Type != UnitType.Cavalry) ||
                    (r.Type == pick.Type && r.Alive > pick.Alive)) pick = r;
            }
            if (pick == null) return null;
            return new SortieRun { Reg = pick.Id, Target = engine.Id, Gate = gate.Id, StartAlive = pick.Alive, Start = Time };
        }

        /// <summary>Enemy soldiers on the ground (not engine crews) within `radius` of p.</summary>
        private int EnemyMenNear(int team, float2 p, float radius)
        {
            int n = 0;
            foreach (var e in Regiments)
            {
                if (e.Team == team || e.Alive == 0 || UnitStats.IsEngine(e.Type)) continue;
                if (math.distance(e.Centroid, p) > radius + 10f) continue;
                foreach (int i in e.Members)
                    if (Alive[i] == 1 && OnWall[i] == 0 && math.distancesq(Pos[i], p) < radius * radius) n++;
            }
            return n;
        }
    }
}
