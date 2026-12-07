using System.Collections.Generic;
using HordeSimulator.War;
using NUnit.Framework;
using Unity.Mathematics;

namespace HordeSimulator.Tests
{
    /// <summary>The attacking AI's feint (WarSim.Feint): not every battle, not always the same place; the town falls for it.</summary>
    public class FeintTests
    {
        private const float Dt = 1f / 30f;
        private const int W = 160;

        /// <summary>A wall across the field at z = 100 with two gates (x 38..41 and 118..121); the town is the north.</summary>
        private static WarSim TwoGates(out WarSim.Structure west, out WarSim.Structure east)
        {
            var walk = new bool[W * W];
            for (int i = 0; i < walk.Length; i++) walk[i] = true;
            var wallCells = new List<int>();
            var westCells = new List<int>();
            var eastCells = new List<int>();
            for (int x = 0; x < W; x++)
            {
                int c = 100 * W + x;
                walk[c] = false;
                if (x >= 38 && x <= 41) westCells.Add(c);
                else if (x >= 118 && x <= 121) eastCells.Add(c);
                else wallCells.Add(c);
            }
            var sim = new WarSim(walk, W, W);
            sim.AddStructure(HordeSimulator.Map.Fortification.Wall, wallCells.ToArray(), 0, 2.8f);
            west = sim.AddStructure(HordeSimulator.Map.Fortification.Gate, westCells.ToArray(), 0, 3f);
            east = sim.AddStructure(HordeSimulator.Map.Fortification.Gate, eastCells.ToArray(), 0, 3f);
            var town = new bool[W * W];
            for (int c = 0; c < town.Length; c++) town[c] = c / W > 100;
            sim.TownSide = town;
            return sim;
        }

        /// <summary>The attackers before the west gate: a catapult, a ram and five foot regiments.</summary>
        private static void Attackers(WarSim sim, bool catapult = true)
        {
            if (catapult) sim.AddRegiment(1, UnitType.Catapult, 10, new float2(40, 20), new float2(0, 1), 5);
            sim.AddRegiment(1, UnitType.Ram, 12, new float2(46, 30), new float2(0, 1), 4);
            for (int k = 0; k < 5; k++)
                sim.AddRegiment(1, k == 0 ? UnitType.Spear : UnitType.Shield, 60, new float2(20 + k * 12, 40), new float2(0, 1), 12);
        }

        [Test]
        public void Feint_NotEveryBattle_NorAlwaysTheSamePlace()
        {
            int planned = 0;
            var spots = new List<float2>();
            for (uint seed = 1; seed <= 16; seed++)
            {
                using var sim = TwoGates(out _, out _);
                Attackers(sim);
                sim.Build();
                sim.AiTeam[1] = true;
                sim.BattleSeed = seed * 2654435761u;
                for (int s = 0; s < 30 && sim.FeintWhy == ""; s++) sim.Step(Dt);
                Assert.AreNotEqual("", sim.FeintWhy, "the AI never weighed a feint");
                if (!sim.FeintPlanned(1, out var at)) continue;
                planned++;
                Assert.Greater(math.distance(at, new float2(40, 100)), 50f, "a feint at the real gate");
                bool known = false;
                foreach (var p in spots) known |= math.distance(p, at) < 15f;
                if (!known) spots.Add(at);
            }
            Assert.Greater(planned, 2, "hardly ever a feint");
            Assert.Less(planned, 15, "a feint every battle");
            Assert.Greater(spots.Count, 1, "always the same place");
        }

        [Test]
        public void Feint_MarchesToAnotherGate_AndTheTownSendsMenThere()
        {
            using var sim = TwoGates(out var west, out var east);
            // the town: enough men that it has some to spare (with too few, the real gate needs them all)
            for (int k = 0; k < 6; k++)
                sim.AddRegiment(0, k % 2 == 0 ? UnitType.Spear : UnitType.Shield, 60, new float2(30 + (k % 3) * 14, 112 + (k / 3) * 14), new float2(0, -1), 12);
            Attackers(sim, false); // (no catapult: it would bring the wall down long before the feint is seen)
            sim.Build();
            sim.Fog = true;
            sim.FeintChance = 1f;
            // a seed whose feint goes to the east gate
            bool found = false;
            for (uint seed = 1; seed < 64 && !found; seed++)
            {
                using var probe = TwoGates(out _, out _);
                Attackers(probe, false);
                probe.Build();
                probe.AiTeam[1] = true;
                probe.FeintChance = 1f;
                probe.BattleSeed = seed;
                for (int s = 0; s < 30 && probe.FeintWhy == ""; s++) probe.Step(Dt);
                if (probe.FeintPlanned(1, out var p) && math.distance(p, east.Center) < 50f) { sim.BattleSeed = seed; found = true; }
            }
            Assert.IsTrue(found, "no seed feints at the east gate");
            sim.DefensePlans[0] = new DefensePlan { TownCenter = new float2(80, 140), MainGate = west.Id, FollowThreat = true, Sorties = false };
            sim.AiTeam[0] = true;
            sim.AiTeam[1] = true;
            bool on = false, townThere = false;
            int near = 0;
            for (float t = 0f; t < 200f && sim.Phase(1) != SiegePhase.Storm; t += Dt)
            {
                sim.Step(Dt);
                on |= sim.FeintAt(1, out _);
                foreach (var r in sim.Regiments)
                {
                    if (r.Team == 0 && r.Alive > 0 && math.distance(r.Destination, east.Center) < 35f) townThere = true; // sent there
                    if (r.Team == 1 && r.Alive > 0 && sim.OnFeint(r) && math.distance(r.Centroid, east.Center) < 70f) near++;
                }
            }
            Assert.IsTrue(on, "the feint never started: " + sim.FeintWhy);
            sim.FeintPlanned(1, out var spot);
            var where = "";
            foreach (var r in sim.Regiments) if (r.Team == 1) where += $" {r.Type}@{r.Centroid.x:0},{r.Centroid.y:0}";
            Assert.Greater(near, 0, $"nobody marched to the east gate ({sim.FeintWhy}, spot {spot}, t {sim.Time:0}, {sim.Phase(1)}):{where}");
            Assert.IsTrue(townThere, "the town sent nobody to the east gate");
        }
    }
}
