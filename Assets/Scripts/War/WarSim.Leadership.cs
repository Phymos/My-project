using System.Collections.Generic;
using Unity.Mathematics;

namespace HordeSimulator.War
{
    public enum AlertKind : byte
    {
        Wavering, Broke, Rallied, GateBattered, GateLow, GateBroken, Breach, EnemyOnWall, CommanderFell, Rally, Oil, Volley,
        Barricade, Yielded, Plan, EngineLost, Relief, Day
    }

    /// <summary>Something the player should look at: where, whose, when.</summary>
    public struct Alert
    {
        public AlertKind Kind;
        public int Team;      // whose trouble (or whose deed)
        public float2 Pos;
        public float Time;
        public int Reg;       // the regiment it is about (-1: none)
        public string Text;   // Turkish, for the player
    }

    /// <summary>
    /// Breaking slowly, and the commander (2026-12-06, Yavuz: "it has to break slowly, it used to be far too
    /// quick"; "we only give orders and watch").
    ///
    /// Breaking: the slow wear of a melee (WarSim.Morale) brings a regiment down to WaverAt, where it wavers: the
    /// player sees it (a sign over the banner, the men looking back). A wavering regiment breaks only on a blow of
    /// fate (a Shock): hit in the flank or the rear, a stone or boiling oil tearing through it, a friend running past,
    /// the gate or the wall falling near it, the commander falling. At no morale at all it breaks anyway. So there is
    /// time to see it coming, and something to do about it.
    ///
    /// The commander: one man of each army (a star over his head) with a guard of a dozen around him, a regiment of
    /// their own the player moves like any other (C: pick them). Within CommandNear of him regiments wear down at half
    /// the pace, a shock breaks them only when they are nearly spent, and the broken ones rally sooner. His rallying
    /// cry (V) lifts every regiment near him at once (once a minute). If he falls the whole army is shaken.
    ///
    /// Alerts: what the player should look at (a regiment wavering, a gate being battered, a breach, a commander
    /// down), for the view to announce and jump to. Deterministic: battle time only, regiments in index order.
    /// </summary>
    public partial class WarSim
    {
        /// <summary>A regiment wavers below this morale; a shock breaks it then.</summary>
        public const float WaverAt = 0.35f;
        /// <summary>Morale lost per share of the regiment killed (slow wear, not a shock).</summary>
        private const float LossWear = 0.9f;
        /// <summary>Seconds a regiment wavers before a shock can break it (time to see it and do something).</summary>
        public const float WaverGrace = 6f;
        /// <summary>The commander's reach (cells, ~45 m).</summary>
        public const float CommandNear = 18f;
        /// <summary>Near him: wear at this share; a shock breaks only below this morale; the broken rally at this.</summary>
        private const float CommandWear = 0.5f, CommandBreakAt = 0.15f, CommandRallyAt = 0.3f;
        /// <summary>His rallying cry: morale given, and how often (s).</summary>
        public const float RallyLift = 0.25f, RallyEvery = 60f;
        /// <summary>The men of his guard (with him).</summary>
        public const int GuardMen = 12;

        /// <summary>Breaking on shocks (on by default; off for tests of the plain melee).</summary>
        public bool BreakOn = true;

        /// <summary>Every alert so far (the view takes the new ones with TakeAlerts).</summary>
        public readonly List<Alert> Alerts = new List<Alert>();
        private int _alertsTaken;
        /// <summary>Per team: the next time its rallying cry can be given.</summary>
        public readonly float[] RallyReady = new float[2];
        private readonly Dictionary<long, float> _alertQuiet = new Dictionary<long, float>();

        public List<Alert> TakeAlerts()
        {
            var l = Alerts.GetRange(_alertsTaken, Alerts.Count - _alertsTaken);
            _alertsTaken = Alerts.Count;
            return l;
        }

        /// <summary>An alert, unless one of the same kind was raised near the same place in the last `quiet` seconds.</summary>
        private void Raise(AlertKind kind, int team, float2 pos, int reg, string text, float quiet = 12f)
        {
            long key = ((long)kind << 40) | ((long)team << 36) | ((long)(int)(pos.x / 16f) << 18) | (long)(int)(pos.y / 16f);
            if (reg >= 0) key ^= (long)reg << 44;
            if (_alertQuiet.TryGetValue(key, out var until) && Time < until) return;
            _alertQuiet[key] = Time + quiet;
            Alerts.Add(new Alert { Kind = kind, Team = team, Pos = pos, Time = Time, Reg = reg, Text = text });
        }

