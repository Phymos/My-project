using HordeSimulator.War;
using NUnit.Framework;
using Unity.Mathematics;

namespace HordeSimulator.Tests
{
    /// <summary>M1 of the medieval siege direction: regiments, formations, melee (headless WarSim).</summary>
    public class WarSimTests
    {
        private static bool[] Open(int w, int h)
        {
            var walk = new bool[w * h];
            for (int i = 0; i < walk.Length; i++) walk[i] = true;
            return walk;
        }

        [Test]
        public void Formation_FillsRanksBehindTheAnchor()
        {
            using var sim = new WarSim(Open(80, 80), 80, 80);
            sim.AddRegiment(0, UnitType.Shield, 100, new float2(40, 40), new float2(0, 1), 20);
            sim.Build();
            var r = sim.Regiments[0];
            Assert.AreEqual(20, r.FilesNow);
            int ahead = 0;
            for (int i = 0; i < sim.Count; i++)
                if (sim.Slot[i].y > 40f) ahead++;
            Assert.AreEqual(0, ahead, "every slot is on or behind the front line");
            for (int s = 0; s < 60; s++) sim.Step(1f / 30f);
            float err = 0f;
            for (int i = 0; i < sim.Count; i++) err += math.distance(sim.Pos[i], sim.Slot[i]);
            Assert.Less(err / sim.Count, 0.6f, "soldiers stand in their slots");
        }

        [Test]
        public void Formation_NarrowsInAStreet()
        {
            int w = 80;
            var walk = Open(w, w);
            // a 6-cell wide street running north at x 37..42
            for (int z = 0; z < w; z++)
            for (int x = 0; x < w; x++)
                walk[z * w + x] = x >= 37 && x <= 42;
            using var sim = new WarSim(walk, w, w);
            sim.AddRegiment(0, UnitType.Spear, 120, new float2(40, 60), new float2(0, 1), 20);
            sim.Build();
            Assert.LessOrEqual(sim.Regiments[0].FilesNow, 15, "the line narrows to the street (6 cells = 15 m, ~1 m a man)");
            Assert.GreaterOrEqual(sim.Regiments[0].FilesNow, 10, "but still fills it");
        }

        [Test]
        public void Move_MarchesTheRegimentToTheTarget()
        {
            using var sim = new WarSim(Open(120, 120), 120, 120);
            sim.AddRegiment(0, UnitType.Spear, 80, new float2(30, 30), new float2(1, 0), 10);
            sim.Build();
            var r = sim.Regiments[0];
            sim.OrderMove(r, new float2(80, 60), new float2(0, 1));
            for (int s = 0; s < 30 * 90 && r.Order != RegimentOrder.Hold; s++) sim.Step(1f / 30f);
            Assert.AreEqual(RegimentOrder.Hold, r.Order, "arrived and holding");
            Assert.Less(math.distance(r.Centroid, new float2(80, 60)), 8f);
            Assert.Greater(math.dot(r.Facing, new float2(0, 1)), 0.95f, "faces the ordered way");
        }

        [Test]
        public void Route_FollowsTheDrawnWaypoints()
        {
            using var sim = new WarSim(Open(120, 120), 120, 120);
            sim.AddRegiment(0, UnitType.Spear, 60, new float2(20, 60), new float2(1, 0), 10);
            sim.Build();
            var r = sim.Regiments[0];
            // a detour through (60, 20) instead of the straight way east
            sim.OrderPath(r, new[] { new float2(60, 20), new float2(100, 60) }, new float2(1, 0));
            float closest = float.MaxValue;
            for (int s = 0; s < 30 * 150 && r.Order != RegimentOrder.Hold; s++)
            {
                sim.Step(1f / 30f);
                closest = math.min(closest, math.distance(r.Anchor, new float2(60, 20)));
            }
            Assert.Less(closest, 2f, "passed the waypoint");
            Assert.Less(math.distance(r.Anchor, new float2(100, 60)), 1f, "ended at the last point");
        }

