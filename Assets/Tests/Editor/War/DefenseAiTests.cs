using HordeSimulator.War;
using NUnit.Framework;
using Unity.Mathematics;

namespace HordeSimulator.Tests
{
    /// <summary>M3: gates opened and shut on purpose, and the defending AI (headless WarSim).</summary>
    public class DefenseAiTests
    {
        private const float Dt = 1f / 30f;

        /// <summary>A wall across the field at z = 50 with a 4-cell gate in the middle (x 48..51); the town is z > 50.</summary>
        private static WarSim WalledField(out WarSim.Structure gate, out WarSim.Structure wall)
        {
            int w = 100;
            var walk = new bool[w * w];
            for (int i = 0; i < walk.Length; i++) walk[i] = true;
            var wallCells = new System.Collections.Generic.List<int>();
            var gateCells = new System.Collections.Generic.List<int>();
            for (int x = 0; x < w; x++)
            {
                int c = 50 * w + x;
                walk[c] = false;
                if (x >= 48 && x <= 51) gateCells.Add(c);
                else wallCells.Add(c);
            }
            var sim = new WarSim(walk, w, w);
            wall = sim.AddStructure(HordeSimulator.Map.Fortification.Wall, wallCells.ToArray(), 0, 2.8f);
            gate = sim.AddStructure(HordeSimulator.Map.Fortification.Gate, gateCells.ToArray(), 0, 3f);
            return sim;
        }

        private static void Run(WarSim sim, float seconds)
        {
            for (int s = 0; s < (int)(seconds / Dt); s++) sim.Step(Dt);
        }

        private static readonly float2 InGate = new float2(49.5f, 50.5f);

        [Test]
        public void Gate_OpensAndShuts_TakingSeconds()
        {
            using var sim = WalledField(out var gate, out _);
            sim.AddRegiment(0, UnitType.Shield, 10, new float2(50, 70), new float2(0, -1), 5);
            sim.AddRegiment(1, UnitType.Shield, 10, new float2(50, 10), new float2(0, 1), 5);
            sim.Build();
            Assert.IsFalse(sim.Walkable(InGate));
            Assert.IsTrue(sim.OrderGate(gate, true));
            float t = DefenseRules.GateOpenTime; // (10 s, 2026-12-06)
            Run(sim, t - 1f);
            Assert.IsFalse(sim.Walkable(InGate), "still swinging open");
            Run(sim, 1.5f);
            Assert.IsTrue(sim.Walkable(InGate), "open after GateOpenTime");
            sim.OrderGate(gate, false);
            Run(sim, t - 1f);
            Assert.IsTrue(sim.Walkable(InGate), "still coming down: open until it is fully shut");
            Run(sim, 1.5f);
            Assert.IsFalse(sim.Walkable(InGate), "shut");
        }

        [Test]
        public void Gate_DoesNotShutOnMenInTheGateway()
        {
            using var sim = WalledField(out var gate, out _);
            sim.AddRegiment(0, UnitType.Shield, 4, new float2(50, 56), new float2(0, -1), 4);
            sim.AddRegiment(1, UnitType.Shield, 10, new float2(50, 5), new float2(0, 1), 5);
            sim.Build();
            var men = sim.Regiments[0];
            sim.OrderGate(gate, true);
            Run(sim, 5f);
            sim.OrderMove(men, new float2(50f, 50.5f), new float2(0, -1), 4, true);
            Run(sim, 8f);
            sim.OrderGate(gate, false);
            Run(sim, 8f);
            Assert.IsTrue(sim.Walkable(InGate), "men stand in the gateway: it stays open");
            sim.OrderMove(men, new float2(50f, 62f), new float2(0, -1), 4);
            Run(sim, 10f);
            Assert.IsFalse(sim.Walkable(InGate), "they stepped back: it shuts");
        }

        private static DefensePlan Plan(WarSim.Structure gate) =>
            new DefensePlan { TownCenter = new float2(50, 85), MainGate = gate.Id, FollowThreat = true, Sorties = true };