        /// <summary>A blow of fate to the regiments of a team near a point (only the wavering break of it).</summary>
        private void ShockNear(int team, float2 at, float radius, string why)
        {
            foreach (var r in Regiments)
            {
                if (r.Team != team || r.Alive == 0 || r.Routing || UnitStats.IsEngine(r.Type)) continue;
                if (math.distance(r.Centroid, at) > radius) continue;
                Shake(r, why);
            }
        }

        private void Shake(Regiment r, string why)
        {
            r.Shock++;
            r.ShockWhy = why;
        }

        /// <summary>The living commander of a team (-1 none).</summary>
        public int CommanderOf(int team)
        {
            int c = Commander[team];
            return c >= 0 && c < Count && Alive[c] == 1 ? c : -1;
        }

        /// <summary>The regiment's middle is within the reach of its army's commander.</summary>
        public bool NearCommander(Regiment r)
        {
            int c = CommanderOf(r.Team);
            return c >= 0 && math.distance(Pos[c], r.Centroid) <= CommandNear;
        }

        /// <summary>The commander's guard regiment of a team (null: none, or he is not with one).</summary>
        public Regiment GuardOf(int team)
        {
            int c = CommanderOf(team);
            if (c < 0) return null;
            var r = Regiments[Reg[c]];
            return r.Guard ? r : null;
        }

        /// <summary>
        /// The commander and a dozen men round him leave his regiment as his guard: a small regiment of their own
        /// (the player moves him like any other; the AI keeps it behind its army). False if there is no commander.
        /// </summary>
        public bool FormGuard(int team)
        {
            int c = CommanderOf(team);
            if (c < 0) return false;
            var from = Regiments[Reg[c]];
            if (from.Guard) return true;
            var near = new List<(int i, float d)>();
            foreach (int i in from.Members)
                if (Alive[i] == 1) near.Add((i, math.distancesq(Pos[i], Pos[c])));
            if (near.Count <= GuardMen + 4) { from.Guard = true; return true; }
            near.Sort((a, b) => a.d != b.d ? a.d.CompareTo(b.d) : a.i.CompareTo(b.i));
            var take = new List<int>();
            for (int k = 0; k < GuardMen; k++) take.Add(near[k].i);
            var g = Detach(from, take, false);
            if (g == null) return false;
            g.Guard = true;
            g.Files = g.FilesNow = 4;
            return true;
        }

        /// <summary>
        /// The commander's rallying cry: every regiment of his within his reach takes heart (RallyLift), the broken
        /// ones among them stop running if no enemy is at their throat. Once a minute. False (and why) if it cannot be.
        /// </summary>
        public bool RallyCry(int team, out string why)
        {
            why = null;
            int c = CommanderOf(team);
            if (c < 0) { why = "Komutan yok"; return false; }
            if (Time < RallyReady[team]) { why = $"Komutan sesini toplamalı ({math.ceil(RallyReady[team] - Time):0} sn)"; return false; }
            RallyReady[team] = Time + RallyEvery;
            int lifted = 0;
            foreach (var r in Regiments)
            {
                if (r.Team != team || r.Alive == 0 || UnitStats.IsEngine(r.Type)) continue;
                if (math.distance(Pos[c], r.Centroid) > CommandNear) continue;
                r.Morale = math.min(1f, r.Morale + RallyLift);
                r.Wavering = r.Morale < WaverAt;
                r.Shock = 0;
                lifted++;
                if (r.Routing && EnemyWithin(r, 6f) == null) Rally(r);
            }
            Raise(AlertKind.Rally, team, Pos[c], -1, $"Komutan haykırdı: {lifted} bölük toparlandı", 0f);
            return true;
        }

        /// <summary>The nearest enemy regiment within `d` cells of the regiment's middle (null: none).</summary>
        private Regiment EnemyWithin(Regiment r, float d)
        {
            Regiment best = null;
            float bd = d;
            foreach (var o in Regiments)
            {
                if (o.Team == r.Team || o.Alive == 0) continue;
                float x = math.distance(o.Centroid, r.Centroid);
                if (x <= bd) { bd = x; best = o; }
            }
            return best;
        }

        /// <summary>
        /// After the morale update: the commander's fall, the wavering signs, the breaking on shocks, and the
        /// guard's place behind the army (AI). Called from UpdateMorale on its own beat.
        /// </summary>
        private void StepLeadership()
        {
            WatchFronts();
            // a commander falls: his whole army is shaken, those near him most
            for (int t = 0; t < 2; t++)
            {
                int c = Commander[t];
                if (c < 0 || c >= Count) continue;
                if (Alive[c] == 1) continue;
                Commander[t] = -1;
                foreach (var r in Regiments)
                {
                    if (r.Team != t || r.Alive == 0 || UnitStats.IsEngine(r.Type)) continue;
                    r.Morale = math.max(0f, r.Morale - 0.1f);
                    if (math.distance(r.Centroid, Pos[c]) < 40f) Shake(r, "komutan düştü");
                    if (r.Guard) r.Guard = false;
                }
                Raise(AlertKind.CommanderFell, t, Pos[c], -1, $"Komutan {Names.Of(c, t)} düştü", 0f);
            }
        }

