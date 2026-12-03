using System.Collections.Generic;
using HordeSimulator.Map;
using HordeSimulator.War;
using NUnit.Framework;
using Unity.Mathematics;

namespace HordeSimulator.Tests
{
    /// <summary>M2-4: townsfolk, shelters, work (barricades, repairs), militia and resistance (headless WarSim).</summary>
    public class CivilianTests
    {
        private const float Dt = 1f / 30f;

        private static bool[] Open(int w, int h)
        {
            var walk = new bool[w * h];
            for (int i = 0; i < walk.Length; i++) walk[i] = true;
            return walk;
        }

        private static List<int> Cells(int w, int x0, int z0, int x1, int z1, bool[] walk = null)
        {
            var l = new List<int>();
            for (int z = z0; z <= z1; z++)
            for (int x = x0; x <= x1; x++)
                if (walk == null || walk[z * w + x]) l.Add(z * w + x);
            return l;
        }

        /// <summary>A shelter: a 4x4 block of building at (x, z), its doors the ring of cells around it.</summary>
        private static void Shelter(WarSim sim, bool[] walk, int w, int x, int z)
        {
            var doors = new List<int>();
            for (int dz = -1; dz <= 4; dz++)
            for (int dx = -1; dx <= 4; dx++)
            {
                bool inside = dx >= 0 && dx < 4 && dz >= 0 && dz < 4;
                if (!inside) doors.Add((z + dz) * w + x + dx);
            }
            sim.AddShelter("Kilise", new float2(x + 2f, z + 2f), doors);
        }

        private static bool[] WithBlock(bool[] walk, int w, int x, int z)
        {
            for (int dz = 0; dz < 4; dz++)
            for (int dx = 0; dx < 4; dx++)
                walk[(z + dz) * w + x + dx] = false;
            return walk;
        }

        private static void Run(WarSim sim, float seconds)
        {
            for (int s = 0; s < (int)(seconds / Dt); s++) sim.Step(Dt);
        }

        [Test]
        public void Civilians_GoToTheShelterAndHide()
        {
            int w = 80;
            var walk = WithBlock(Open(w, w), w, 40, 40);
            using var sim = new WarSim(walk, w, w);
            sim.AddRegiment(0, UnitType.Shield, 10, new float2(10, 10), new float2(0, 1), 5);
            sim.AddRegiment(1, UnitType.Shield, 10, new float2(70, 70), new float2(0, -1), 5);
            Shelter(sim, walk, w, 40, 40);
            sim.AddCivilians(0, Cells(w, 30, 30, 55, 55, walk), 60);
            sim.Build();
            Assert.AreEqual(60, sim.CivAlive);
            Run(sim, 70f); // they set off over the first 45 s (milling about the streets till then)
            Assert.Greater(sim.CivSheltered, 50, "nearly everyone made it inside");
            Assert.AreEqual(sim.CivSheltered, sim.Shelters[0].Inside);
        }

        [Test]
        public void Shelter_WhenFull_TheRestCrowdAtItsDoors()
        {
            int w = 80;
            var walk = WithBlock(Open(w, w), w, 40, 40);
            using var sim = new WarSim(walk, w, w);
            sim.AddRegiment(0, UnitType.Shield, 10, new float2(10, 10), new float2(0, 1), 5);
            sim.AddRegiment(1, UnitType.Shield, 10, new float2(70, 70), new float2(0, -1), 5);
            var doors = new List<int>();
            for (int dz = -1; dz <= 4; dz++)
            for (int dx = -1; dx <= 4; dx++)
                if (!(dx >= 0 && dx < 4 && dz >= 0 && dz < 4)) doors.Add((40 + dz) * w + 40 + dx);
            sim.AddShelter("Kilise", new float2(42f, 42f), doors, 20);
            sim.AddCivilians(0, Cells(w, 30, 30, 55, 55, walk), 60);
            sim.Build();
            Run(sim, 70f);
            Assert.AreEqual(20, sim.Shelters[0].Inside, "it holds 20");
            int atDoors = 0;
            for (int i = 0; i < sim.CivCount; i++)
                if (sim.IsVisibleCivilian(i) && math.distance(sim.CivPos[i], new float2(42f, 42f)) < 8f) atDoors++;
            Assert.Greater(atDoors, 30, "the others stand in a crowd at its doors, in sight");
        }

