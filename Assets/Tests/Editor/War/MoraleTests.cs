using HordeSimulator.War;
using NUnit.Framework;
using Unity.Mathematics;

namespace HordeSimulator.Tests
{
    /// <summary>Morale (WarSim.Morale): it wears down slowly in a melee and the men strike softer for it.
    /// The older rules (RoutOn: shaken by losses and blows from behind, a broken regiment runs and rallies) are tested switched on.</summary>
    public class MoraleTests
    {
        private static bool[] Open(int w, int h)
        {
            var walk = new bool[w * h];
            for (int i = 0; i < walk.Length; i++) walk[i] = true;
            return walk;
        }

        [Test]
        public void Steady_RegimentKeepsFullMorale()
        {
            using var sim = new WarSim(Open(80, 80), 80, 80);
            sim.AddRegiment(0, UnitType.Shield, 100, new float2(40, 30), new float2(0, 1), 20);
            sim.AddRegiment(1, UnitType.Shield, 100, new float2(40, 70), new float2(0, -1), 20);
            sim.Build();
            for (int s = 0; s < 30 * 10; s++) sim.Step(1f / 30f);
            Assert.AreEqual(1f, sim.Regiments[0].Morale, 1e-4f, "nothing happened: nothing shakes it");
            Assert.IsFalse(sim.Regiments[0].Routing);
        }

        [Test]
        public void HitFromBehind_ByMore_TheRegimentBreaksAndRuns()
        {
            using var sim = new WarSim(Open(120, 120), 120, 120);
            // a small regiment facing north; a big one charges it from the south (its back)
            sim.AddRegiment(0, UnitType.Spear, 60, new float2(60, 60), new float2(0, 1), 12);
            sim.AddRegiment(1, UnitType.Shield, 240, new float2(60, 40), new float2(0, 1), 24);
            sim.Build();
            sim.RoutOn = true;
            var victim = sim.Regiments[0];
            sim.OrderCharge(sim.Regiments[1], victim.Id);
            bool broke = false;
            for (int s = 0; s < 30 * 60 && !broke; s++)
            {
                sim.Step(1f / 30f);
                broke = victim.Routing;
            }
            Assert.IsTrue(broke, "hit in the back by four times its men, it breaks");
            Assert.Greater(victim.Alive, 0, "it ran before it was wiped out");
            Assert.AreEqual(RegimentOrder.Retreat, victim.Order, "running for home");
            // a running regiment takes no orders
            sim.OrderMove(victim, new float2(10, 10), new float2(0, 1));
            Assert.AreEqual(RegimentOrder.Retreat, victim.Order);
        }

        [Test]
        public void Routed_RegimentRalliesWhenSafe()
        {
            using var sim = new WarSim(Open(160, 160), 160, 160);
            sim.AddRegiment(0, UnitType.Spear, 60, new float2(80, 80), new float2(0, 1), 12);
            sim.AddRegiment(1, UnitType.Shield, 60, new float2(20, 150), new float2(0, -1), 12);
            sim.Build();
            sim.RoutOn = true;
            var r = sim.Regiments[0];
            r.Morale = 0.1f; // shaken to breaking (the enemy far away)
            sim.Step(1f / 30f);
            for (int s = 0; s < 30 && !r.Routing; s++) sim.Step(1f / 30f);
            Assert.IsTrue(r.Routing, "below the break point it runs");
            bool rallied = false;
            for (int s = 0; s < 30 * 30 && !rallied; s++)
            {
                sim.Step(1f / 30f);
                rallied = !r.Routing;
            }
            Assert.IsTrue(rallied, "with no enemy near it calms down and rallies");
            Assert.AreEqual(RegimentOrder.Hold, r.Order);
            sim.OrderMove(r, new float2(80, 60), new float2(0, 1));
            Assert.AreEqual(RegimentOrder.Move, r.Order, "and takes orders again");
        }

