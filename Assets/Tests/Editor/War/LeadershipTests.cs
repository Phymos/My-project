using System.Collections.Generic;
using HordeSimulator.War;
using NUnit.Framework;
using Unity.Mathematics;

namespace HordeSimulator.Tests
{
    /// <summary>
    /// Breaking slowly, the commander and the timed actions (WarSim.Leadership, WarSim.Tactics): a regiment wavers
    /// before it breaks and only a shock breaks it; the commander holds the ones near him and his fall shakes the
    /// army; boiling oil, "fire now" and the soldiers' barricade.
    /// </summary>
    public class LeadershipTests
    {
        private static bool[] Open(int w, int h)
        {
            var walk = new bool[w * h];
            for (int i = 0; i < walk.Length; i++) walk[i] = true;
            return walk;
        }

        /// <summary>A wall across the field at z = 50 with a 4-cell gate (x 48..51); the town is the north (z > 50).</summary>
        private static WarSim Walled(out WarSim.Structure gate)
        {
            int w = 100;
            var walk = Open(w, w);
            var wallCells = new List<int>();
            var gateCells = new List<int>();
            for (int x = 0; x < w; x++)
            {
                int c = 50 * w + x;
                walk[c] = false;
                if (x >= 48 && x <= 51) gateCells.Add(c);
                else wallCells.Add(c);
            }
            var sim = new WarSim(walk, w, w);
            sim.AddStructure(HordeSimulator.Map.Fortification.Wall, wallCells.ToArray(), 0, 2.8f);
            gate = sim.AddStructure(HordeSimulator.Map.Fortification.Gate, gateCells.ToArray(), 0, 3f);
            var town = new bool[w * w];
            for (int i = 0; i < town.Length; i++) town[i] = i / w > 50;
            sim.TownSide = town;
            return sim;
        }

        private static void Run(WarSim sim, float seconds)
        {
            for (int s = 0; s < (int)(seconds * 30f); s++) sim.Step(1f / 30f);
        }

        /// <summary>Defenders behind the gate, a regiment of attackers pressed against it (worn down to wavering).</summary>
        private static WarSim AtTheGate(out WarSim.Structure gate, out Regiment attackers)
        {
            var sim = Walled(out gate);
            sim.AddRegiment(0, UnitType.Spear, 40, new float2(50, 56), new float2(0, -1), 10);
            sim.AddRegiment(1, UnitType.Shield, 60, new float2(50, 48.5f), new float2(0, 1), 12);
            sim.Build();
            attackers = sim.Regiments[1];
            attackers.Morale = 0.3f;
            sim.Commander[1] = -1; // (no commander near them to hold them)
            return sim;
        }

        [Test]
        public void Wavering_ButNoShock_ItHolds()
        {
            using var sim = AtTheGate(out _, out var att);
            Run(sim, 3f);
            Assert.IsTrue(att.Wavering, "worn down: it wavers (the sign)");
            Assert.IsFalse(att.Routing, "but nothing has broken it");
        }

        [Test]
        public void BoilingOil_KillsUnderTheGate_AndBreaksTheWavering()
        {
            using var sim = AtTheGate(out var gate, out var att);
            Run(sim, 1f);
            Assert.IsTrue(sim.PourOil(0, gate, out var early), early);
            Run(sim, 0.6f);
            Assert.IsFalse(att.Routing, "it has only just begun to waver: there is time to see it");
            sim.Regiments[1].Morale = 0.3f;
            Run(sim, WarSim.WaverGrace);
            sim.ResetOil(gate);
            int before = att.Alive;
            Assert.IsTrue(sim.PourOil(0, gate, out var why), why);
            Run(sim, 0.6f);
            Assert.Less(att.Alive, before, "the oil burns the men under the gate");
            Assert.IsTrue(att.Routing, "a wavering regiment breaks on it");
            Assert.IsFalse(sim.PourOil(0, gate, out _), "then it has to boil again");
            Assert.IsTrue(sim.Alerts.Exists(a => a.Kind == AlertKind.Broke && a.Team == 1), "the break is announced");
        }

        [Test]
        public void BoilingOil_NeedsSomeoneAtTheGate()
        {
            using var sim = Walled(out var gate);
            sim.AddRegiment(0, UnitType.Spear, 40, new float2(50, 85), new float2(0, -1), 10); // far back in the town
            sim.AddRegiment(1, UnitType.Shield, 60, new float2(50, 48.5f), new float2(0, 1), 12);
            sim.Build();
            Assert.IsFalse(sim.PourOil(0, gate, out var why));
            Assert.IsNotNull(why);
        }