        [Test]
        public void Enemy_KillsTheUnarmed_AndResistanceHardens()
        {
            int w = 60;
            using var sim = new WarSim(Open(w, w), w, w);
            sim.AddRegiment(0, UnitType.Shield, 10, new float2(5, 5), new float2(0, 1), 5);
            sim.AddRegiment(1, UnitType.Shield, 40, new float2(30, 32), new float2(0, -1), 10);
            // no shelter: the crowd has nowhere to go, in the middle of the enemy
            sim.AddCivilians(0, Cells(w, 26, 26, 34, 34), 40);
            sim.Build();
            Run(sim, 10f);
            Assert.Greater(sim.Massacred, 0, "the enemy killed townsfolk");
            Assert.Greater(sim.Resistance, 0f);
            Assert.Greater(sim.TeamAttackMul[0], 1f, "the defenders strike harder");
            Assert.AreEqual(1f, sim.TeamAttackMul[1]);
            Assert.AreEqual(sim.Massacred, sim.CivilianLosses);
        }

        private static float MeanNearestEnemy(WarSim sim)
        {
            float sum = 0f;
            int n = 0;
            for (int i = 0; i < sim.CivCount; i++)
            {
                if (!sim.IsVisibleCivilian(i)) continue;
                float best = float.MaxValue;
                for (int j = 0; j < sim.Count; j++)
                    if (sim.Alive[j] == 1 && sim.Team[j] != 0) best = math.min(best, math.distance(sim.Pos[j], sim.CivPos[i]));
                sum += best;
                n++;
            }
            return n == 0 ? 0f : sum / n;
        }

        [Test]
        public void NoShelterLeft_TheyPanicAndRunFromTheEnemy()
        {
            int w = 80;
            using var sim = new WarSim(Open(w, w), w, w);
            sim.AddRegiment(0, UnitType.Shield, 10, new float2(70, 70), new float2(0, 1), 5);
            sim.AddRegiment(1, UnitType.Shield, 20, new float2(20, 40), new float2(1, 0), 5);
            sim.AddCivilians(0, Cells(w, 26, 34, 34, 46), 40); // no shelter at all, the enemy close by
            sim.Build();
            float before = MeanNearestEnemy(sim);
            Run(sim, 1f);
            Assert.Greater(sim.CivFleeing, 30, "they panic");
            Run(sim, 8f);
            Assert.Greater(MeanNearestEnemy(sim), before + 10f, "and run away from the enemy");
        }

        [Test]
        public void Barricade_IsBuiltByWorkers_AndBlocksTheWay()
        {
            int w = 80;
            var walk = WithBlock(Open(w, w), w, 20, 20);
            using var sim = new WarSim(walk, w, w);
            sim.AddRegiment(0, UnitType.Shield, 10, new float2(10, 70), new float2(0, 1), 5);
            sim.AddRegiment(1, UnitType.Shield, 10, new float2(70, 75), new float2(0, -1), 5);
            Shelter(sim, walk, w, 20, 20);
            sim.AddCivilians(0, Cells(w, 15, 15, 30, 30, walk), 30);
            sim.Build();
            Run(sim, 15f); // into the shelter
            var bar = sim.PlanBarricade(new float2(30.5f, 40.5f), new float2(36.5f, 40.5f), out string why);
            Assert.IsNotNull(bar, why);
            Assert.AreEqual(7, bar.Cells.Length);
            Assert.IsTrue(sim.Walkable(new float2(33.5f, 40.5f)), "open while it is being built");
            float t = 0f;
            while (!bar.Built && t < 90f) { sim.Step(Dt); t += Dt; }
            Assert.IsTrue(bar.Built, "built");
            Assert.Greater(t, 20f, "it takes the workers a while");
            Assert.Less(t, 60f);
            Assert.IsFalse(sim.Walkable(new float2(33.5f, 40.5f)), "the barricade blocks the way");
            Run(sim, 15f);
            Assert.AreEqual(0, sim.CivWorking, "the workers went back");
        }

        [Test]
        public void Barricade_TooLong_IsCut_AndNotIntoBuildings()
        {
            int w = 80;
            var walk = WithBlock(Open(w, w), w, 20, 20);
            using var sim = new WarSim(walk, w, w);
            sim.AddRegiment(0, UnitType.Shield, 10, new float2(10, 70), new float2(0, 1), 5);
            Shelter(sim, walk, w, 20, 20);
            sim.AddCivilians(0, Cells(w, 10, 10, 35, 35, walk), 60);
            sim.Build();
            var bar = sim.PlanBarricade(new float2(10.5f, 50.5f), new float2(40.5f, 50.5f), out _);
            Assert.AreEqual(CivilianRules.BarricadeMaxCells, bar.Cells.Length);
            Assert.IsNull(sim.PlanBarricade(new float2(21.5f, 21.5f), new float2(22.5f, 22.5f), out string why), "not inside a building");
            Assert.IsNotNull(why);
        }

