using System.Collections.Generic;
using Unity.Mathematics;
using Fortification = HordeSimulator.Map.Fortification;

namespace HordeSimulator.War
{
    /// <summary>
    /// Timed actions (2026-12-06, Yavuz: "we give the order and only watch"): a few tools that turn a fight when used
    /// at the right moment, each with its wait. The question they put to the player is "when?".
    ///
    /// - Boiling oil (X, cursor on your gate): the men under the gate burn: OilDamage, less further out, the
    ///   rams' crews too (the roof does not stop it); the regiments hit are shaken. Someone of yours must be at the
    ///   gate (up on the wall by it, or behind it). Every OilEvery seconds per gate.
    /// - "Fire now!" (Z, archers picked): every archer of the regiment looses at once, the arrows VolleyMul as hard;
    ///   the regiment struck is shaken. Every VolleyEvery seconds per regiment.
    /// - Sortie (T, cursor on your gate, regiments picked): the gate opens and the regiments, heartened, charge the
    ///   nearest enemy outside as soon as it stands open; once they are all back in (or dead) it shuts by itself.
    /// - Barricade (R, foot picked): the men throw up a barricade across the street (or a breach: rubble is fine)
    ///   under the cursor: SoldierBarricadeTime seconds of work with them beside it, not while fighting.
    /// Deterministic: battle time only.
    /// </summary>
    public partial class WarSim
    {
        public const float OilEvery = 45f, OilDamage = 130f, OilReach = 4.5f, OilManNear = 7f;
        public const float VolleyEvery = 30f, VolleyTime = 2.5f, VolleyMul = 1.6f;
        public const float SortieLift = 0.15f, SortieShutAfter = 8f;
        public const float SoldierBarricadeTime = 12f;

        private float[] _oilReady;
        /// <summary>Where oil was poured this step (for the view: steam and a dark stain).</summary>
        private readonly List<float2> _oilNow = new List<float2>();
        public List<float2> TakeOil() { var l = new List<float2>(_oilNow); _oilNow.Clear(); return l; }

        private class Sally { public int Gate; public List<int> Regs = new List<int>(); public bool Out; public float OpenSince = -1f; }
        private readonly List<Sally> _sallies = new List<Sally>();

        /// <summary>Seconds until boiling oil can be poured at this gate again (0: ready).</summary>
        public float OilWait(Structure gate) => _oilReady == null || gate == null ? 0f : math.max(0f, _oilReady[gate.Id] - Time);

        /// <summary>The oil at this gate boiling again at once (tests).</summary>
        public void ResetOil(Structure gate) { if (_oilReady != null && gate != null) _oilReady[gate.Id] = 0f; }

        /// <summary>Pour boiling oil from the gate. False and why (Turkish) if it cannot be done now.</summary>
        public bool PourOil(int team, Structure gate, out string why)
        {
            why = null;
            if (gate == null || gate.Kind != Fortification.Gate) { why = "İmleç bir kapının üstünde değil"; return false; }
            if (gate.Team != team) { why = "Bu kapı senin değil"; return false; }
            if (gate.Broken) { why = "Kapı kırık: dökecek yer kalmadı"; return false; }
            _oilReady ??= new float[Structures.Count];
            if (Time < _oilReady[gate.Id]) { why = $"Yağ kaynıyor ({math.ceil(_oilReady[gate.Id] - Time):0} sn)"; return false; }
            bool manned = false;
            for (int i = 0; i < Count && !manned; i++)
                if (Alive[i] == 1 && Team[i] == team && math.distance(Pos[i], gate.Center) < OilManNear &&
                    (OnWall[i] == 1 || TownSide == null || TownSide[CellOf(Pos[i])])) manned = true;
            if (!manned) { why = "Kapıda adamın yok (kapının arkasına ya da yanındaki sura asker gönder)"; return false; }
            _oilReady[gate.Id] = Time + OilEvery;
            int killed = 0, hurt = 0;
            var shaken = new HashSet<int>();
            for (int j = 0; j < Count; j++)
            {
                if (Alive[j] == 0 || Team[j] == team || OnWall[j] == 1) continue;
                float d = math.distance(Pos[j], gate.Center);
                if (d >= OilReach) continue;
                if (TownSide != null && TownSide[CellOf(Pos[j])]) continue; // inside the gate: the oil falls outside
                hurt++;
                shaken.Add(Reg[j]);
                // (from the gate's face: those pressed against the door get it all)
                float off = math.max(0f, d - 1f) / (OilReach - 1f);
                if (Hurt(j, OilDamage * (1f - 0.5f * off))) killed++;
            }
            foreach (int r in shaken) Shake(Regiments[r], "kaynar yağ");
            _oilNow.Add(GateOutside(gate));
            Raise(AlertKind.Oil, team, gate.Center, -1, $"Kaynar yağ döküldü: {killed} ölü, {hurt - killed} yaralı", 0f);
            return true;
        }

