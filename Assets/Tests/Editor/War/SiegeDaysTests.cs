using System.Collections.Generic;
using HordeSimulator.War;
using NUnit.Framework;
using Unity.Mathematics;

namespace HordeSimulator.Tests
{
    /// <summary>The long siege (WarSim.SiegeDays, WarSim.Night): days and nights, the night's work, food, the relief.</summary>
    public class SiegeDaysTests
    {
        private const float Dt = 1f / 30f;
        private const int W = 160;

        /// <summary>A wall across the field at z = 100 with a gate at x 78..81; the town north, a camp south.</summary>
        private static WarSim Town(SiegeSettings s, bool relief = false)
        {
            var walk = new bool[W * W];
            for (int i = 0; i < walk.Length; i++) walk[i] = true;
            var wallCells = new List<int>();
            var gateCells = new List<int>();
            for (int x = 0; x < W; x++)
            {
                int c = 100 * W + x;
                walk[c] = false;
                if (x >= 78 && x <= 81) gateCells.Add(c);
                else wallCells.Add(c);
            }
            var sim = new WarSim(walk, W, W);
            sim.AddStructure(HordeSimulator.Map.Fortification.Wall, wallCells.ToArray(), 0, 2.8f);
            sim.AddStructure(HordeSimulator.Map.Fortification.Gate, gateCells.ToArray(), 0, 3f);
            var town = new bool[W * W];
            for (int c = 0; c < town.Length; c++) town[c] = c / W > 100;
            sim.TownSide = town;
            sim.AddRegiment(0, UnitType.Spear, 60, new float2(80, 115), new float2(0, -1), 12);
            sim.AddRegiment(0, UnitType.Cavalry, 40, new float2(60, 120), new float2(0, -1), 10);
            sim.AddRegiment(1, UnitType.Ram, 12, new float2(80, 40), new float2(0, 1), 4);
            sim.AddRegiment(1, UnitType.Catapult, 10, new float2(60, 30), new float2(0, 1), 5);
            for (int k = 0; k < 3; k++) sim.AddRegiment(1, UnitType.Shield, 60, new float2(50 + k * 20, 50), new float2(0, 1), 12);
            sim.Siege = s;
            if (relief) sim.AddReliefArmy(0, 300, new float2(80, 20));
            sim.Build();
            sim.BeginSiegeDays();
            return sim;
        }

        private static void ToNight(WarSim sim)
        {
            for (int k = 0; k < 100000 && !sim.Night && sim.SiegeWinner < 0; k++) sim.Step(Dt);
        }

        [Test]
        public void Mine_BringsTheWallDown_AndTheTownWallsItUp()
        {
            using var sim = Town(new SiegeSettings { Days = 5, DayLength = 10f, Relief = false, TownFood = 9, CampFood = 9 });
            var ram = sim.Regiments[2];
            var ramHome = ram.Anchor;
            ToNight(sim);
            Assert.IsTrue(sim.Night, "no sunset");
            Assert.AreEqual(-1, sim.SiegeWinner);
            sim.Morning(new List<string>(), new List<string> { "mine" });
            Assert.IsFalse(sim.Night);
            Assert.AreEqual(2, sim.Day);
            Assert.AreEqual(1, sim.MineNights);
            Assert.IsTrue(sim.News.Exists(n => n.Team == 0 && n.Text.Contains("kazma")), "the town heard nothing");
            ToNight(sim);
            sim.Morning(new List<string>(), new List<string> { "mine" });
            Assert.Greater(sim.OpenBreaches(), 0, "the mine brought nothing down");
            ToNight(sim);
            Assert.IsTrue(WarSim.FindNightAction("wall").Available(sim, 0));
            sim.Morning(new List<string> { "wall" }, new List<string>());
            Assert.AreEqual(0, sim.OpenBreaches(), "the breach was not walled up");
            Assert.Less(math.distance(ram.Centroid, ramHome), 8f, "the ram is not back in the camp");
        }

        [Test]
        public void Raid_BurnsAnEngine_AndTheCampBuildsItAgain()
        {
            int burned = 0, rebuilt = 0;
            for (uint seed = 1; seed <= 8; seed++)
            {
                using var sim = Town(new SiegeSettings { Days = 5, DayLength = 5f, Relief = false, TownFood = 9, CampFood = 9 });
                sim.BattleSeed = seed * 2654435761u;
                ToNight(sim);
                sim.Morning(new List<string> { "raid" }, new List<string>());
                if (sim.Regiments[2].Alive > 0) continue; // the raid failed this time
                burned++;
                ToNight(sim);
                Assert.IsTrue(WarSim.FindNightAction("engine").Available(sim, 1));
                sim.Morning(new List<string>(), new List<string> { "engine" });
                if (sim.Regiments[2].Alive == 12) rebuilt++;
            }
            Assert.Greater(burned, 0, "no raid ever came off");
            Assert.Less(burned, 8, "every raid came off");
            Assert.AreEqual(burned, rebuilt, "a burned ram was not built again");
        }

        [Test]
        public void TheTownStarves_AndYields()
        {
            using var sim = Town(new SiegeSettings { Days = 5, DayLength = 5f, Relief = false, TownFood = 0, CampFood = 9 });
            ToNight(sim);
            sim.Morning(new List<string>(), new List<string>());
            Assert.IsTrue(sim.Over(out int w));
            Assert.AreEqual(1, w);
        }

        [Test]
        public void TheTownHoldsToTheLastSunset_AndWins()
        {
            using var sim = Town(new SiegeSettings { Days = 2, DayLength = 5f, Relief = false, TownFood = 9, CampFood = 9 });
            ToNight(sim);
            Assert.AreEqual(-1, sim.SiegeWinner, "over after the first day");
            sim.Morning(null, null); // (both sides' night AI)
            ToNight(sim);
            Assert.IsTrue(sim.Over(out int w));
            Assert.AreEqual(0, w);
        }

        [Test]
        public void TheRelief_ComesOnItsDay_AndAttacks()
        {
            using var sim = Town(new SiegeSettings { Days = 3, DayLength = 30f, Relief = true, ReliefDay = 2, TownFood = 9, CampFood = 9 }, true);
            Assert.AreEqual(0, sim.ReliefStrength(), "the relief is on the field from the start");
            Assert.IsFalse(sim.Over(out _));
            ToNight(sim);
            Assert.IsFalse(sim.ReliefCame, "came on the wrong day");
            sim.Morning(new List<string>(), new List<string>());
            for (float t = 0f; t < 20f; t += Dt) sim.Step(Dt);
            Assert.IsTrue(sim.ReliefCame);
            Assert.Greater(sim.ReliefStrength(), 250);
            bool charging = false;
            foreach (var r in sim.Regiments) if (r.Relief && r.Alive > 0 && r.Order == RegimentOrder.Charge && sim.Regiments[r.ChargeTarget].Team == 1) charging = true;
            Assert.IsTrue(charging, "the relief stands idle");
        }
    }
}
