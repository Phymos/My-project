using System.Collections.Generic;
using HordeSimulator.Map;
using Unity.Mathematics;

namespace HordeSimulator.War
{
    /// <summary>
    /// The night's work of a long siege (2026-12-08, Yavuz: "modular, so we can add to it later"). Each kind of work
    /// is one NightAction: its name, which side does it, the crews it takes, whether it can be done tonight, the odds
    /// shown before it is chosen, and what it does by morning. A new kind is one more class in All; nothing else
    /// changes. Both sides choose in secret; the orders are resolved together (in the order of All, the town's work
    /// and the camp's side by side), every roll from the battle's seed and the day, so a lockstep game gets the same
    /// night on every machine.
    /// </summary>
    public partial class WarSim
    {
        public abstract class NightAction
        {
            public abstract string Id { get; }
            public abstract string Name { get; }
            /// <summary>One line for the night screen.</summary>
            public abstract string Help { get; }
            /// <summary>The town's work (else the camp's).</summary>
            public abstract bool Town { get; }
            public virtual int Crews => 1;
            /// <summary>Can it be done tonight (something to mend, an engine to build...)?</summary>
            public virtual bool Available(WarSim s, int team) => true;
            /// <summary>The chance it comes off, shown before (1: sure). `foe` are the other side's orders (unknown to the
            /// player: the screen shows the odds without them).</summary>
            public virtual float Odds(WarSim s, int team, List<string> foe) => 1f;
            public abstract void Resolve(WarSim s, int team, List<string> foe, ref Random rng);
        }

        /// <summary>Every kind of night work, in the order they are resolved.</summary>
        public static readonly List<NightAction> NightActions = new List<NightAction>
        {
            new PatrolAction(), new HalfRationAction(), new FeintPlanAction(),
            new RepairWallAction(), new RepairGateAction(), new CountermineAction(),
            new RaidAction(), new MessengerAction(), new BuildEngineAction(), new MineAction(), new ForageAction(),
        };

        public static NightAction FindNightAction(string id)
        {
            foreach (var a in NightActions) if (a.Id == id) return a;
            return null;
        }

        // the state the night's work leaves for the days to come
        private bool _halfRation, _forceFeint, _messengerThrough;
        /// <summary>Nights the mine has been dug (0: none); where it runs.</summary>
        public int MineNights { get; private set; }
        private float2 _mineAt;
        /// <summary>Nights a mine is dug before it is fired.</summary>
        public const int MineNeeds = 2;

        private void Tell(int team, string text, bool bad = false) => News.Add(new NightNews { Team = team, Text = text, Bad = bad });

        private void ResolveNight(List<string>[] orders)
        {
            int town = TownTeam, camp = CampTeam;
            var rng = new Random((BattleSeed ^ ((uint)Day * 0x85EBCA6Bu)) | 1u);
            _halfRation = false;
            foreach (var a in NightActions)
            {
                int team = a.Town ? town : camp;
                if (!orders[team].Contains(a.Id) || !a.Available(this, team)) continue;
                a.Resolve(this, team, orders[1 - team], ref rng);
            }
            // a mine not dug tonight caves in (no one shoring it up)
            if (MineNights < 0 || (MineNights > 0 && !orders[camp].Contains("mine"))) MineNights = 0;
            // the food of the night
            Food[town] -= _halfRation ? 0.5f : 1f;
            Food[camp] -= 1f;
            if (Food[town] < 0f && Food[town] > -1f) Tell(town, "Şehirde erzak bitti: askerler aç, moral düşük.", true);
            if (Food[town] <= -1f) EndSiege(camp, "Şehirde erzak tükendi: aç kalan şehir teslim oldu.");
            else if (Food[camp] <= 0f) EndSiege(town, "Ordugâhta erzak tükendi: saldıranlar kuşatmayı kaldırdı.");
            else if (Food[camp] <= 1f) Tell(camp, "Ordugâhta erzak azaldı: erzak toplanmazsa kuşatma kalkar.", true);
            if (MineNights > 0 && MineNights < MineNeeds) Tell(town, "Gece surların altından kazma sesi duyuldu: lağım kazılıyor olabilir.", true);
        }

        private static bool Has(List<string> l, string id) => l != null && l.Contains(id);

        /// <summary>The town's foot regiment a night's party comes from (horse first for a raid).</summary>
        private Regiment PartyFrom(int team, bool horse)
        {
            Regiment best = null;
            foreach (var r in Regiments)
            {
                if (r.Team != team || r.Alive < 30 || r.Parked || r.Relief || r.Watch || r.Guard || UnitStats.IsEngine(r.Type) || r.Type == UnitType.Militia || r.Type == UnitType.Archer) continue;
                bool better = best == null || (horse && r.Type == UnitType.Cavalry && best.Type != UnitType.Cavalry) ||
                              ((r.Type == UnitType.Cavalry) == (best.Type == UnitType.Cavalry) && r.Alive > best.Alive);
                if (better) best = r;
            }
            return best;
        }