        [Test]
        public void Barricades_AtOnce_DependOnTheTownsfolk()
        {
            int w = 80;
            var walk = WithBlock(Open(w, w), w, 20, 20);
            using var sim = new WarSim(walk, w, w);
            sim.AddRegiment(0, UnitType.Shield, 10, new float2(10, 70), new float2(0, 1), 5);
            Shelter(sim, walk, w, 20, 20);
            sim.AddCivilians(0, Cells(w, 15, 15, 30, 30, walk), 13); // two crews of six
            sim.Build();
            Assert.AreEqual(2, sim.BarricadeLimit);
            Assert.IsNotNull(sim.PlanBarricade(new float2(40.5f, 40.5f), new float2(44.5f, 40.5f), out _));
            Assert.IsNotNull(sim.PlanBarricade(new float2(40.5f, 50.5f), new float2(44.5f, 50.5f), out _));
            Assert.IsNull(sim.PlanBarricade(new float2(40.5f, 60.5f), new float2(44.5f, 60.5f), out string why), "a third has nobody to build it");
            StringAssert.Contains("işçi", why);
        }

        [Test]
        public void Barricade_IsHackedDown_QuicklyBySwords()
        {
            int w = 80;
            var walk = Open(w, w);
            // a street: x 30..37, walls of houses either side; the barricade closes it at z 40
            for (int z = 0; z < w; z++)
            for (int x = 0; x < w; x++)
                if (x >= 20 && x <= 47 && (x < 30 || x > 37)) walk[z * w + x] = false;
            WithBlock(walk, w, 32, 4);
            using var sim = new WarSim(walk, w, w);
            sim.AddRegiment(0, UnitType.Shield, 10, new float2(33, 20), new float2(0, 1), 5);
            sim.AddRegiment(1, UnitType.Spear, 40, new float2(33, 60), new float2(0, -1), 8);
            Shelter(sim, walk, w, 32, 4); // a church in the street, behind the defenders
            sim.AddCivilians(0, Cells(w, 30, 2, 37, 12, walk), 20);
            sim.Build();
            var bar = sim.PlanBarricade(new float2(30.5f, 40.5f), new float2(37.5f, 40.5f), out string why);
            Assert.IsNotNull(bar, why);
            float t = 0f;
            while (!bar.Built && t < 90f) { sim.Step(Dt); t += Dt; }
            Assert.IsTrue(bar.Built);
            Assert.IsFalse(sim.Walkable(new float2(33.5f, 40.5f)));
            // the attackers are ordered at the far side of it: they reach it and hack it down
            sim.OrderMove(sim.Regiments[1], new float2(33.5f, 30f), new float2(0, -1));
            t = 0f;
            while (!bar.Gone && t < 60f) { sim.Step(Dt); t += Dt; }
            Assert.IsTrue(bar.Gone, "hacked down");
            Assert.IsTrue(sim.Walkable(new float2(33.5f, 40.5f)), "the street is open again");
        }

        [Test]
        public void Ai_BreaksABarricadeThatClosesTheOnlyWay()
        {
            int w = 80;
            var walk = Open(w, w);
            for (int z = 0; z < w; z++)
            for (int x = 0; x < w; x++)
                if (x >= 20 && x <= 47 && (x < 30 || x > 37)) walk[z * w + x] = false;
            // the street is the only way: close the open ground beside the houses too
            for (int z = 0; z < w; z++)
            for (int x = 0; x < w; x++)
                if (z == 45 && (x < 20 || x > 47)) walk[z * w + x] = false;
            WithBlock(walk, w, 32, 4);
            using var sim = new WarSim(walk, w, w);
            sim.AddRegiment(0, UnitType.Shield, 10, new float2(33, 15), new float2(0, 1), 5);
            sim.AddRegiment(1, UnitType.Spear, 40, new float2(33, 65), new float2(0, -1), 8);
            Shelter(sim, walk, w, 32, 4); // a church in the street, behind the defenders
            sim.AddCivilians(0, Cells(w, 30, 2, 37, 12, walk), 20);
            sim.Build();
            var bar = sim.PlanBarricade(new float2(30.5f, 40.5f), new float2(37.5f, 40.5f), out string why);
            Assert.IsNotNull(bar, why);
            float t = 0f;
            while (!bar.Built && t < 90f) { sim.Step(Dt); t += Dt; }
            Assert.IsTrue(bar.Built);
            sim.AiTeam[1] = true;
            t = 0f;
            while (!bar.Gone && t < 90f) { sim.Step(Dt); t += Dt; }
            Assert.IsTrue(bar.Gone, "the AI broke through");
        }