        private float[] _gateHpSeen;

        /// <summary>Gates being battered or nearly through, the enemy up on a wall: alerts for the side in trouble.</summary>
        private void WatchFronts()
        {
            if (_gateHpSeen == null || _gateHpSeen.Length != Structures.Count)
            {
                _gateHpSeen = new float[Structures.Count];
                foreach (var st in Structures) _gateHpSeen[st.Id] = st.Hp;
            }
            foreach (var st in Structures)
            {
                if (st.Kind != HordeSimulator.Map.Fortification.Gate || st.Broken || st.Inner) continue;
                if (st.Hp < _gateHpSeen[st.Id] - 1f)
                {
                    Raise(AlertKind.GateBattered, st.Team, st.Center, -1, "Kapı zorlanıyor", 45f);
                    if (st.Hp < st.MaxHp * 0.35f) Raise(AlertKind.GateLow, st.Team, st.Center, -1, $"Kapı dayanmıyor (%{math.ceil(st.Hp / st.MaxHp * 100f):0})", 60f);
                }
                _gateHpSeen[st.Id] = st.Hp;
            }
            foreach (var r in Regiments)
            {
                if (r.Alive == 0 || !r.Climbed || r.GarrisonOn < 0 || r.GarrisonOn >= Structures.Count) continue;
                var st = Structures[r.GarrisonOn];
                if (st.Team == r.Team) continue;
                Raise(AlertKind.EnemyOnWall, st.Team, r.Centroid, -1, "Düşman surda!", 40f);
            }
        }

        /// <summary>The gate has fallen: its defenders nearby are shaken.</summary>
        private void GateFell(Structure st)
        {
            ShockNear(st.Team, st.Center, 30f, "kapı düştü");
            Raise(AlertKind.GateBroken, st.Team, st.Center, -1, "Kapı kırıldı!", 0f);
        }

        /// <summary>A wall cell has fallen: those holding it nearby are shaken.</summary>
        private void WallFell(int team, float2 at)
        {
            if (team < 0 || team > 1) return;
            ShockNear(team, at, 20f, "sur yıkıldı");
            Raise(AlertKind.Breach, team, at, -1, "Surda gedik açıldı", 30f);
        }

        /// <summary>The breaking rules for one regiment (morale already worn this update). True if it broke.</summary>
        private bool WaverOrBreak(Regiment r, bool nearCommander)
        {
            bool was = r.Wavering;
            r.Wavering = !r.Routing && r.Morale < WaverAt;
            if (r.Wavering && !was) r.WaverSince = Time;
            if (r.Wavering && !was && !r.Watch)
                Raise(AlertKind.Wavering, r.Team, r.Centroid, r.Id, $"{UnitStats.NameTr(r.Type)} bölüğü sallanıyor", 20f);
            int shocks = r.Shock;
            r.Shock = 0;
            if (r.Routing || r.Watch) return false;
            // not wavering yet: shocks pass it by (it is only the slow wear that brings it there)
            if (!r.Wavering) return false;
            bool shaken = shocks > 0 && Time - r.WaverSince >= WaverGrace && (!nearCommander || r.Morale < CommandBreakAt);
            bool breaks = r.Morale <= 0.001f || shaken;
            if (!breaks) return false;
            string why = r.Morale <= 0.001f ? "takati kalmadı" : r.ShockWhy ?? "sarsıldı";
            Raise(AlertKind.Broke, r.Team, r.Centroid, r.Id, $"{UnitStats.NameTr(r.Type)} bölüğü kaçıyor ({why})", 6f);
            Rout(r);
            r.Wavering = false;
            return true;
        }

        /// <summary>The AI's guard: behind its biggest regiment, out of the press (every few seconds).</summary>
        private void GuardAi(int team)
        {
            var g = GuardOf(team);
            if (g == null || g.Routing || g.Engaged) return;
            Regiment big = null;
            foreach (var r in Regiments)
                if (r.Team == team && r != g && r.Alive > 0 && !r.Routing && !UnitStats.IsEngine(r.Type) && r.Type != UnitType.Archer &&
                    !r.Watch && (big == null || r.Alive > big.Alive)) big = r;
            if (big == null) return;
            var back = math.normalizesafe(big.Home - big.Centroid, -big.Facing);
            var want = SnapWalkable(big.Centroid + back * 8f);
            if (math.distance(want, g.Destination) < 5f || !Reachable(g, want)) return;
            OrderMove(g, want, big.Facing);
        }
    }
}