        // ============================================================ the town's work

        private sealed class RepairWallAction : NightAction
        {
            public override string Id => "wall";
            public override string Name => "Gediği ör";
            public override string Help => "Yıkılan suru moloz ve keresteyle kapatır (taştan zayıf).";
            public override bool Town => true;
            public override bool Available(WarSim s, int team) => s.OpenBreaches() > 0;
            public override void Resolve(WarSim s, int team, List<string> foe, ref Random rng)
            {
                int n = s.WallUpBreach(16);
                s.Tell(team, n > 0 ? $"Gedik örüldü ({n} sur parçası)." : "Gedik örülemedi: moloz yığını başında düşman vardı.", n == 0);
                if (n > 0) s.Tell(1 - team, "Gece şehirliler yıkılan suru yeniden ördü.", true);
            }
        }

        private sealed class RepairGateAction : NightAction
        {
            public override string Id => "gate";
            public override string Name => "Kapıyı onar";
            public override string Help => "Kırık kapıyı kalaslarla yeniden kapatır (gücünün %60'ı); hırpalanmış kapıyı güçlendirir (+%40).";
            public override bool Town => true;
            public override bool Available(WarSim s, int team) => GateToMend(s, team) != null;
            private static Structure GateToMend(WarSim s, int team)
            {
                Structure worst = null;
                foreach (var st in s.Structures)
                {
                    if (st.Kind != Fortification.Gate || st.Team != team || st.Inner) continue;
                    if (st.Broken) return st;
                    if (st.Hp < st.MaxHp * 0.7f && (worst == null || st.Hp < worst.Hp)) worst = st;
                }
                return worst;
            }
            public override void Resolve(WarSim s, int team, List<string> foe, ref Random rng)
            {
                var g = GateToMend(s, team);
                if (g == null) return;
                if (!g.Broken)
                {
                    g.Hp = math.min(g.MaxHp, g.Hp + g.MaxHp * 0.4f);
                    s.Tell(team, $"Kapı gece güçlendirildi (%{(int)(g.Hp / g.MaxHp * 100f)}).");
                    return;
                }
                var done = s.RebuildGate();
                s.Tell(team, done != null ? "Kırık kapı kalaslarla yeniden kapatıldı." : "Kapı onarılamadı.", done == null);
                if (done != null) s.Tell(1 - team, "Kırdığımız kapı gece yeniden kapatılmış.", true);
            }
        }

        private sealed class CountermineAction : NightAction
        {
            public override string Id => "countermine";
            public override string Name => "Karşı lağım";
            public override string Help => "Kazma sesinin geldiği yere karşı tünel: düşmanın lağımını bulup çökertir.";
            public override bool Town => true;
            public override bool Available(WarSim s, int team) => s.MineNights > 0;
            public override float Odds(WarSim s, int team, List<string> foe) => 0.6f;
            public override void Resolve(WarSim s, int team, List<string> foe, ref Random rng)
            {
                if (rng.NextFloat() < Odds(s, team, foe))
                {
                    s.MineNights = -1; // (caved in: the camp's digging tonight is lost too)
                    s.Tell(team, "Karşı lağım düşmanın tüneline ulaştı ve çökertti.");
                    s.Tell(1 - team, "Lağımımız çöktü: şehirliler karşı tünel kazmış.", true);
                }
                else s.Tell(team, "Karşı lağım düşmanın tünelini bulamadı.", true);
            }
        }

        private sealed class RaidAction : NightAction
        {
            public override string Id => "raid";
            public override string Name => "Gece baskını";
            public override string Help => "Bir bölük gece çıkıp düşmanın bir kuşatma makinesini yakmaya çalışır.";
            public override bool Town => true;
            public override bool Available(WarSim s, int team) => s.RaidTarget(1 - team) != null && s.PartyFrom(team, true) != null;
            public override float Odds(WarSim s, int team, List<string> foe) => Has(foe, "patrol") ? 0.25f : 0.5f;
            public override void Resolve(WarSim s, int team, List<string> foe, ref Random rng)
            {
                var target = s.RaidTarget(1 - team);
                var party = s.PartyFrom(team, true);
                if (target == null || party == null) return;
                string what = EngineName(target.Type);
                if (rng.NextFloat() < Odds(s, team, foe))
                {
                    int lost = s.KillMen(party, math.max(4, party.Alive / 12));
                    s.KillMen(target, target.Alive);
                    s._burned.Add(target.Id);
                    s.Tell(team, $"Baskın başarılı: düşmanın {what.ToLowerInvariant()} yakıldı ({lost} kayıp).");
                    s.Tell(1 - team, $"Gece baskını: {what.ToLowerInvariant()} yakıldı!", true);
                }
                else
                {
                    int lost = s.KillMen(party, math.min(80, party.Alive * 3 / 10));
                    s.Tell(team, $"Baskın püskürtüldü: {lost} asker kaybedildi.", true);
                    s.Tell(1 - team, $"Gece baskını püskürtüldü ({lost} düşman öldü).");
                }
            }
        }