        [Test]
        public void NearTheCommander_AWaveringRegimentHolds()
        {
            using var sim = Walled(out var gate);
            sim.AddRegiment(0, UnitType.Spear, 40, new float2(50, 56), new float2(0, -1), 10);
            sim.AddRegiment(1, UnitType.Shield, 60, new float2(50, 48.5f), new float2(0, 1), 12);
            sim.AddRegiment(1, UnitType.Shield, 20, new float2(50, 38f), new float2(0, 1), 10); // the commander's
            sim.Build();
            var att = sim.Regiments[1];
            sim.SetCommander(1, sim.Regiments[2].Members[0]);
            att.Morale = 0.3f;
            Run(sim, WarSim.WaverGrace + 1f);
            Assert.IsTrue(sim.PourOil(0, gate, out var why), why);
            Run(sim, 0.6f);
            Assert.IsFalse(att.Routing, "the commander is right behind them: they hold");
        }

        [Test]
        public void CommanderFalls_TheArmyIsShaken()
        {
            using var sim = new WarSim(Open(80, 80), 80, 80);
            sim.AddRegiment(0, UnitType.Shield, 60, new float2(40, 30), new float2(0, 1), 12);
            sim.AddRegiment(0, UnitType.Spear, 60, new float2(20, 30), new float2(0, 1), 12);
            sim.AddRegiment(1, UnitType.Shield, 60, new float2(40, 75), new float2(0, -1), 12);
            sim.Build();
            int c = sim.CommanderOf(0);
            Assert.GreaterOrEqual(c, 0, "an army starts with a commander");
            sim.Alive[c] = 0;
            Run(sim, 0.5f);
            Assert.AreEqual(-1, sim.CommanderOf(0));
            Assert.Less(sim.Regiments[1].Morale, 0.95f, "every regiment of his is shaken");
            Assert.IsTrue(sim.Alerts.Exists(a => a.Kind == AlertKind.CommanderFell && a.Team == 0));
        }

        [Test]
        public void Guard_FormsRoundTheCommander()
        {
            using var sim = new WarSim(Open(80, 80), 80, 80);
            sim.AddRegiment(0, UnitType.Shield, 100, new float2(40, 30), new float2(0, 1), 20);
            sim.AddRegiment(1, UnitType.Shield, 60, new float2(40, 75), new float2(0, -1), 12);
            sim.Build();
            Assert.IsTrue(sim.FormGuard(0));
            var g = sim.GuardOf(0);
            Assert.IsNotNull(g, "the commander's guard");
            Assert.AreEqual(WarSim.GuardMen, g.Alive);
            Assert.AreEqual(100 - WarSim.GuardMen, sim.Regiments[0].Alive);
        }

        [Test]
        public void RallyCry_LiftsThoseNearHim_OnceAMinute()
        {
            using var sim = new WarSim(Open(80, 80), 80, 80);
            sim.AddRegiment(0, UnitType.Shield, 60, new float2(40, 30), new float2(0, 1), 12);
            sim.AddRegiment(0, UnitType.Spear, 40, new float2(40, 22), new float2(0, 1), 10);
            sim.AddRegiment(1, UnitType.Shield, 60, new float2(40, 75), new float2(0, -1), 12);
            sim.Build();
            sim.SetCommander(0, sim.Regiments[1].Members[0]);
            sim.Regiments[0].Morale = 0.3f;
            Assert.IsTrue(sim.RallyCry(0, out var why), why);
            Assert.Greater(sim.Regiments[0].Morale, 0.5f);
            Assert.IsFalse(sim.RallyCry(0, out _), "he has to get his breath back");
        }

        [Test]
        public void FireNow_TheVolleyKillsMore()
        {
            int Killed(bool volley)
            {
                using var sim = new WarSim(Open(80, 80), 80, 80);
                sim.AddRegiment(0, UnitType.Archer, 60, new float2(40, 20), new float2(0, 1), 15);
                sim.AddRegiment(1, UnitType.Shield, 100, new float2(40, 38), new float2(0, 1), 20); // its back to them
                sim.Build();
                var target = sim.Regiments[1];
                var start = new float[target.Members.Length];
                for (int k = 0; k < start.Length; k++) start[k] = sim.Hp[target.Members[k]];
                if (volley) Assert.IsTrue(sim.Volley(sim.Regiments[0], out var why), why);
                Run(sim, 2.5f);
                float harm = 0f;
                for (int k = 0; k < start.Length; k++) harm += start[k] - math.max(0f, sim.Hp[target.Members[k]]);
                return (int)harm;
            }
            int plain = Killed(false), hard = Killed(true);
            Assert.Greater(hard, plain * 1.3f, "all at once and harder");
        }