        /// <summary>Where the oil lands: the open ground just outside the gate (the middle of the walkable cells off the
        /// town side within 3 cells of it), the gate's centre if there is none.</summary>
        public float2 GateOutside(Structure gate)
        {
            var sum = float2.zero;
            int n = 0;
            int cx = (int)gate.Center.x, cz = (int)gate.Center.y;
            for (int z = cz - 3; z <= cz + 3; z++)
                for (int x = cx - 3; x <= cx + 3; x++)
                {
                    if (!Walkable(x, z)) continue;
                    if (TownSide != null && TownSide[z * W + x]) continue;
                    sum += new float2(x + 0.5f, z + 0.5f);
                    n++;
                }
            return n > 0 ? sum / n : gate.Center;
        }

        /// <summary>A man takes this much harm (outside the melee job); true if it kills him.</summary>
        private bool Hurt(int j, float dmg)
        {
            Hp[j] -= dmg;
            if (Hp[j] > 0f) return false;
            Alive[j] = 0;
            Corpses.Add((Pos[j], Team[j]));
            Losses[Team[j]]++;
            return true;
        }

        /// <summary>"Fire now!": the archer regiment looses all at once. False and why if it cannot.</summary>
        public bool Volley(Regiment r, out string why)
        {
            why = null;
            if (r == null || r.Type != UnitType.Archer || r.Alive == 0) { why = "Okçu bölüğü seç"; return false; }
            if (r.Routing) { why = "Kaçıyorlar"; return false; }
            if (Time < r.VolleyReady) { why = $"Okçular hazır değil ({math.ceil(r.VolleyReady - Time):0} sn)"; return false; }
            var e = NearestEnemy(r);
            float range = UnitStats.For(r.Type).Range + (r.Climbed ? 8f : 0f);
            if (e == null || math.distance(e.Centroid, r.Centroid) > range + 4f) { why = "Menzilde düşman yok"; return false; }
            r.VolleyReady = Time + VolleyEvery;
            r.VolleyUntil = Time + VolleyTime;
            r.VolleyShook = false;
            foreach (int i in r.Members) if (Alive[i] == 1) ShootCd[i] = (i % 6) * 0.06f; // nearly together (not one frame)
            Raise(AlertKind.Volley, r.Team, r.Centroid, r.Id, "Okçular: ateş!", 0f);
            return true;
        }

        /// <summary>Arrows of a volley: harder, and the regiment they fall on is shaken (once a volley).</summary>
        private float VolleyDamage(Regiment r, Regiment target)
        {
            if (Time >= r.VolleyUntil) return 1f;
            if (!r.VolleyShook && target != null) { r.VolleyShook = true; Shake(target, "ok yağmuru"); }
            return VolleyMul;
        }

