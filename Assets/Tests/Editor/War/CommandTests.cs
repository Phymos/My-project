using HordeSimulator.War;
using NUnit.Framework;
using Unity.Mathematics;

namespace HordeSimulator.Tests
{
    /// <summary>The AI orders at a man's pace (WarSim.Command): a command now and then; orders sent together are one.</summary>
    public class CommandTests
    {
        private static bool[] Open(int w, int h)
        {
            var walk = new bool[w * h];
            for (int i = 0; i < walk.Length; i++) walk[i] = true;
            return walk;
        }

        [Test]
        public void SeveralRegimentsAtOneEnemy_AreOneCommand()
        {
            using var sim = new WarSim(Open(140, 140), 140, 140);
            sim.AddRegiment(0, UnitType.Shield, 60, new float2(70, 110), new float2(0, -1), 12);
            for (int k = 0; k < 4; k++) sim.AddRegiment(1, UnitType.Spear, 60, new float2(25 + k * 30, 20), new float2(0, 1), 12);
            sim.Build();
            sim.AiTeam[1] = true;
            sim.CommandBurst = 1;
            sim.CommandEvery = 30f;
            for (int s = 0; s < 30 * 3; s++) sim.Step(1f / 30f);
            for (int k = 1; k <= 4; k++)
                Assert.AreEqual(RegimentOrder.Charge, sim.Regiments[k].Order, "all four sent at the one enemy with one command");
        }

        [Test]
        public void ManyTargets_TheOrdersComeOneAfterAnother()
        {
            using var sim = new WarSim(Open(140, 140), 140, 140);
            // three enemies far apart, an attacker below each: three different orders
            for (int k = 0; k < 3; k++) sim.AddRegiment(0, UnitType.Shield, 60, new float2(20 + k * 50, 120), new float2(0, -1), 12);
            for (int k = 0; k < 3; k++) sim.AddRegiment(1, UnitType.Spear, 60, new float2(20 + k * 50, 15), new float2(0, 1), 12);
            sim.Build();
            sim.AiTeam[1] = true;
            sim.CommandBurst = 1;
            sim.CommandEvery = 10f;
            int Ordered()
            {
                int n = 0;
                for (int k = 3; k < 6; k++) if (sim.Regiments[k].Order != RegimentOrder.Hold) n++;
                return n;
            }
            for (int s = 0; s < 30 * 3; s++) sim.Step(1f / 30f);
            Assert.AreEqual(1, Ordered(), "one command to start with: one regiment set going");
            for (int s = 0; s < 30 * 10; s++) sim.Step(1f / 30f);
            Assert.AreEqual(2, Ordered(), "the next one ten seconds later");
            for (int s = 0; s < 30 * 10; s++) sim.Step(1f / 30f);
            Assert.AreEqual(3, Ordered());
        }

        [Test]
        public void WithoutTheLimit_EverythingAtOnce()
        {
            using var sim = new WarSim(Open(140, 140), 140, 140);
            for (int k = 0; k < 3; k++) sim.AddRegiment(0, UnitType.Shield, 60, new float2(20 + k * 50, 120), new float2(0, -1), 12);
            for (int k = 0; k < 3; k++) sim.AddRegiment(1, UnitType.Spear, 60, new float2(20 + k * 50, 15), new float2(0, 1), 12);
            sim.Build();
            sim.AiTeam[1] = true;
            sim.CommandLimit = false;
            for (int s = 0; s < 30 * 3; s++) sim.Step(1f / 30f);
            for (int k = 3; k < 6; k++) Assert.AreNotEqual(RegimentOrder.Hold, sim.Regiments[k].Order);
        }
    }
}