        [Test]
        public void DefenseAi_ArchersManTheWalls_FootHoldTheGate()
        {
            using var sim = WalledField(out var gate, out _);
            sim.AddRegiment(0, UnitType.Archer, 30, new float2(30, 70), new float2(0, -1), 10);
            sim.AddRegiment(0, UnitType.Spear, 60, new float2(70, 75), new float2(0, -1), 12);
            sim.AddRegiment(0, UnitType.Shield, 50, new float2(30, 85), new float2(0, -1), 10);
            sim.AddRegiment(0, UnitType.Spear, 30, new float2(80, 90), new float2(0, -1), 10);
            sim.AddRegiment(1, UnitType.Shield, 60, new float2(50, 15), new float2(0, 1), 12);
            sim.Build();
            Regiment archers = sim.Regiments[0], spear = sim.Regiments[1], shield = sim.Regiments[2], reserve = sim.Regiments[3];
            sim.DefensePlans[0] = Plan(gate);
            sim.AiTeam[0] = true;
            Run(sim, 45f);
            int up = 0;
            foreach (int i in archers.Members) if (sim.Alive[i] == 1 && sim.OnWall[i] == 1) up++;
            Assert.Greater(up, 20, "the archers are up on the wall");
            // 60 enemies before the gate: the 60 spears are enough there; the others wait further back
            Assert.Less(math.distance(spear.Centroid, new float2(50, 56)), 10f, "a gate line behind the gate");
            Assert.Less(math.distance(shield.Centroid, new float2(50, 72)), 14f, "not needed at the gate now: waiting back");
            Assert.Less(math.distance(reserve.Centroid, new float2(50, 72)), 14f, "the reserve further back");
            Assert.AreEqual("kapı", sim.DefenseRoleOf(spear));
            Assert.AreEqual("hazırda", sim.DefenseRoleOf(shield));
            Assert.AreEqual("yedek", sim.DefenseRoleOf(reserve));
            Assert.AreEqual("sur", sim.DefenseRoleOf(archers));
        }

        [Test]
        public void DefenseAi_FightsTheEnemyInside()
        {
            using var sim = WalledField(out var gate, out _);
            sim.AddRegiment(0, UnitType.Spear, 60, new float2(50, 60), new float2(0, -1), 12);
            sim.AddRegiment(0, UnitType.Shield, 50, new float2(60, 60), new float2(0, -1), 10);
            sim.AddRegiment(0, UnitType.Spear, 60, new float2(50, 75), new float2(0, -1), 12);
            sim.AddRegiment(1, UnitType.Shield, 20, new float2(25, 80), new float2(0, -1), 5); // over the wall somehow
            sim.Build();
            var raiders = sim.Regiments[3];
            sim.DefensePlans[0] = Plan(gate);
            sim.AiTeam[0] = true;
            Run(sim, 60f);
            Assert.Less(raiders.Alive, 5, "the reserve went for them");
        }

        [Test]
        public void DefenseAi_SalliesAgainstAnUnguardedEngine_AndShutsTheGate()
        {
            using var sim = WalledField(out var gate, out _);
            sim.AddRegiment(0, UnitType.Spear, 60, new float2(50, 62), new float2(0, -1), 12);
            sim.AddRegiment(0, UnitType.Cavalry, 30, new float2(50, 78), new float2(0, -1), 10);
            sim.AddRegiment(1, UnitType.Catapult, 10, new float2(50, 25), new float2(0, 1), 5);
            sim.AddRegiment(1, UnitType.Shield, 40, new float2(95, 5), new float2(0, 1), 10); // far from it
            sim.Build();
            var catapult = sim.Regiments[2];
            sim.DefensePlans[0] = Plan(gate);
            sim.AiTeam[0] = true;
            bool opened = false;
            for (float t = 0f; t < 120f && catapult.Alive > 0; t += Dt)
            {
                sim.Step(Dt);
                opened |= gate.Open;
            }
            Assert.IsTrue(opened, "the gate was opened for the sortie");
            Assert.AreEqual(0, catapult.Alive, "the engine's crew was cut down");
            Run(sim, 60f);
            Assert.IsFalse(gate.Open, "back in, the gate shut");
            Assert.IsFalse(sim.Walkable(InGate));
        }
    
        private static bool[] TownSide()
        {
            var t = new bool[100 * 100];
            for (int c = 0; c < t.Length; c++) t[c] = c / 100 > 50;
            return t;
        }

        private static int UpOnTheWall(WarSim sim, Regiment r)
        {
            int up = 0;
            foreach (int i in r.Members) if (sim.Alive[i] == 1 && sim.OnWall[i] == 1) up++;
            return up;
        }

        [Test]
        public void Attackers_ClimbTheEnemyWall_OnlyFromInside()
        {
            using var sim = WalledField(out _, out var wall);
            sim.AddRegiment(1, UnitType.Shield, 20, new float2(30, 20), new float2(0, 1), 10);  // outside
            sim.AddRegiment(1, UnitType.Shield, 20, new float2(30, 70), new float2(0, -1), 10); // got in
            sim.AddRegiment(0, UnitType.Shield, 10, new float2(90, 90), new float2(0, -1), 5);
            sim.Build();
            sim.TownSide = TownSide();
            Assert.IsFalse(sim.OrderGarrison(sim.Regiments[0], wall, new float2(30.5f, 50.5f)), "no stairs on the country side");
            Assert.IsTrue(sim.OrderGarrison(sim.Regiments[1], wall, new float2(30.5f, 50.5f)), "up the stairs from the town side");
            Run(sim, 30f);
            Assert.Greater(UpOnTheWall(sim, sim.Regiments[1]), 15);
        }

