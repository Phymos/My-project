using System.Collections.Generic;
using HordeSimulator.War;
using NUnit.Framework;
using Unity.Mathematics;

namespace HordeSimulator.Tests
{
    /// <summary>The fog of war (WarSim.Vision): walls and woods hide men, the gatehouse's watch sees out, the AI knows only what is seen.</summary>
    public class VisionTests
    {
        private static bool[] Open(int w, int h)
        {
            var walk = new bool[w * h];
            for (int i = 0; i < walk.Length; i++) walk[i] = true;
            return walk;
        }

        /// <summary>A wall across the field at z = 50 with a gate (x 48..51); the town is the north.</summary>
        private static WarSim Walled()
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
            sim.AddStructure(HordeSimulator.Map.Fortification.Gate, gateCells.ToArray(), 0, 3f);
            return sim;
        }

        [Test]
        public void TheWall_HidesTheTown_TheGatehouseSeesOut()
        {
            using var sim = Walled();
            sim.AddRegiment(0, UnitType.Spear, 40, new float2(50, 80), new float2(0, -1), 10); // in the town
            sim.AddRegiment(1, UnitType.Shield, 40, new float2(50, 20), new float2(0, 1), 10);  // out in the field
            sim.AddRegiment(0, UnitType.Cavalry, 20, new float2(15, 25), new float2(1, 0), 10); // the town's horse, outside
            sim.Fog = true;
            sim.Build();
            sim.Look();
            var town = sim.Regiments[0];
            var field = sim.Regiments[1];
            var horse = sim.Regiments[2];
            Assert.IsFalse(sim.Sees(1, town), "the attackers see through the wall");
            Assert.IsTrue(sim.Sees(0, field), "the gatehouse's watch does not see the field");
            Assert.IsTrue(sim.Sees(1, horse), "the horse out in the open is not seen");
            Assert.IsNull(sim.NearestEnemy(field, UnitType.Spear), "the AI goes for a regiment it cannot see");
            Assert.IsTrue(sim.LastSeen(0, field, out var at, out _) && math.distance(at, field.Centroid) < 1f);

            sim.Fog = false;
            Assert.IsTrue(sim.Sees(1, town), "with the fog off everything is seen");
        }

        [Test]
        public void TheWood_HidesMen_UntilOneIsNear()
        {
            int w = 160;
            using var sim = new WarSim(Open(w, w), w, w);
            var cover = new bool[w * w];
            for (int z = 60; z < 100; z++)
            for (int x = 60; x < 100; x++) cover[z * w + x] = true;
            sim.AddRegiment(0, UnitType.Shield, 40, new float2(80, 20), new float2(0, 1), 10);  // in the open, 60 off
            sim.AddRegiment(1, UnitType.Spear, 30, new float2(80, 80), new float2(0, -1), 10);  // in the wood
            sim.AddRegiment(1, UnitType.Archer, 30, new float2(130, 30), new float2(-1, 0), 10); // in the open, 50 off
            sim.Cover = cover;
            sim.Fog = true;
            sim.Build();
            sim.Look();
            Assert.IsFalse(sim.Sees(0, sim.Regiments[1]), "men in the wood are seen from far off");
            Assert.IsTrue(sim.Sees(0, sim.Regiments[2]), "men in the open are not seen");
            Assert.IsTrue(sim.Sees(1, sim.Regiments[0]), "the archers in the open do not see them");

            // walk into the wood: now they are seen
            sim.OrderMove(sim.Regiments[0], new float2(80, 70), new float2(0, 1));
            for (int s = 0; s < 30 * 90 && !sim.Sees(0, sim.Regiments[1]); s++) sim.Step(1f / 30f);
            Assert.IsTrue(sim.Sees(0, sim.Regiments[1]), "men in the wood are not seen even from its edge");
        }
    }
}