        [Test]
        public void Move_AroundABuilding_NobodyIsLeftBehind()
        {
            int w = 100;
            var walk = Open(w, w);
            for (int z = 30; z < 70; z++)
            for (int x = 30; x < 70; x++)
                walk[z * w + x] = false; // a big block in the way
            using var sim = new WarSim(walk, w, w);
            sim.AddRegiment(0, UnitType.Spear, 160, new float2(22, 50), new float2(1, 0), 24);
            sim.Build();
            var r = sim.Regiments[0];
            sim.OrderMove(r, new float2(50, 85), new float2(0, 1));
            for (int s = 0; s < 30 * 180 && r.Order != RegimentOrder.Hold; s++) sim.Step(1f / 30f);
            for (int s = 0; s < 30 * 10; s++) sim.Step(1f / 30f);
            Assert.AreEqual(RegimentOrder.Hold, r.Order, "arrived");
            int behind = 0;
            for (int i = 0; i < sim.Count; i++) if (math.distance(sim.Pos[i], sim.Slot[i]) > 3f) behind++;
            Assert.AreEqual(0, behind, "everyone reached a place in the formation");
        }

        [Test]
        public void Detach_SplitAndMerge_KeepEverySoldier()
        {
            using var sim = new WarSim(Open(120, 120), 120, 120);
            sim.AddRegiment(0, UnitType.Spear, 80, new float2(60, 60), new float2(0, 1), 16);
            sim.Build();
            var r = sim.Regiments[0];
            var some = new System.Collections.Generic.List<int>();
            for (int k = 0; k < 30; k++) some.Add(r.Members[k]);
            var det = sim.Detach(r, some);
            Assert.IsNotNull(det);
            Assert.AreEqual(50, r.Alive);
            Assert.AreEqual(30, det.Alive);
            foreach (int i in det.Members) Assert.AreEqual(det.Id, sim.Reg[i]);

            // the detachment marches off on its own
            sim.OrderMove(det, new float2(30, 90), new float2(0, 1));
            for (int s = 0; s < 30 * 60 && det.Order != RegimentOrder.Hold; s++) sim.Step(1f / 30f);
            Assert.Less(math.distance(det.Centroid, new float2(30, 90)), 6f);
            Assert.Less(math.distance(r.Centroid, new float2(60, 60)), 6f, "the rest stayed");

            var half = sim.SplitHalf(r);
            Assert.IsNotNull(half);
            Assert.AreEqual(50, r.Alive + half.Alive);

            var merged = sim.Merge(new[] { r, half, det });
            Assert.AreEqual(80, merged.Alive, "all back together");
            int inMerged = 0;
            for (int i = 0; i < sim.Count; i++) if (sim.Reg[i] == merged.Id) inMerged++;
            Assert.AreEqual(80, inMerged);
        }

        [Test]
        public void Battle_BothSidesTakeLosses_AndNothingBreaks()
        {
            using var sim = new WarSim(Open(160, 160), 160, 160);
            var f = new float2(1, 0);
            sim.AddRegiment(0, UnitType.Shield, 160, new float2(60, 80), f, 20);
            sim.AddRegiment(0, UnitType.Archer, 100, new float2(48, 80), f, 22);
            sim.AddRegiment(1, UnitType.Spear, 160, new float2(100, 80), -f, 20);
            sim.AddRegiment(1, UnitType.Cavalry, 60, new float2(100, 100), -f, 12);
            sim.Build();
            sim.AiTeam[1] = true;
            for (int s = 0; s < 30 * 60; s++) sim.Step(1f / 30f);
            Assert.Greater(sim.Losses[0], 0);
            Assert.Greater(sim.Losses[1], 0);
            for (int i = 0; i < sim.Count; i++)
            {
                Assert.IsFalse(math.any(math.isnan(sim.Pos[i])), "no NaN positions");
                if (sim.Alive[i] == 1) Assert.IsTrue(sim.Walkable(sim.Pos[i]), "nobody inside a wall");
            }
        }

        [Test]
        public void ShieldWall_HoldsWhereItStands()
        {
            using var sim = new WarSim(Open(160, 160), 160, 160);
            var f = new float2(1, 0);
            sim.AddRegiment(0, UnitType.Shield, 160, new float2(60, 80), f, 20);
            sim.AddRegiment(1, UnitType.Spear, 160, new float2(100, 80), -f, 20);
            sim.Build();
            sim.AiTeam[1] = true;
            float c0 = sim.Regiments[0].Centroid.x;
            for (int s = 0; s < 30 * 45; s++) sim.Step(1f / 30f);
            Assert.IsTrue(sim.Regiments[0].Engaged, "the spears reached the wall");
            // the braced wall is pushed back by less than two ranks
            Assert.Less(c0 - sim.Regiments[0].Centroid.x, 1.6f);
        }
    }
}