        private sealed class MessengerAction : NightAction
        {
            public override string Id => "messenger";
            public override string Name => "Haberci gönder";
            public override string Help => "Hatlardan sızan haberci yardım ordusunu bir gün erken getirir.";
            public override bool Town => true;
            public override bool Available(WarSim s, int team) => s.ReliefDay > s.Day + 1 && !s.ReliefCame && !s._messengerThrough;
            public override float Odds(WarSim s, int team, List<string> foe) => Has(foe, "patrol") ? 0.35f : 0.65f;
            public override void Resolve(WarSim s, int team, List<string> foe, ref Random rng)
            {
                if (rng.NextFloat() < Odds(s, team, foe))
                {
                    s._messengerThrough = true;
                    s.ReliefDay--;
                    s.Tell(team, $"Haberci hatları geçti: yardım ordusu {s.ReliefDay}. gün gelecek.");
                }
                else
                {
                    s.Tell(team, "Haberci yakalandı.", true);
                    s.Tell(1 - team, "Devriye şehirden sızmaya çalışan bir haberciyi yakaladı.");
                }
            }
        }

        private sealed class HalfRationAction : NightAction
        {
            public override string Id => "ration";
            public override string Name => "Yarım pay";
            public override string Help => "Erzak yarı yarıya uzar; askerler yarın biraz moralsiz başlar.";
            public override bool Town => true;
            public override int Crews => 0;
            public override void Resolve(WarSim s, int team, List<string> foe, ref Random rng)
            {
                s._halfRation = true;
                s.Tell(team, "Yarım paya geçildi: erzak uzadı, askerler homurdanıyor.");
            }
        }

        // ============================================================ the camp's work

        private sealed class PatrolAction : NightAction
        {
            public override string Id => "patrol";
            public override string Name => "Devriye";
            public override string Help => "Şehrin çevresinde atlı devriye: haberci ve baskınlar yakalanır (olasılık düşer).";
            public override bool Town => false;
            public override void Resolve(WarSim s, int team, List<string> foe, ref Random rng) { }
        }

        private sealed class FeintPlanAction : NightAction
        {
            public override string Id => "feint";
            public override string Name => "Sahte saldırı planla";
            public override string Help => "Yarın ordunun bir kısmı başka bir kapıya saldırır gibi görünür.";
            public override bool Town => false;
            public override int Crews => 0;
            public override void Resolve(WarSim s, int team, List<string> foe, ref Random rng) => s._forceFeint = true;
        }

        private sealed class BuildEngineAction : NightAction
        {
            public override string Id => "engine";
            public override string Name => "Kuşatma makinesi yap";
            public override string Help => "Yanan bir koçbaşını, mancınığı ya da kuleyi yeniden yapar (2 ekip).";
            public override bool Town => false;
            public override int Crews => 2;
            public override bool Available(WarSim s, int team) => s.LostEngine(team) != null;
            public override void Resolve(WarSim s, int team, List<string> foe, ref Random rng)
            {
                var r = s.LostEngine(team);
                if (r == null) return;
                (float2 at, float2 face) spot = s._camp.TryGetValue(r.Id, out var c) ? c : (r.Anchor, r.Facing);
                s.Revive(r, spot.at, spot.face);
                s.Tell(team, $"Yeni bir {EngineName(r.Type).ToLowerInvariant()} yapıldı.");
                s.Tell(1 - team, $"Gece ordugâhtan çekiç sesleri geldi: yeni bir {EngineName(r.Type).ToLowerInvariant()} yapılmış.", true);
            }
        }

        private sealed class MineAction : NightAction
        {
            public override string Id => "mine";
            public override string Name => "Lağım kaz";
            public override string Help => "Surun altına tünel: iki gece kazılırsa ateşlenir, sur çöker. Şehir sesi duyabilir.";
            public override bool Town => false;
            public override bool Available(WarSim s, int team) => s.Structures.Count > 0;
            public override void Resolve(WarSim s, int team, List<string> foe, ref Random rng)
            {
                if (s.MineNights < 0) { s.MineNights = 0; return; } // caved in by a countermine tonight
                if (s.MineNights == 0) s._mineAt = s.MineSpot(team);
                s.MineNights++;
                if (s.MineNights < MineNeeds) { s.Tell(team, $"Lağım ilerliyor ({s.MineNights}/{MineNeeds} gece)."); return; }
                int n = s.Collapse(s._mineAt, 10);
                s.MineNights = 0;
                s.Tell(team, $"Lağım ateşlendi: sur çöktü ({n} parça).");
                s.Tell(1 - team, "Şafakta surun bir bölümü çöktü: düşmanın lağımı!", true);
            }
        }