        [Test]
        public void Foot_BoardTheSiegeTower_AndLineTheWall()
        {
            using var sim = WalledField(out _, out var wall);
            sim.AddRegiment(1, UnitType.SiegeTower, 16, new float2(30, 25), new float2(0, 1), 4);
            sim.AddRegiment(1, UnitType.Shield, 40, new float2(30, 12), new float2(0, 1), 10);
            sim.AddRegiment(0, UnitType.Shield, 10, new float2(90, 90), new float2(0, -1), 5);
            sim.Build();
            sim.TownSide = TownSide();
            var tower = sim.Regiments[0];
            var foot = sim.Regiments[1];
            Assert.IsTrue(sim.OrderSiegeTower(tower, wall, new float2(30.5f, 50.5f)));
            Assert.IsTrue(sim.OrderBoardTower(foot, tower));
            float t = 0f;
            while (!tower.Docked && t < 120f) { sim.Step(Dt); t += Dt; }
            Assert.IsTrue(tower.Docked, "the tower docked");
            Assert.AreEqual(0, UpOnTheWall(sim, foot), "nobody up before the bridge is down");
            Run(sim, 40f);
            Assert.Greater(UpOnTheWall(sim, foot), 25, "over the bridge onto the wall walk");
            // and down into the town by the stairs on its side
            sim.OrderMove(foot, new float2(30f, 75f), new float2(0, 1));
            Run(sim, 40f);
            int inside = 0;
            foreach (int i in foot.Members) if (sim.Alive[i] == 1 && sim.OnWall[i] == 0 && sim.Pos[i].y > 51f) inside++;
            Assert.Greater(inside, 30, "down off the wall inside the town");
        }

        [Test]
        public void DefenseAi_MeetsTheTowerOnTheWall_BeforeItsBridgeIsDown()
        {
            using var sim = WalledField(out var gate, out var wall);
            sim.AddRegiment(0, UnitType.Spear, 60, new float2(50, 62), new float2(0, -1), 12);
            sim.AddRegiment(0, UnitType.Shield, 50, new float2(60, 62), new float2(0, -1), 10);
            sim.AddRegiment(0, UnitType.Spear, 40, new float2(40, 75), new float2(0, -1), 10); // the reserve
            sim.AddRegiment(1, UnitType.SiegeTower, 16, new float2(25, 25), new float2(0, 1), 4);
            sim.Build();
            sim.TownSide = TownSide();
            var plan = Plan(gate);
            plan.Sorties = false; // (else the reserve rides out at the lone tower, which is fair too)
            sim.DefensePlans[0] = plan;
            sim.AiTeam[0] = true;
            var tower = sim.Regiments[3];
            Assert.IsTrue(sim.OrderSiegeTower(tower, wall, new float2(25.5f, 50.5f)));
            float t = 0f;
            while (!tower.Docked && t < 150f) { sim.Step(Dt); t += Dt; }
            Assert.IsTrue(tower.Docked);
            Run(sim, 15f); // nobody of the enemy has come over: only the tower's coming sent them up
            int up = 0;
            for (int r = 0; r < 3; r++) up += UpOnTheWall(sim, sim.Regiments[r]);
            Assert.Greater(up, 20, "a regiment holds the wall where the bridge landed");
            for (int r = 0; r < 3; r++)
                if (UpOnTheWall(sim, sim.Regiments[r]) > 0) Assert.AreEqual("kule", sim.DefenseRoleOf(sim.Regiments[r]));
        }

        [Test]
        public void DefenseAi_SendsEnoughToTheTower_AndKeepsTheGate()
        {
            using var sim = WalledField(out var gate, out var wall);
            for (int k = 0; k < 5; k++) sim.AddRegiment(0, UnitType.Spear, 40, new float2(25 + k * 12, 70), new float2(0, -1), 10);
            sim.AddRegiment(1, UnitType.Shield, 120, new float2(50, 20), new float2(0, 1), 16);   // the main body before the gate
            sim.AddRegiment(1, UnitType.SiegeTower, 16, new float2(18, 25), new float2(0, 1), 4);
            sim.AddRegiment(1, UnitType.Shield, 20, new float2(18, 15), new float2(0, 1), 10);    // a few to board it
            sim.Build();
            sim.TownSide = TownSide();
            var plan = Plan(gate);
            plan.Sorties = false;
            sim.DefensePlans[0] = plan;
            sim.AiTeam[0] = true;
            var tower = sim.Regiments[6];
            Assert.IsTrue(sim.OrderSiegeTower(tower, wall, new float2(18.5f, 50.5f)));
            Assert.IsTrue(sim.OrderBoardTower(sim.Regiments[7], tower));
            float t = 0f;
            while (!tower.Docked && t < 150f) { sim.Step(Dt); t += Dt; }
            Run(sim, 20f);
            int atGate = 0, atTower = 0;
            for (int i = 0; i < sim.Count; i++)
            {
                if (sim.Alive[i] == 0 || sim.Team[i] != 0) continue;
                if (math.distance(sim.Pos[i], gate.Center) < 25f) atGate++;
                else if (math.distance(sim.Pos[i], new float2(18.5f, 50.5f)) < 18f) atTower++;
            }
            Assert.Greater(atTower, 20, "men sent to meet the tower");
            Assert.Greater(atGate, 80, "the main gate is not forgotten");
            Assert.Greater(atGate, atTower, "the most where the most enemies are");
        }

