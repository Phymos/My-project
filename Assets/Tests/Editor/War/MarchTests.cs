using System.Collections.Generic;
using HordeSimulator.War;
using NUnit.Framework;
using Unity.Mathematics;

namespace HordeSimulator.Tests
{
    /// <summary>Marching in streets: columns keep their files, several regiments sent down one street queue.</summary>
    public class MarchTests
    {
        private const int W = 140;

        /// <summary>An open square in the west (x &lt; 24), a street 6 cells wide east from it (z 40..45), houses elsewhere.
        /// With doorways: every 10 cells a recess 3 long, 2 deep on the north side.</summary>
        private static bool[] Street(bool doorways)
        {
            var walk = new bool[W * W];
            for (int z = 0; z < W; z++)
            for (int x = 0; x < W; x++)
            {
                bool square = x < 24;
                bool street = z >= 40 && z <= 45;
                bool door = doorways && x >= 24 && (x % 10) < 3 && (z == 46 || z == 47);
                walk[z * W + x] = square || street || door;
            }
            return walk;
        }

        [Test]
        public void GroupMove_DownAStreet_TheRegimentsQueueInIt()
        {
            using var sim = new WarSim(Street(false), W, W);
            sim.AddRegiment(0, UnitType.Spear, 120, new float2(12, 20), new float2(1, 0), 12);
            sim.AddRegiment(0, UnitType.Spear, 120, new float2(12, 42), new float2(1, 0), 12);
            sim.AddRegiment(0, UnitType.Spear, 120, new float2(12, 64), new float2(1, 0), 12);
            sim.Build();
            var sel = new List<Regiment>(sim.Regiments);
            var p = new float2(120, 42.5f);
            sim.OrderGroupMove(sel, p, new float2(1, 0));
            // side by side they would stand in the houses: one behind the other in the street instead
            var xs = new List<float>();
            foreach (var r in sim.Regiments)
            {
                var d = r.Destination;
                Assert.That(d.y, Is.InRange(40f, 46f), $"regiment {r.Id} is sent into the street, not behind the houses ({d})");
                xs.Add(d.x);
            }
            xs.Sort();
            Assert.Greater(xs[2] - xs[1], 5f, "each stops behind the one in front");
            Assert.Greater(xs[1] - xs[0], 5f, "each stops behind the one in front");
            Assert.Greater(xs[2], 110f, "the first takes the spot");
            // and they all get there
            for (int s = 0; s < 30 * 200; s++)
            {
                sim.Step(1f / 30f);
                bool all = true;
                foreach (var r in sim.Regiments) if (r.Order != RegimentOrder.Hold) all = false;
                if (all) return;
            }
            Assert.Fail("not all three reached their places in the street");
        }

        [Test]
        public void GroupMove_OnOpenGround_SideBySide()
        {
            var open = new bool[W * W];
            for (int i = 0; i < open.Length; i++) open[i] = true;
            using var sim = new WarSim(open, W, W);
            sim.AddRegiment(0, UnitType.Spear, 120, new float2(40, 20), new float2(0, 1), 12);
            sim.AddRegiment(0, UnitType.Spear, 120, new float2(80, 20), new float2(0, 1), 12);
            sim.Build();
            sim.OrderGroupMove(new List<Regiment>(sim.Regiments), new float2(60, 100), new float2(0, 1));
            var a = sim.Regiments[0].Destination;
            var b = sim.Regiments[1].Destination;
            Assert.AreEqual(a.y, b.y, 0.5f, "in one line across the way they face");
            Assert.Greater(math.abs(a.x - b.x), 6f, "next to each other (a front of 12 apart), not on one spot");
        }

