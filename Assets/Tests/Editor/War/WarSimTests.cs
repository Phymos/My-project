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

        /// <summary>A wall across the field at z = 50 with a 4-cell gate in the middle (x 48..51).</summary>
        private static WarSim WalledField(out WarSim.Structure gate, out WarSim.Structure wall)
        {
            int w = 100;
            var walk = Open(w, w);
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

        [Test]
        public void Gate_HoldsUntilBroken_ThenTheWayIsOpen()
        {
            using var sim = WalledField(out var gate, out _);
            sim.AddRegiment(1, UnitType.Shield, 80, new float2(50, 30), new float2(0, 1), 12); // attackers south of the wall
            sim.AddRegiment(0, UnitType.Spear, 60, new float2(50, 75), new float2(0, -1), 12);  // defenders north
            sim.Build();
            sim.AiTeam[1] = true;
            Assert.IsFalse(sim.Walkable(49, 50), "a closed gate blocks");
            float broke = -1f;
            for (int s = 0; s < 30 * 400 && broke < 0f; s++)
            {
                sim.Step(1f / 30f);
                if (gate.Broken) broke = sim.Time;
            }
            Assert.Greater(broke, 30f, "swords take a while on an oak gate");
            Assert.IsTrue(sim.Walkable(49, 50), "the broken gate is open ground");
            for (int s = 0; s < 30 * 60; s++) sim.Step(1f / 30f);
            Assert.Greater(sim.Losses[0], 0, "the attackers came through and fought the defenders");
        }

        [Test]
        public void Garrison_ClimbsTheWall_AndShootsFurther()
        {
            using var sim = WalledField(out var gate, out var wall);
            sim.AddRegiment(0, UnitType.Archer, 40, new float2(30, 60), new float2(0, -1), 10);
            sim.AddRegiment(1, UnitType.Spear, 60, new float2(30, 25), new float2(0, 1), 12);
            sim.Build();
            var archers = sim.Regiments[0];
            Assert.IsTrue(sim.OrderGarrison(archers, wall));
            Assert.Greater(sim.Stairs.Count, 0, "flights up the wall");
            int Up()
            {
                int n = 0;
                for (int i = 0; i < sim.Count; i++) if (sim.OnWall[i] == 1) n++;
                return n;
            }
            for (int s = 0; s < 30 * 40 && !archers.Climbed; s++) sim.Step(1f / 30f);
            Assert.IsTrue(archers.Climbed, "at the foot of the stairs, going up");
            Assert.Less(Up(), 5, "up the stairs one after another, not all at once");
            for (int s = 0; s < 30 * 40 && Up() < 40; s++) sim.Step(1f / 30f);
            Assert.AreEqual(40, Up());
            for (int s = 0; s < 30 * 5; s++) sim.Step(1f / 30f); // walked along to their places
            // 25+ cells away: out of reach from the ground (24), in reach from the wall walk (32)
            float hpBefore = 0f, hpAfter = 0f;
            foreach (int i in sim.Regiments[1].Members) hpBefore += sim.Hp[i];
            for (int s = 0; s < 30 * 20; s++) sim.Step(1f / 30f);
            foreach (int i in sim.Regiments[1].Members) hpAfter += math.max(0f, sim.Hp[i]);
            Assert.Less(hpAfter, hpBefore - 100f, "arrows from the wall reach the enemy");
            Assert.AreEqual(0, sim.Losses[0], "nobody on the ground can reach them");
            // a new order brings them down
            sim.OrderMove(archers, new float2(30, 70), new float2(0, -1));
            Assert.Greater(Up(), 30, "down the stairs too, not all at once");
            for (int s = 0; s < 30 * 40 && Up() > 0; s++) sim.Step(1f / 30f);
            Assert.AreEqual(0, Up(), "all down");
            for (int s = 0; s < 30 * 40; s++) sim.Step(1f / 30f);
            Assert.Less(math.distance(archers.Centroid, new float2(30, 70)), 5f, "and on to where they were sent");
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

        /// <summary>Soldiers that step against the march direction in one tick (the worst tick of the march).</summary>
        private static int WorstBackStep(WarSim sim, Regiment r, float2 target, float2 facing, out float avgPath, out float moved)
        {
            var travel = math.normalize(target - r.Centroid);
            var c0 = r.Centroid;
            sim.OrderMove(r, target, facing);
            var prev = new float2[sim.Count];
            for (int i = 0; i < sim.Count; i++) prev[i] = sim.Pos[i];
            int worst = 0;
            float path = 0f;
            float holdAt = -1f;
            for (int s = 0; s < 30 * 80; s++)
            {
                sim.Step(1f / 30f);
                int back = 0;
                for (int i = 0; i < sim.Count; i++)
                {
                    var d = sim.Pos[i] - prev[i];
                    path += math.length(d);
                    if (math.dot(d, travel) < -0.01f) back++;
                    prev[i] = sim.Pos[i];
                }
                worst = math.max(worst, back);
                if (holdAt < 0f && r.Order == RegimentOrder.Hold) holdAt = sim.Time;
                if (holdAt > 0f && sim.Time > holdAt + 4f) break;
            }
            avgPath = path / sim.Count;
            moved = math.distance(c0, r.Centroid);
            return worst;
        }

        [Test]
        public void March_AheadAtAnAngle_NobodyStepsBackFirst()
        {
            using var sim = new WarSim(Open(160, 160), 160, 160);
            sim.AddRegiment(0, UnitType.Shield, 160, new float2(60, 80), new float2(1, 0), 24);
            sim.Build();
            for (int s = 0; s < 60; s++) sim.Step(1f / 30f);
            var r = sim.Regiments[0];
            var target = new float2(90, 100); // ~35 degrees off the current front
            int worst = WorstBackStep(sim, r, target, math.normalize(target - r.Centroid), out _, out _);
            Assert.LessOrEqual(worst, 5, "the line walks obliquely and wheels at marching pace, nobody backs off");
            Assert.AreEqual(RegimentOrder.Hold, r.Order);
        }

        [Test]
        public void Arrive_FacingBack_TurnsAboutWithoutSwirling()
        {
            using var sim = new WarSim(Open(160, 160), 160, 160);
            sim.AddRegiment(0, UnitType.Shield, 160, new float2(60, 80), new float2(1, 0), 24);
            sim.Build();
            for (int s = 0; s < 60; s++) sim.Step(1f / 30f);
            var r = sim.Regiments[0];
            WorstBackStep(sim, r, new float2(100, 80), new float2(-1, 0), out float path, out float moved);
            Assert.AreEqual(RegimentOrder.Hold, r.Order);
            Assert.Greater(math.dot(r.Facing, new float2(-1, 0)), 0.99f);
            // each man walks about as far as the regiment moved: no swing round the front
            Assert.Less(path, moved + 4f);
        }

        [Test]
        public void Formation_FacingAcrossANarrowStreet_StretchesAlongIt_NoPile()
        {
            int w = 100;
            var walk = new bool[w * w];
            for (int z = 0; z < w; z++)
            for (int x = 0; x < w; x++)
                walk[z * w + x] = x >= 50 && x < 54; // a 4-cell (10 m) street running north
            using var sim = new WarSim(walk, w, w);
            sim.AddRegiment(0, UnitType.Shield, 160, new float2(52, 30), new float2(0, 1), 24);
            sim.Build();
            var r = sim.Regiments[0];
            sim.OrderMove(r, new float2(52, 70), new float2(1, 0)); // then face the house fronts across the street
            for (int s = 0; s < 30 * 120 && r.Order != RegimentOrder.Hold; s++) sim.Step(1f / 30f);
            for (int s = 0; s < 30 * 10; s++) sim.Step(1f / 30f);
            Assert.AreEqual(RegimentOrder.Hold, r.Order);
            Assert.Greater(r.FilesNow, 24, "a longer line instead of ranks that would stand inside the houses");
            int stacked = 0;
            for (int i = 0; i < sim.Count; i++)
            for (int j = i + 1; j < sim.Count; j++)
                if (math.distance(sim.Slot[i], sim.Slot[j]) < 0.2f) { stacked++; break; }
            Assert.AreEqual(0, stacked, "every man has a place of his own (no pile that swirls)");
            float err = 0f;
            for (int i = 0; i < sim.Count; i++) err += math.distance(sim.Pos[i], sim.Slot[i]);
            Assert.Less(err / sim.Count, 1.2f * UnitStats.For(UnitType.Spear).Spacing, "and stands in it (within a man's width of his place)");
        }

        [Test]
        public void Move_SeveralToOneSpot_TheyGoThere_AndSettle_NoSwirl()
        {
            int w = 100;
            var walk = new bool[w * w];
            for (int z = 0; z < w; z++)
            for (int x = 0; x < w; x++)
                walk[z * w + x] = x >= 46 && x < 56; // a 10-cell street
            using var sim = new WarSim(walk, w, w);
            sim.AddRegiment(0, UnitType.Shield, 160, new float2(51, 20), new float2(0, 1), 24);
            sim.AddRegiment(0, UnitType.Spear, 140, new float2(51, 35), new float2(0, 1), 24);
            sim.AddRegiment(0, UnitType.Cavalry, 60, new float2(51, 8), new float2(0, 1), 12);
            sim.Build();
            for (int s = 0; s < 60; s++) sim.Step(1f / 30f);
            foreach (var r in sim.Regiments) sim.OrderMove(r, new float2(51, 60), new float2(0, 1));
            foreach (var r in sim.Regiments) Assert.Less(math.distance(r.Destination, new float2(51, 60)), 0.6f, "every one is sent where it was told");
            for (int s = 0; s < 30 * 100; s++) sim.Step(1f / 30f);
            foreach (var r in sim.Regiments)
            {
                Assert.AreEqual(RegimentOrder.Hold, r.Order);
                float v = 0f;
                foreach (int i in r.Members) v += math.length(sim.Vel[i]);
                Assert.Less(v / r.Members.Length, 0.05f, $"{r.Type} stands still (nobody pushing round and round)");
            }
        }

        [Test]
        public void Move_SelectedLineStepsForward_EachGoesWhereItWasSent()
        {
            using var sim = new WarSim(Open(160, 160), 160, 160);
            for (int k = 0; k < 4; k++) sim.AddRegiment(0, UnitType.Spear, 150, new float2(50 + k * 12, 60), new float2(0, 1), 24);
            sim.Build();
            for (int s = 0; s < 60; s++) sim.Step(1f / 30f);
            foreach (var r in sim.Regiments) r.Selected = true;
            // a short step forward: each new spot overlaps where its neighbours stand now, but they are leaving too
            foreach (var r in sim.Regiments)
            {
                var want = r.Anchor + new float2(0, 3);
                sim.OrderMove(r, want, new float2(0, 1));
                Assert.Less(math.distance(want, r.Destination), 0.6f, "the order goes where the player clicked");
            }
        }

        [Test]
        public void Move_RoundACorner_FollowsTheStreetNotThroughTheHouses()
        {
            int w = 100;
            var walk = new bool[w * w];
            for (int z = 0; z < w; z++)
            for (int x = 0; x < w; x++)
                walk[z * w + x] = (z >= 20 && z < 26 && x >= 10 && x < 86) || (x >= 80 && x < 86 && z >= 20 && z < 90);
            using var sim = new WarSim(walk, w, w);
            sim.AddRegiment(0, UnitType.Spear, 100, new float2(20, 23), new float2(1, 0), 12);
            sim.Build();
            var r = sim.Regiments[0];
            sim.OrderMove(r, new float2(83, 80), new float2(0, 1));
            // the planned route: every leg on open ground
            var prev = r.Anchor;
            var legs = new System.Collections.Generic.List<float2> { r.Target };
            legs.AddRange(r.Waypoints);
            Assert.Greater(legs.Count, 1, "a bend at the corner");
            foreach (var p in legs)
            {
                float len = math.distance(prev, p);
                for (float t = 0f; t <= len; t += 0.2f) Assert.IsTrue(sim.Walkable(math.lerp(prev, p, t / math.max(len, 1e-3f))), "the route stays in the street");
                prev = p;
            }
            for (int s = 0; s < 30 * 200 && r.Order != RegimentOrder.Hold; s++) sim.Step(1f / 30f);
            Assert.AreEqual(RegimentOrder.Hold, r.Order);
            Assert.Less(math.distance(r.Anchor, new float2(83, 80)), 1f);
        }

        [Test]
        public void Ram_BreaksTheGate_ManyTimesFasterThanSwords()
        {
            using var sim = WalledField(out var gate, out _);
            sim.AddRegiment(1, UnitType.Ram, 12, new float2(50, 30), new float2(0, 1), 2);
            sim.Build();
            var ram = sim.Regiments[0];
            Assert.IsTrue(sim.OrderRam(ram, gate));
            float broke = -1f;
            for (int s = 0; s < 30 * 120 && broke < 0f; s++)
            {
                sim.Step(1f / 30f);
                if (gate.Broken) broke = sim.Time;
            }
            Assert.Greater(broke, 0f, "the ram broke the gate");
            // 20 cells of road at a ram's pace and ~15 s of blows; swords alone need minutes (see above)
            Assert.Less(broke, 60f);
            Assert.IsTrue(sim.Walkable(49, 50));
        }

        [Test]
        public void Catapult_KnocksABreachInTheWall_AndTheWayIsOpen()
        {
            using var sim = WalledField(out _, out var wall);
            sim.AddRegiment(1, UnitType.Catapult, 10, new float2(30, 5), new float2(0, 1), 5);
            sim.AddRegiment(1, UnitType.Spear, 60, new float2(70, 20), new float2(0, 1), 12);
            sim.Build();
            var cat = sim.Regiments[0];
            var spears = sim.Regiments[1];
            Assert.AreEqual(int.MaxValue, sim.PathSteps(spears, new float2(30.5f, 60.5f)), "the wall is closed");
            Assert.IsTrue(sim.OrderBombard(cat, new float2(30.5f, 50.5f)));
            float breach = -1f;
            for (int s = 0; s < 30 * 240 && breach < 0f; s++)
            {
                sim.Step(1f / 30f);
                if (sim.TakeBreaches().Count > 0) breach = sim.Time;
            }
            Assert.Greater(breach, 0f, "stones brought a stretch of wall down");
            for (int s = 0; s < 30; s++) sim.Step(1f / 30f);
            Assert.Less(sim.PathSteps(spears, new float2(30.5f, 60.5f)), int.MaxValue, "and the breach is a way in");
            Assert.AreEqual(RegimentOrder.Hold, cat.Order, "the catapult threw from where it stood (in range)");
        }

        [Test]
        public void Catapult_Stones_KillTheMenOnTheWall()
        {
            using var sim = WalledField(out _, out var wall);
            sim.AddRegiment(0, UnitType.Archer, 40, new float2(30, 60), new float2(0, -1), 10);
            sim.AddRegiment(1, UnitType.Catapult, 10, new float2(30, 0.5f), new float2(0, 1), 5);
            sim.Build();
            Assert.IsTrue(sim.OrderGarrison(sim.Regiments[0], wall));
            for (int s = 0; s < 30 * 40 && !sim.Regiments[0].Climbed; s++) sim.Step(1f / 30f);
            Assert.IsTrue(sim.Regiments[0].Climbed);
            Assert.IsTrue(sim.OrderBombardRegiment(sim.Regiments[1], 0));
            for (int s = 0; s < 30 * 90; s++) sim.Step(1f / 30f);
            // (the walls hold several stones since 2026-12-06: these are men struck, not men fallen with a breach)
            Assert.Greater(sim.Losses[0], 0, "merlons stop arrows, not stones");
        }

        [Test]
        public void SiegeTower_Docks_AndTheFootCrossTheWall()
        {
            using var sim = WalledField(out _, out var wall);
            sim.AddRegiment(1, UnitType.SiegeTower, 16, new float2(30, 20), new float2(0, 1), 4);
            sim.AddRegiment(1, UnitType.Spear, 60, new float2(70, 20), new float2(0, 1), 12);
            sim.Build();
            var tower = sim.Regiments[0];
            var spears = sim.Regiments[1];
            Assert.IsTrue(sim.OrderSiegeTower(tower, wall, new float2(30, 50)));
            for (int s = 0; s < 30 * 120 && !tower.Docked; s++) sim.Step(1f / 30f);
            Assert.IsTrue(tower.Docked, "rolled up to the wall and lowered the bridge");
            for (int s = 0; s < 10; s++) sim.Step(1f / 30f);
            Assert.Greater(sim.BridgeHeight(new float2(30.5f, 50.5f)), 2f, "the bridge runs over the wall top");
            // the spears march over it to the other side
            sim.OrderMove(spears, new float2(30.5f, 65.5f), new float2(0, 1));
            for (int s = 0; s < 30 * 150 && spears.Order != RegimentOrder.Hold; s++) sim.Step(1f / 30f);
            Assert.Greater(spears.Centroid.y, 55f, "over the wall");
        }

        [Test]
        public void Ai_UsesItsEngines_AndGetsIn()
        {
            using var sim = WalledField(out var gate, out var wall);
            sim.AddRegiment(0, UnitType.Archer, 40, new float2(30, 60), new float2(0, -1), 10);
            sim.AddRegiment(0, UnitType.Spear, 80, new float2(50, 75), new float2(0, -1), 12);
            sim.AddRegiment(1, UnitType.Catapult, 10, new float2(50, 2), new float2(0, 1), 5);
            sim.AddRegiment(1, UnitType.SiegeTower, 16, new float2(30, 20), new float2(0, 1), 4);
            sim.AddRegiment(1, UnitType.Shield, 120, new float2(65, 12), new float2(0, 1), 16);
            sim.Build();
            sim.AiTeam[1] = true;
            Assert.IsTrue(sim.OrderGarrison(sim.Regiments[0], wall));
            bool docked = false, breach = false;
            for (int s = 0; s < 30 * 300 && !(docked && sim.Losses[0] >= 30); s++)
            {
                sim.Step(1f / 30f);
                docked |= sim.Regiments[3].Docked;
                breach |= sim.TakeBreaches().Count > 0;
            }
            Assert.IsTrue(docked || breach || gate.Broken, "a way in: the tower docked, a breach or the gate");
            Assert.Greater(sim.Losses[0], 0, "the stones and then the foot got to the defenders");
        }

        [Test]
        public void Wall_TwoRegimentsLineItAroundTheSpot_NoOneOnTopOfAnother()
        {
            using var sim = WalledField(out _, out var wall);
            sim.AddRegiment(0, UnitType.Shield, 60, new float2(25, 65), new float2(0, -1), 12);
            sim.AddRegiment(0, UnitType.Archer, 40, new float2(35, 65), new float2(0, -1), 10);
            sim.Build();
            var spot = new float2(30.5f, 50.5f);
            Assert.IsTrue(sim.OrderGarrison(sim.Regiments[0], wall, spot));
            Assert.IsTrue(sim.OrderGarrison(sim.Regiments[1], wall, spot));
            for (int s = 0; s < 30 * 80; s++) sim.Step(1f / 30f); // a hundred men up one flight
            int up = 0;
            for (int i = 0; i < sim.Count; i++)
            {
                if (sim.OnWall[i] == 0) continue;
                up++;
                Assert.Less(math.abs(sim.Pos[i].x - spot.x), 25f, "around the spot clicked");
                for (int j = i + 1; j < sim.Count; j++)
                    if (sim.OnWall[j] == 1) Assert.Greater(math.distance(sim.Slot[i], sim.Slot[j]), 0.2f, "a place each");
            }
            Assert.AreEqual(100, up, "both regiments up, sharing one wall");
            Assert.Less(sim.Regiments[0].Facing.y, -0.9f, "facing out over the wall");
        }

        [Test]
        public void Wall_ALongRegiment_GoesUpSeveralStairsAtOnce()
        {
            using var sim = WalledField(out _, out var wall);
            sim.AddRegiment(0, UnitType.Archer, 150, new float2(30, 62), new float2(0, -1), 25);
            sim.Build();
            var r = sim.Regiments[0];
            Assert.IsTrue(sim.OrderGarrison(r, wall, new float2(30.5f, 50.5f)));
            for (int s = 0; s < 30 * 40 && !r.Climbed; s++) sim.Step(1f / 30f);
            Assert.IsTrue(r.Climbed);
            float start = sim.Time;
            int Up()
            {
                int n = 0;
                foreach (int i in r.Members) if (sim.OnWall[i] == 1) n++;
                return n;
            }
            for (int s = 0; s < 30 * 60 && Up() < 150; s++) sim.Step(1f / 30f);
            Assert.AreEqual(150, Up());
            // one flight: 150 x 0.35 s = 52 s; its stretch has three
            Assert.Less(sim.Time - start, 32f, "up several flights at once");
        }

        [Test]
        public void Wall_SentAlongIt_TheyWalkRoundTheTower()
        {
            // a wall running east into a corner tower, another running north out of it
            int w = 80;
            var walk = Open(w, w);
            var a = new System.Collections.Generic.List<int>();
            var t = new System.Collections.Generic.List<int>();
            var b = new System.Collections.Generic.List<int>();
            for (int x = 5; x < 40; x++) a.Add(40 * w + x);
            for (int z = 39; z <= 42; z++) for (int x = 40; x <= 43; x++) t.Add(z * w + x);
            for (int z = 43; z < 75; z++) b.Add(z * w + 41);
            foreach (var l in new[] { a, t, b }) foreach (int c in l) walk[c] = false;
            var sim = new WarSim(walk, w, w);
            var wallA = sim.AddStructure(HordeSimulator.Map.Fortification.Wall, a.ToArray(), 0, 2.8f);
            sim.AddStructure(HordeSimulator.Map.Fortification.Tower, t.ToArray(), 0, 4f);
            var wallB = sim.AddStructure(HordeSimulator.Map.Fortification.Wall, b.ToArray(), 0, 2.8f);
            sim.AddRegiment(0, UnitType.Spear, 30, new float2(20, 50), new float2(0, -1), 10);
            sim.Build();
            var r = sim.Regiments[0];
            Assert.IsTrue(sim.OrderGarrison(r, wallA, new float2(30.5f, 40.5f)));
            for (int s = 0; s < 30 * 60; s++) sim.Step(1f / 30f);
            int OnB()
            {
                int n = 0;
                foreach (int i in r.Members) if (sim.OnWall[i] == 1 && (int)math.floor(sim.Pos[i].x) == 41 && sim.Pos[i].y > 43f) n++;
                return n;
            }
            Assert.AreEqual(0, OnB());
            Assert.IsTrue(sim.OrderGarrison(r, wallB, new float2(41.5f, 60.5f)), "along the wall walk to the other wall");
            for (int s = 0; s < 30 * 40; s++) sim.Step(1f / 30f);
            Assert.AreEqual(30, OnB(), "round the tower, every man on the other wall");
        }

        [Test]
        public void Wall_MenHoldingTheBridge_SlowTheTowerDown()
        {
            int Through(bool defend)
            {
                using var sim = WalledField(out _, out var wall);
                sim.AddRegiment(0, UnitType.Shield, 60, new float2(25, 65), new float2(0, -1), 12);
                sim.AddRegiment(1, UnitType.SiegeTower, 16, new float2(30, 20), new float2(0, 1), 4);
                sim.AddRegiment(1, UnitType.Spear, 80, new float2(30, 12), new float2(0, 1), 12);
                sim.Build();
                if (defend) Assert.IsTrue(sim.OrderGarrison(sim.Regiments[0], wall, new float2(30.5f, 50.5f)));
                var tower = sim.Regiments[1];
                Assert.IsTrue(sim.OrderSiegeTower(tower, wall, new float2(30, 50)));
                for (int s = 0; s < 30 * 120 && !tower.Docked; s++) sim.Step(1f / 30f);
                Assert.IsTrue(tower.Docked);
                var att = sim.Regiments[2];
                sim.OrderMove(att, new float2(30.5f, 70.5f), new float2(0, 1));
                for (int s = 0; s < 30 * 45; s++) sim.Step(1f / 30f);
                int past = 0;
                foreach (int i in att.Members) if (sim.Alive[i] == 1 && sim.Pos[i].y > 51.5f) past++;
                if (defend) Assert.Greater(sim.Losses[1], 0, "the men on the wall fought the ones coming over");
                return past;
            }
            int open = Through(false), held = Through(true);
            Assert.Less(held, open / 2, $"held: {held} got over in 45 s, unheld: {open}");
        }

        [Test]
        public void Detachment_PickedMen_StayPartOfTheRegiment_AndRejoinIt()
        {
            using var sim = new WarSim(Open(120, 120), 120, 120);
            sim.AddRegiment(0, UnitType.Spear, 80, new float2(60, 60), new float2(0, 1), 16);
            sim.Build();
            var r = sim.Regiments[0];
            var some = new System.Collections.Generic.List<int>();
            for (int k = 0; k < 10; k++) some.Add(r.Members[k]);
            var det = sim.Detach(r, some, true);
            Assert.AreEqual(r.Id, det.Parent, "still belongs to its regiment");
            sim.OrderMove(det, new float2(30, 90), new float2(0, 1));
            for (int s = 0; s < 30 * 30; s++) sim.Step(1f / 30f);
            Assert.AreEqual(1, sim.Attached(r).Count);
            sim.Rejoin(r);
            Assert.AreEqual(80, r.Alive, "all back in it");
            Assert.AreEqual(0, det.Alive);
            sim.OrderMove(r, new float2(80, 60), new float2(0, 1));
            for (int s = 0; s < 30 * 90 && r.Order != RegimentOrder.Hold; s++) sim.Step(1f / 30f);
            Assert.Less(math.distance(r.Centroid, new float2(80, 60)), 6f, "and they all obey the regiment");
        }

        [Test]
        public void People_KillsAreCounted_VeteransEmerge_CommanderNamed()
        {
            using var sim = new WarSim(Open(160, 160), 160, 160);
            var f = new float2(1, 0);
            sim.AddRegiment(0, UnitType.Shield, 160, new float2(60, 80), f, 20);
            sim.AddRegiment(0, UnitType.Archer, 60, new float2(50, 80), f, 15);
            sim.AddRegiment(1, UnitType.Spear, 200, new float2(100, 80), -f, 20); // enough of a fight that some reach 5 kills
            sim.Build();
            sim.MoraleOn = false; // a fight to the end (with morale one side runs first and fewer men reach 5 kills)
            sim.AiTeam[1] = true;
            Assert.GreaterOrEqual(sim.Commander[0], 0);
            Assert.IsFalse(string.IsNullOrEmpty(Names.Of(sim.Commander[0], 0)));
            Assert.AreEqual(Names.Of(5, 0), Names.Of(5, 0), "the same man keeps his name");
            for (int s = 0; s < 30 * 90; s++) sim.Step(1f / 30f);
            int kills = 0, vets = 0;
            for (int i = 0; i < sim.Count; i++) { kills += sim.Kills[i]; if (sim.IsVeteran(i)) vets++; }
            // every death is somebody's kill (blades and arrows), except our own arrows falling on our own men
            int deaths = sim.Losses[0] + sim.Losses[1];
            Assert.LessOrEqual(kills, deaths);
            Assert.Greater(kills, deaths * 0.9f);
            Assert.Greater(vets, 0, "some men killed enough to be veterans");
        }

        [Test]
        public void Ram_Roof_KeepsMostArrowsOff()
        {
            using var sim = new WarSim(Open(100, 100), 100, 100);
            sim.AddRegiment(0, UnitType.Archer, 100, new float2(50, 70), new float2(0, -1), 20);
            sim.AddRegiment(1, UnitType.Ram, 12, new float2(50, 52), new float2(0, 1), 2);
            sim.AddRegiment(1, UnitType.Spear, 12, new float2(60, 52), new float2(0, 1), 4);
            sim.Build();
            var archers = sim.Regiments[0];
            archers.ShootTarget = 1;
            for (int s = 0; s < 30 * 20; s++) sim.Step(1f / 30f);
            int ramLeft = sim.Regiments[1].Alive;
            archers.ShootTarget = 2;
            for (int s = 0; s < 30 * 20; s++) sim.Step(1f / 30f);
            int spearLeft = sim.Regiments[2].Alive;
            Assert.Greater(ramLeft, spearLeft, "the same volleys kill more men in the open than under the roof");
            Assert.Greater(ramLeft, 6);
        }

        [Test]
        public void Ai_RamLeads_FootWaitOutOfBowShot_ThenStorm()
        {
            using var sim = WalledField(out var gate, out var wall);
            sim.AddRegiment(0, UnitType.Archer, 40, new float2(40, 60), new float2(0, -1), 10);
            sim.AddRegiment(0, UnitType.Spear, 60, new float2(50, 70), new float2(0, -1), 12);
            sim.AddRegiment(1, UnitType.Ram, 12, new float2(50, 25), new float2(0, 1), 2);
            sim.AddRegiment(1, UnitType.Shield, 100, new float2(30, 10), new float2(0, 1), 16);
            sim.AddRegiment(1, UnitType.Archer, 60, new float2(70, 10), new float2(0, 1), 12);
            sim.Build();
            sim.AiTeam[1] = true;
            Assert.IsTrue(sim.OrderGarrison(sim.Regiments[0], wall));
            var foot = sim.Regiments[3];
            var archers = sim.Regiments[4];
            float nearest = float.MaxValue, archersNearest = float.MaxValue;
            float broke = -1f;
            for (int s = 0; s < 30 * 180 && broke < 0f; s++)
            {
                sim.Step(1f / 30f);
                if (sim.Time > 20f) nearest = math.min(nearest, math.distance(foot.Centroid, gate.Center));
                if (sim.Time > 20f) archersNearest = math.min(archersNearest, math.distance(archers.Centroid, gate.Center));
                if (gate.Broken) broke = sim.Time;
            }
            Assert.Greater(broke, 0f, "the ram got through");
            Assert.Greater(nearest, 24f, "the foot waited out of bow shot while the ram worked");
            // 60 archers against 40 behind merlons is a losing duel: they wait too
            Assert.Greater(archersNearest, 24f, "the outmatched archers kept out of the wall's reach");
            for (int s = 0; s < 30 * 90; s++) sim.Step(1f / 30f);
            Assert.Greater(sim.Losses[0], 0, "and then the foot stormed in");
        }
    }
}