        [Test]
        public void AttackAi_BoardsItsTower_AndTakesTheWall()
        {
            using var sim = WalledField(out var gate, out var wall);
            sim.AddRegiment(0, UnitType.Archer, 30, new float2(30, 65), new float2(0, -1), 10);
            sim.AddRegiment(1, UnitType.SiegeTower, 16, new float2(30, 25), new float2(0, 1), 4);
            sim.AddRegiment(1, UnitType.Shield, 40, new float2(30, 12), new float2(0, 1), 10);
            sim.AddRegiment(1, UnitType.Shield, 120, new float2(65, 12), new float2(0, 1), 16);
            sim.Build();
            sim.TownSide = TownSide();
            Assert.IsTrue(sim.OrderGarrison(sim.Regiments[0], wall, new float2(30.5f, 50.5f)));
            sim.AiTeam[1] = true;
            int maxUp = 0;
            for (float t = 0f; t < 240f && maxUp < 20; t += Dt)
            {
                sim.Step(Dt);
                maxUp = System.Math.Max(maxUp, UpOnTheWall(sim, sim.Regiments[2]));
            }
            Assert.Greater(maxUp, 19, "the smaller shield regiment went up the tower onto the wall");
        }

        [Test]
        public void Watch_StandsOnTheWall_FromTheStart_TheAiLeavesIt_AndItFights()
        {
            using var sim = WalledField(out var gate, out var wall);
            var places = new System.Collections.Generic.List<(int, int)>();
            for (int k = 0; k < wall.Slots.Length; k += 4) places.Add((wall.Id, k));
            sim.AddWatch(0, UnitType.Spear, places, new float2(30, 55), new float2(0, -1));
            sim.AddRegiment(0, UnitType.Spear, 60, new float2(50, 70), new float2(0, -1), 12);
            sim.AddRegiment(1, UnitType.Shield, 30, new float2(20, 70), new float2(0, -1), 10); // got in: it goes up the wall
            sim.Build();
            sim.TownSide = TownSide();
            var watch = sim.Regiments[0];
            Assert.IsTrue(watch.Watch);
            Assert.AreEqual(places.Count, UpOnTheWall(sim, watch), "every watchman up on the wall at once");
            sim.DefensePlans[0] = Plan(gate);
            sim.AiTeam[0] = true;
            Run(sim, 20f);
            Assert.IsNull(sim.DefenseRoleOf(watch), "the AI gives it no role");
            Assert.IsTrue(watch.Climbed && watch.GarrisonOn >= 0, "still up there");
            // an enemy on the wall walk among them: the watch fights it
            var enemy = sim.Regiments[2];
            Assert.IsTrue(sim.OrderGarrison(enemy, wall, new float2(20.5f, 50.5f)));
            Run(sim, 40f);
            Assert.Less(enemy.Alive, 30, "the watch (and those below) fought the men who came up");
        }

        [Test]
        public void DefenseAi_StaysInside_WhenTheGateStandsOpen()
        {
            using var sim = WalledField(out var gate, out _);
            sim.AddRegiment(0, UnitType.Spear, 60, new float2(50, 62), new float2(0, -1), 12);
            sim.AddRegiment(0, UnitType.Shield, 50, new float2(30, 70), new float2(0, -1), 10);
            sim.AddRegiment(0, UnitType.Spear, 40, new float2(70, 80), new float2(0, -1), 10);
            sim.AddRegiment(1, UnitType.Shield, 40, new float2(50, 30), new float2(0, 1), 10); // waiting before the gate
            sim.Build();
            sim.TownSide = TownSide();
            var plan = Plan(gate);
            plan.Sorties = false;
            sim.DefensePlans[0] = plan;
            sim.AiTeam[0] = true;
            sim.OrderGate(gate, true);
            Run(sim, 40f);
            int outside = 0;
            for (int i = 0; i < sim.Count; i++) if (sim.Alive[i] == 1 && sim.Team[i] == 0 && sim.Pos[i].y < 49f) outside++;
            Assert.AreEqual(0, outside, "nobody went out after the enemy");
        }
    }
}