        [Test]
        public void OpenGround_MarchingPastOurBlock_GoesRoundIt()
        {
            var open = new bool[W * W];
            for (int i = 0; i < open.Length; i++) open[i] = true;
            using var sim = new WarSim(open, W, W);
            sim.AddRegiment(0, UnitType.Shield, 200, new float2(70, 70), new float2(0, 1), 20); // standing in the way
            sim.AddRegiment(0, UnitType.Spear, 200, new float2(70, 25), new float2(0, 1), 20);
            sim.Build();
            for (int s = 0; s < 30; s++) sim.Step(1f / 30f);
            var wall = sim.Regiments[0];
            var a = sim.Regiments[1];
            sim.OrderMove(a, new float2(70, 115), new float2(0, 1));
            int worstShoved = 0;
            for (int s = 0; s < 30 * 180 && a.Order != RegimentOrder.Hold; s++)
            {
                sim.Step(1f / 30f);
                if (s % 15 != 0) continue;
                int shoved = 0;
                foreach (int i in wall.Members) if (math.distance(sim.Pos[i], sim.Slot[i]) > 1.5f) shoved++;
                worstShoved = math.max(worstShoved, shoved);
            }
            Assert.AreEqual(RegimentOrder.Hold, a.Order, "it got past");
            Assert.Less(worstShoved, 20, "the block it passed stays in its ranks (not marched through)");
        }

        [Test]
        public void Arrived_NextToAHouse_TheMenStandStill()
        {
            // open ground with a house where part of the block would stand: those men cannot get to their places
            var walk = new bool[W * W];
            for (int z = 0; z < W; z++)
            for (int x = 0; x < W; x++)
                walk[z * W + x] = !(x >= 66 && x <= 70 && z >= 92 && z <= 96);
            using var sim = new WarSim(walk, W, W);
            sim.AddRegiment(0, UnitType.Spear, 160, new float2(70, 40), new float2(0, 1), 16);
            sim.Build();
            var r = sim.Regiments[0];
            sim.OrderMove(r, new float2(70, 100), new float2(0, 1));
            for (int s = 0; s < 30 * 120 && r.Order != RegimentOrder.Hold; s++) sim.Step(1f / 30f);
            Assert.AreEqual(RegimentOrder.Hold, r.Order, "it got there");
            for (int s = 0; s < 30 * 8; s++) sim.Step(1f / 30f); // settling down
            var before = new float2[r.Members.Length];
            for (int k = 0; k < before.Length; k++) before[k] = sim.Pos[r.Members[k]];
            for (int s = 0; s < 30 * 4; s++) sim.Step(1f / 30f);
            float most = 0f;
            for (int k = 0; k < before.Length; k++) most = math.max(most, math.distance(before[k], sim.Pos[r.Members[k]]));
            Assert.Less(most, 0.3f, "nobody keeps shoving about once the regiment has settled");
            foreach (int i in r.Members) Assert.IsTrue(sim.Walkable(sim.Pos[i]), "nobody stands in the house");
        }

        [Test]
        public void Column_PastDoorways_KeepsItsFiles()
        {
            using var sim = new WarSim(Street(true), W, W);
            sim.AddRegiment(0, UnitType.Spear, 240, new float2(12, 42.5f), new float2(1, 0), 20);
            sim.Build();
            var r = sim.Regiments[0];
            sim.OrderMove(r, new float2(130, 42.5f), new float2(1, 0));
            int changes = 0, last = r.FilesNow;
            bool inStreet = false;
            for (int s = 0; s < 30 * 150 && r.Order != RegimentOrder.Hold; s++)
            {
                sim.Step(1f / 30f);
                // squeezing in from the square, and forming up at the end, are not marching down the street
                if (r.Anchor.x < 40f || !r.Snake) { last = r.FilesNow; continue; }
                inStreet = true;
                if (r.FilesNow != last) changes++;
                last = r.FilesNow;
            }
            Assert.IsTrue(inStreet, "the column got into the street");
            Assert.LessOrEqual(changes, 2, "a doorway every few steps is no reason to reshuffle the ranks");
            Assert.AreEqual(RegimentOrder.Hold, r.Order, "it got to the end of the street");
        }
    }
}