        /// <summary>
        /// A sortie: the gate opens, and once it stands open the regiments charge the nearest enemy outside.
        /// False and why if it cannot be.
        /// </summary>
        public bool Sortie(int team, Structure gate, IList<Regiment> regs, out string why)
        {
            why = null;
            if (gate == null || gate.Kind != Fortification.Gate) { why = "İmleç bir kapının üstünde değil"; return false; }
            if (gate.Team != team) { why = "Bu kapı senin değil"; return false; }
            var s = new Sally { Gate = gate.Id };
            foreach (var r in regs)
                if (r.Team == team && r.Alive > 0 && !r.Routing && !UnitStats.IsEngine(r.Type) && r.Type != UnitType.Archer) s.Regs.Add(r.Id);
            if (s.Regs.Count == 0) { why = "Çıkış için piyade ya da süvari seç"; return false; }
            _sallies.RemoveAll(x => x.Gate == gate.Id);
            _sallies.Add(s);
            if (!gate.Broken) OrderGate(gate, true);
            foreach (int id in s.Regs)
            {
                var r = Regiments[id];
                if (r.Climbed) LeaveWall(r);
                r.Morale = math.min(1f, r.Morale + SortieLift);
                OrderMove(r, AccessPoint(r, gate), r.Facing); // to the gate while it opens
            }
            Raise(AlertKind.Sortie, team, gate.Center, -1, "Kapıdan çıkış!", 0f);
            return true;
        }

        /// <summary>
        /// The soldiers throw up a barricade across the street (or the breach) at `at`. Null and why if they cannot.
        /// </summary>
        public Barricade OrderBarricade(Regiment r, float2 at, out string why)
        {
            why = null;
            if (r == null || r.Alive < 6 || UnitStats.IsEngine(r.Type) || r.Type == UnitType.Cavalry) { why = "Barikat için piyade seç"; return null; }
            if (r.Routing) { why = "Kaçıyorlar"; return null; }
            if (Barricades.Count >= CivilianRules.MaxBarricades || _barricadeAt == null) { why = "Daha fazla barikat kurulamaz"; return null; }
            var cells = StreetAcross(at, out var normal);
            if (cells == null) { why = "Buraya barikat kurulamaz (sokak ya da gedik değil)"; return null; }
            float2 center = 0f;
            foreach (int c in cells) center += new float2(c % W + 0.5f, c / W + 0.5f);
            center /= cells.Count;
            var bar = new Barricade { Id = Barricades.Count, Team = r.Team, Cells = cells.ToArray(), Center = center };
            Barricades.Add(bar);
            foreach (int c in cells) _barricadeAt[c] = bar.Id;
            _structTeam[Structures.Count + bar.Id] = (byte)r.Team;
            WorksVersion++;
            // they work from their own side of it
            float side = math.dot(r.Centroid - center, normal) >= 0f ? 1f : -1f;
            var stand = SnapWalkable(center + normal * side * 1.6f);
            if (r.Climbed) LeaveWall(r);
            OrderMove(r, stand, -normal * side);
            r.BuildBarricade = bar.Id;
            r.BuildProgress = 0f;
            return bar;
        }

        /// <summary>
        /// The open cells across the street through `at` (along x or z, whichever is the shorter run closed at both
        /// ends; breached wall counts as open), at most BarricadeMaxCells. Null if there is no such line.
        /// </summary>
        private List<int> StreetAcross(float2 at, out float2 normal)
        {
            normal = new float2(0f, 1f);
            int x0 = (int)math.floor(at.x), z0 = (int)math.floor(at.y);
            if (!BarricadeOpen(x0, z0)) return null;
            List<int> best = null;
            for (int axis = 0; axis < 2; axis++)
            {
                int dx = axis == 0 ? 1 : 0, dz = axis == 0 ? 0 : 1;
                var run = new List<int> { z0 * W + x0 };
                bool closedA = false, closedB = false;
                for (int sgn = -1; sgn <= 1; sgn += 2)
                    for (int k = 1; k <= CivilianRules.BarricadeMaxCells; k++)
                    {
                        int x = x0 + dx * k * sgn, z = z0 + dz * k * sgn;
                        if (!BarricadeOpen(x, z))
                        {
                            if (sgn < 0) closedA = true; else closedB = true;
                            break;
                        }
                        run.Add(z * W + x);
                    }
                if (!closedA || !closedB || run.Count > CivilianRules.BarricadeMaxCells) continue;
                if (best == null || run.Count < best.Count) { best = run; normal = axis == 0 ? new float2(0f, 1f) : new float2(1f, 0f); }
            }
            return best;
        }