        [Test]
        public void Ai_GoesRoundABarricadeWhenTheWayRoundIsShort()
        {
            int w = 80;
            var walk = WithBlock(Open(w, w), w, 5, 5);
            // a wide square, the barricade across part of it: the way round is a few cells longer
            using var sim = new WarSim(walk, w, w);
            sim.AddRegiment(0, UnitType.Shield, 10, new float2(40, 20), new float2(0, 1), 5);
            sim.AddRegiment(1, UnitType.Spear, 30, new float2(40, 60), new float2(0, -1), 8);
            Shelter(sim, walk, w, 5, 5);
            sim.AddCivilians(0, Cells(w, 2, 2, 12, 12, walk), 20);
            sim.Build();
            var bar = sim.PlanBarricade(new float2(36.5f, 40.5f), new float2(43.5f, 40.5f), out string why);
            Assert.IsNotNull(bar, why);
            float t = 0f;
            while (!bar.Built && t < 90f) { sim.Step(Dt); t += Dt; }
            Assert.IsTrue(bar.Built);
            sim.AiTeam[1] = true;
            Run(sim, 45f);
            Assert.IsFalse(bar.Gone, "left standing (men passing by may hack at it a little)");
            Assert.Greater(sim.Losses[0], 0, "they went round and fought");
        }

        [Test]
        public void Gate_BrokenIsMended_AndShutsAgain()
        {
            int w = 80;
            var walk = WithBlock(Open(w, w), w, 20, 20);
            // a wall across z = 50, a gate at x 48..51
            var wallCells = new List<int>();
            var gateCells = new List<int>();
            for (int x = 0; x < w; x++)
            {
                walk[50 * w + x] = false;
                if (x >= 48 && x <= 51) gateCells.Add(50 * w + x); else wallCells.Add(50 * w + x);
            }
            using var sim = new WarSim(walk, w, w);
            sim.AddStructure(Fortification.Wall, wallCells.ToArray(), 0, 2.8f);
            var gate = sim.AddStructure(Fortification.Gate, gateCells.ToArray(), 0, 3.2f);
            sim.AddRegiment(0, UnitType.Shield, 10, new float2(10, 10), new float2(0, 1), 5);
            sim.AddRegiment(1, UnitType.Shield, 10, new float2(10, 75), new float2(0, -1), 5);
            Shelter(sim, walk, w, 20, 20);
            sim.AddCivilians(0, Cells(w, 15, 15, 35, 35, walk), 30);
            sim.Build();
            // the enemy hacks the (nearly broken) gate down, then is gone
            gate.Hp = 1f;
            var foe = sim.Regiments[1];
            sim.OrderMove(foe, sim.AccessPoint(foe, gate), new float2(0, -1), -1, true);
            float t = 0f;
            while (!gate.Broken && t < 60f) { sim.Step(Dt); t += Dt; }
            Assert.IsTrue(gate.Broken, "broken");
            for (int i = 0; i < sim.Count; i++) if (sim.Team[i] == 1) sim.Alive[i] = 0;
            Assert.IsTrue(sim.Walkable(gate.Center));
            var work = sim.PlanRepair(gate.Center, out string why);
            Assert.IsNotNull(work, why);
            Assert.AreEqual(WorkKind.RepairGate, work.Kind);
            Run(sim, 80f);
            Assert.IsFalse(gate.Broken, "shut again");
            Assert.IsFalse(sim.Walkable(gate.Center));
            Assert.Greater(gate.Hp, 0.3f * gate.MaxHp, "mended");
        }

        [Test]
        public void Militia_HalfTheAbleMen_ComeOutArmed()
        {
            int w = 80;
            var walk = WithBlock(Open(w, w), w, 40, 40);
            using var sim = new WarSim(walk, w, w);
            sim.AddRegiment(0, UnitType.Shield, 10, new float2(10, 10), new float2(0, 1), 5);
            sim.AddRegiment(1, UnitType.Shield, 10, new float2(70, 75), new float2(0, -1), 5);
            Shelter(sim, walk, w, 40, 40);
            sim.AddCivilians(0, Cells(w, 30, 30, 55, 55, walk), 100);
            sim.Build();
            Run(sim, 30f);
            var s = sim.Shelters[0];
            int able = s.AbleInside, inside = s.Inside;
            Assert.Greater(able, 20);
            int strength = sim.Strength[0];
            var m = sim.ArmShelter(s, out string why);
            Assert.IsNotNull(m, why);
            Assert.AreEqual(UnitType.Militia, m.Type);
            Assert.AreEqual(able / 2, m.Alive);
            Assert.AreEqual(inside - m.Alive, s.Inside);
            Assert.AreEqual(strength + m.Alive, sim.Strength[0], "they fight for the town now");
            Run(sim, 2f);
            Assert.AreEqual(m.Alive, m.Initial, "standing at the door");
        }
    }
}