        [Test]
        public void Rout_ShakesTheRegimentsBesideIt()
        {
            using var sim = new WarSim(Open(160, 160), 160, 160);
            sim.AddRegiment(0, UnitType.Spear, 60, new float2(70, 80), new float2(0, 1), 12);
            sim.AddRegiment(0, UnitType.Spear, 60, new float2(78, 80), new float2(0, 1), 12);
            sim.AddRegiment(1, UnitType.Shield, 60, new float2(20, 150), new float2(0, -1), 12);
            sim.Build();
            sim.RoutOn = true;
            sim.Regiments[0].Morale = 0.1f;
            for (int s = 0; s < 30 && !sim.Regiments[0].Routing; s++) sim.Step(1f / 30f);
            Assert.IsTrue(sim.Regiments[0].Routing);
            Assert.Less(sim.Regiments[1].Morale, 0.95f, "the one beside it saw it run");
        }

        [Test]
        public void Melee_WearsItDown_ItWaversLongBeforeItBreaks()
        {
            using var sim = new WarSim(Open(120, 120), 120, 120);
            // charged from behind by four times its number (with the older rules this one broke within a minute)
            sim.AddRegiment(0, UnitType.Spear, 60, new float2(60, 60), new float2(0, 1), 12);
            sim.AddRegiment(1, UnitType.Shield, 240, new float2(60, 40), new float2(0, 1), 24);
            sim.Build();
            var victim = sim.Regiments[0];
            sim.Commander[0] = -1; // (his fall would shake them: WarSim.Leadership)
            sim.OrderCharge(sim.Regiments[1], victim.Id);
            float fought = 0f, wavered = -1f, broke = -1f;
            for (int s = 0; s < 30 * 90 && victim.Alive > 0 && broke < 0f; s++)
            {
                sim.Step(1f / 30f);
                if (victim.Engaged) fought += 1f / 30f;
                if (victim.Wavering && wavered < 0f) wavered = sim.Time;
                if (victim.Routing) broke = sim.Time;
            }
            Assert.Greater(fought, 5f, "they fought");
            Assert.Less(victim.Morale, 1f, "fighting wears it down");
            if (broke >= 0f)
            {
                Assert.GreaterOrEqual(wavered, 0f, "it wavered first (the sign the player sees)");
                Assert.GreaterOrEqual(broke - wavered, WarSim.WaverGrace - 0.3f, "and only after a while");
                Assert.Greater(broke, 15f, "not at the first blow");
            }
        }

        [Test]
        public void LowMorale_TheMenStrikeSofter()
        {
            int Killed(float morale)
            {
                using var sim = new WarSim(Open(120, 120), 120, 120);
                sim.AddRegiment(0, UnitType.Shield, 120, new float2(60, 50), new float2(0, 1), 20);
                sim.AddRegiment(1, UnitType.Shield, 120, new float2(60, 56), new float2(0, -1), 20);
                sim.Build();
                sim.OrderCharge(sim.Regiments[0], sim.Regiments[1].Id);
                for (int s = 0; s < 30 * 20; s++)
                {
                    sim.Regiments[0].Morale = morale; // held there for the test
                    sim.Step(1f / 30f);
                }
                return sim.Regiments[1].Initial - sim.Regiments[1].Alive;
            }
            int steady = Killed(1f), shaken = Killed(0f);
            Assert.Greater(steady, 0, "the fight was on");
            Assert.Less(shaken, steady, "shaken men kill fewer");
        }

        [Test]
        public void Morale_IsDeterministic()
        {
            float Run()
            {
                using var sim = new WarSim(Open(120, 120), 120, 120);
                sim.AddRegiment(0, UnitType.Spear, 80, new float2(60, 60), new float2(0, 1), 16);
                sim.AddRegiment(1, UnitType.Shield, 160, new float2(60, 40), new float2(0, 1), 20);
                sim.Build();
                sim.OrderCharge(sim.Regiments[1], 0);
                for (int s = 0; s < 30 * 25; s++) sim.Step(1f / 30f);
                return sim.Regiments[0].Morale * 1000f + sim.Regiments[0].Alive;
            }
            Assert.AreEqual(Run(), Run());
        }
    }
}