        private sealed class ForageAction : NightAction
        {
            public override string Id => "forage";
            public override string Name => "Erzak topla";
            public override string Help => "Atlılar çevre köyleri yağmalar: erzak bir buçuk gece uzar.";
            public override bool Town => false;
            public override float Odds(WarSim s, int team, List<string> foe) => 0.75f;
            public override void Resolve(WarSim s, int team, List<string> foe, ref Random rng)
            {
                if (rng.NextFloat() < Odds(s, team, foe))
                {
                    s.Food[team] += 1.5f;
                    s.Tell(team, "Atlılar çevreden erzak topladı (+1,5 gece).");
                }
                else s.Tell(team, "Yağmacılar eli boş döndü.", true);
            }
        }

        private static string EngineName(UnitType t) => t == UnitType.Catapult ? "Mancınık" : t == UnitType.Ram ? "Koçbaşı" : "Kuşatma kulesi";

        /// <summary>The camp's engine a raid goes for: the ram while there is a gate to break, then catapults, towers.</summary>
        private Regiment RaidTarget(int camp)
        {
            Regiment best = null;
            int bestRank = int.MaxValue;
            foreach (var r in Regiments)
            {
                if (r.Team != camp || r.Alive == 0 || r.Parked || !UnitStats.IsEngine(r.Type)) continue;
                int rank = r.Type == UnitType.Ram ? 0 : r.Type == UnitType.Catapult ? 1 : 2;
                if (rank < bestRank) { bestRank = rank; best = r; }
            }
            return best;
        }

        /// <summary>A burned engine of the side to build again (the ram first).</summary>
        private Regiment LostEngine(int team)
        {
            Regiment best = null;
            int bestRank = int.MaxValue;
            foreach (var r in Regiments)
            {
                if (r.Team != team || r.Alive > 0 || !UnitStats.IsEngine(r.Type) || r.Relief) continue;
                int rank = r.Type == UnitType.Ram ? 0 : r.Type == UnitType.Catapult ? 1 : 2;
                if (rank < bestRank) { bestRank = rank; best = r; }
            }
            return best;
        }

        /// <summary>Where a mine is dug: the town's wall cell nearest the camp (not a gate).</summary>
        private float2 MineSpot(int camp)
        {
            float2 mid = 0f;
            int n = 0;
            foreach (var r in Regiments) if (r.Team == camp && r.Alive > 0) { mid += r.Centroid; n++; }
            if (n > 0) mid /= n;
            float bd = float.MaxValue;
            float2 best = mid;
            foreach (var st in Structures)
            {
                if (st.Team == camp || st.Kind == Fortification.Gate) continue;
                foreach (int c in st.Cells)
                {
                    if (_breached[c]) continue;
                    var p = new float2(c % W + 0.5f, c / W + 0.5f);
                    float d = math.distancesq(p, mid);
                    if (d < bd) { bd = d; best = p; }
                }
            }
            return best;
        }

        // ============================================================ the night AI

        /// <summary>An AI side's orders for the night (its crews spent on what matters most now).</summary>
        public List<string> NightAi(int team)
        {
            var want = new List<string>();
            bool town = team == TownTeam;
            int crews = Siege != null ? Siege.Crews : 3;
            void Want(string id)
            {
                var a = FindNightAction(id);
                if (a == null || want.Contains(id) || a.Crews > crews || a.Town != town || !a.Available(this, team)) return;
                want.Add(id);
                crews -= a.Crews;
            }
            var rng = new Random((BattleSeed ^ ((uint)Day * 0x27D4EB2Du) ^ ((uint)team * 0x165667B1u)) | 1u);
            if (town)
            {
                Want("gate");
                Want("wall");
                if (MineNights > 0) Want("countermine");
                Want("messenger");
                int nightsLeft = Siege != null ? Siege.Days - Day : 1;
                if (Food[team] < nightsLeft) Want("ration");
                if (rng.NextFloat() < 0.6f) Want("raid");
            }
            else
            {
                if (Food[team] <= 1.5f) Want("forage");
                Want("engine");
                if (ReliefDay > 0 || rng.NextFloat() < 0.5f) Want("patrol");
                if (MineNights > 0 || rng.NextFloat() < 0.5f) Want("mine");
                if (rng.NextFloat() < 0.5f) Want("feint");
                Want("forage");
            }
            return want;
        }

        /// <summary>Crews the orders take.</summary>
        public static int CrewsOf(List<string> ids)
        {
            int n = 0;
            foreach (var id in ids) { var a = FindNightAction(id); if (a != null) n += a.Crews; }
            return n;
        }
    }
}