        [Test]
        public void Soldiers_BarricadeTheStreet()
        {
            int w = 100;
            var walk = Open(w, w);
            // houses either side of a street four cells wide (x 48..51) from z 40 to 60
            for (int z = 40; z <= 60; z++)
                for (int x = 0; x < w; x++)
                    if (x < 48 || x > 51) walk[z * w + x] = false;
            using var sim = new WarSim(walk, w, w);
            sim.AddRegiment(0, UnitType.Spear, 40, new float2(50, 30), new float2(0, 1), 4);
            sim.Build();
            var b = sim.OrderBarricade(sim.Regiments[0], new float2(49.5f, 50.5f), out var why);
            Assert.IsNotNull(b, why);
            Assert.AreEqual(4, b.Cells.Length, "across the street, wall to wall");
            Run(sim, 40f);
            Assert.IsTrue(b.Built, "they put it up");
            Assert.IsFalse(sim.Walkable(49, 50), "the street is shut");
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Town_Yields_WhenItsSoldiersAreGone_AndTheEnemyIsIn(bool enemyInside)
        {
            using var sim = Walled(out _);
            sim.AddRegiment(0, UnitType.Spear, 40, new float2(20, 80), new float2(0, -1), 10);
            sim.AddRegiment(1, UnitType.Shield, 60, new float2(80, enemyInside ? 80 : 20), new float2(0, 1), 12);
            sim.Build();
            var town = sim.Regiments[0];
            for (int k = 0; k < 36; k++) sim.Alive[town.Members[k]] = 0; // 4 of 40 left: 10%
            Run(sim, 1f);
            Assert.AreEqual(enemyInside, sim.Withdrawn[0], enemyInside ? "the enemy inside, the soldiers gone: it yields" : "the walls still hold: no");
            if (enemyInside)
            {
                Assert.IsTrue(sim.Over(out int winner));
                Assert.AreEqual(1, winner);
            }
        }
        [Test]
        public void Broken_RunForTheRallyPoint_AndRallyThere()
        {
            using var sim = AtTheGate(out var gate, out var att);
            var rally = new float2(15.5f, 15.5f);
            sim.SetRallyPoint(1, rally);
            att.Morale = 0.2f; // (still wavering after the wait: it gets back a little out of the fight)
            Run(sim, WarSim.WaverGrace + 1f);
            Assert.IsTrue(sim.PourOil(0, gate, out var why), why);
            Run(sim, 0.6f);
            Assert.IsTrue(att.Routing, "the oil breaks them");
            Assert.Less(math.distance(att.Target, rally), 2f, "they run for the rally point, not home");
            for (int s = 0; s < 30 * 60 && att.Routing; s++) sim.Step(1f / 30f);
            Assert.IsFalse(att.Routing, "they pull themselves together");
            Assert.Less(math.distance(att.Centroid, rally), WarSim.RallyRoom + 4f, "there, at the rally point");
        }

        [Test]
        public void SiegePlan_BattersFirst_ThenTheRamGoes()
        {
            using var sim = Walled(out var gate);
            sim.AddRegiment(0, UnitType.Spear, 30, new float2(20, 85), new float2(0, -1), 10);
            sim.AddRegiment(1, UnitType.Ram, 12, new float2(50, 20), new float2(0, 1), 2);
            sim.AddRegiment(1, UnitType.Shield, 60, new float2(70, 15), new float2(0, 1), 12);
            sim.AddRegiment(1, UnitType.Catapult, 10, new float2(30, 10), new float2(0, 1), 5);
            sim.Build();
            sim.AiTeam[1] = true;
            sim.CommandLimit = false;
            sim.BombardTime = 12f;
            var ram = sim.Regiments[1];
            Run(sim, 6f);
            Assert.AreEqual(SiegePhase.Bombard, sim.Phase(1), "the catapults batter first");
            Assert.Less(ram.RamGate, 0, "the ram waits");
            Assert.IsTrue(sim.Alerts.Exists(a => a.Kind == AlertKind.Plan && a.Team == 1), "the step is announced");
            Run(sim, 10f);
            Assert.GreaterOrEqual((int)sim.Phase(1), (int)SiegePhase.Ram, "no towers: on to the ram");
            if (sim.Phase(1) == SiegePhase.Ram) Assert.AreEqual(gate.Id, ram.RamGate, "the ram goes for the gate");
        }
        [Test]
        public void Sally_AtTheCatapults_MeetsTheirGuard_NotTheWholeArmy_AndBurnsThem()
        {
            using var sim = Walled(out _);
            sim.AddRegiment(0, UnitType.Cavalry, 40, new float2(30, 32), new float2(0, -1), 10);
            sim.AddRegiment(1, UnitType.Catapult, 10, new float2(30, 10), new float2(0, 1), 5);
            sim.AddRegiment(1, UnitType.Spear, 60, new float2(70, 20), new float2(0, 1), 12);
            sim.AddRegiment(1, UnitType.Shield, 60, new float2(88, 42), new float2(0, 1), 12);
            sim.Build();
            sim.AiTeam[1] = true;
            sim.CommandLimit = false;
            sim.BombardTime = 1000f;
            var cav = sim.Regiments[0];
            var spears = sim.Regiments[2];
            var shields = sim.Regiments[3];
            Run(sim, 3f);
            Assert.AreEqual(cav.Id, spears.ChargeTarget, "the spears guarding the catapults go for the raiders");
            Assert.AreNotEqual(cav.Id, shields.ChargeTarget, "the rest of the army keeps its place");
            foreach (int m in sim.Regiments[1].Members) sim.Alive[m] = 0; // the crew cut down
            Run(sim, 1f);
            Assert.IsTrue(sim.Alerts.Exists(a => a.Kind == AlertKind.EngineLost && a.Team == 1), "the burnt catapult is news");
        }
    }
}