        /// <summary>A cell a barricade can stand on: open ground or rubble, no gate, no barricade, not on the wall walk.</summary>
        private bool BarricadeOpen(int x, int z)
        {
            if (x < 0 || z < 0 || x >= W || z >= H) return false;
            int c = z * W + x;
            if (_walk[c] == 0 || _barricadeAt[c] >= 0 || _wallWalk[c] == 1) return false;
            var st = StructureAt(c);
            return st == null || (IsBreached(c) && st.Kind != Fortification.Gate);
        }

        /// <summary>Per step: the sorties (charge once the gate is open, shut it when all are back) and the barricades going up.</summary>
        private void StepTactics(float dt)
        {
            for (int k = _sallies.Count - 1; k >= 0; k--)
            {
                var s = _sallies[k];
                var gate = Structures[s.Gate];
                bool through = Passable(gate);
                if (!s.Out && through)
                {
                    s.Out = true;
                    s.OpenSince = Time;
                    foreach (int id in s.Regs)
                    {
                        var r = Regiments[id];
                        if (r.Alive == 0 || r.Routing) continue;
                        var e = NearestEnemy(r);
                        if (e != null) OrderCharge(r, e.Id);
                    }
                }
                if (!s.Out) continue;
                // all back inside (or dead), a while after it opened: the gate shuts behind them
                bool back = true;
                foreach (int id in s.Regs)
                {
                    var r = Regiments[id];
                    if (r.Alive == 0) continue;
                    if (TownSide == null || !TownSide[CellOf(r.Centroid)] || math.distance(r.Centroid, gate.Center) < 3f) { back = false; break; }
                }
                if (back && Time - s.OpenSince > SortieShutAfter)
                {
                    if (!gate.Broken) OrderGate(gate, false);
                    _sallies.RemoveAt(k);
                }
            }

            foreach (var r in Regiments)
            {
                if (r.BuildBarricade < 0) continue;
                var b = Barricades[r.BuildBarricade];
                if (b.Gone || b.Built || r.Alive == 0 || r.Routing)
                {
                    if (!b.Built && !b.Gone) TakeDown(b, false);
                    r.BuildBarricade = -1;
                    continue;
                }
                if (r.Engaged || math.distance(r.Centroid, b.Center) > 6f) continue;
                r.BuildProgress += dt * math.min(1f, r.Alive / 20f) / SoldierBarricadeTime;
                float p = math.min(1f, r.BuildProgress);
                if ((int)(p * 10f) != (int)(b.Progress * 10f)) WorksVersion++;
                b.Progress = p;
                if (p < 1f) continue;
                RaiseBarricade(b);
                r.BuildBarricade = -1;
                Raise(AlertKind.Barricade, r.Team, b.Center, r.Id, "Barikat kuruldu", 0f);
            }
        }

        /// <summary>The defender's AI pours oil when a ram is at a gate or a crowd presses against it.</summary>
        private void OilAi(int team)
        {
            foreach (var g in Structures)
            {
                if (g.Kind != Fortification.Gate || g.Team != team || g.Broken || OilWait(g) > 0f) continue;
                int under = 0;
                bool ram = false;
                for (int j = 0; j < Count; j++)
                {
                    if (Alive[j] == 0 || Team[j] == team || OnWall[j] == 1 || math.distance(Pos[j], g.Center) >= OilReach) continue;
                    if (TownSide != null && TownSide[CellOf(Pos[j])]) continue;
                    under++;
                    if (Type[j] == (byte)UnitType.Ram) ram = true;
                }
                if (ram || under >= 15) PourOil(team, g, out _);
            }
        }
    }
}
