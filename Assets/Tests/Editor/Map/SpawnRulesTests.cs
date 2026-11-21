using System.Collections.Generic;
using HordeSimulator.ECS;
using NUnit.Framework;
using Unity.Collections;
using Unity.Core;
using Unity.Entities;
using Unity.Mathematics;

namespace HordeSimulator.Tests
{
    /// <summary>
    /// Spawn point rules (free point / map edge), the default point and the BFS that spreads
    /// the horde over the streets around the chosen point.
    /// </summary>
    public class SpawnRulesTests
    {
        private static GameConfig Config(SpawnRule rule)
        {
            var c = GameConfig.Default;
            c.SpawnRule = rule;
            c.SpawnMinDistance = 60;
            c.SpawnEdgeDepth = 3;
            return c;
        }

        /// <summary>Everything walkable and reachable (finite distance).</summary>
        private static NativeArray<FlowFieldCellComponent> OpenFlow(int width, int height)
        {
            var flow = new NativeArray<FlowFieldCellComponent>(width * height, Allocator.Temp);
            for (int i = 0; i < flow.Length; i++)
                flow[i] = new FlowFieldCellComponent { IsWalkable = 1, Distance = 1f };
            return flow;
        }

        /// <summary>
        /// Runs the real <see cref="FlowFieldSystem"/> on a grid whose blocked cells are impassable
        /// (buildings) and returns a copy of the resulting field.
        /// </summary>
        private static NativeArray<FlowFieldCellComponent> SolvedFlow(int width, int height, int2 target,
            System.Func<int2, bool> blocked)
        {
            using var world = new World("SpawnRulesFlow");
            DefaultWorldInitialization.AddSystemsToRootLevelSystemGroups(world,
                new List<System.Type> { typeof(HordeSimulationGroup), typeof(FlowFieldSystem) });
            var em = world.EntityManager;

            var grid = em.CreateEntity(typeof(GridSettingsComponent));
            em.SetComponentData(grid, new GridSettingsComponent
            {
                GridWidth = width, GridHeight = height, CellSize = 1f, GridOrigin = float3.zero, TargetCell = target
            });
            var ff = em.CreateEntity(typeof(FlowFieldTagComponent), typeof(FlowFieldDirtyTag));
            var buffer = em.AddBuffer<FlowFieldCellComponent>(ff);
            buffer.ResizeUninitialized(width * height);
            for (int z = 0; z < height; z++)
            for (int x = 0; x < width; x++)
            {
                bool b = blocked(new int2(x, z));
                buffer[z * width + x] = new FlowFieldCellComponent
                {
                    IsWalkable = (byte)(b ? 0 : 1), WallCost = 0f, Distance = float.MaxValue
                };
            }

            world.SetTime(new TimeData(0.1, 0.1f));
            world.Update();
            em.CompleteAllTrackedJobs();
            Assert.IsFalse(em.HasComponent<FlowFieldDirtyTag>(ff), "flow field should have run");

            var solved = em.GetBuffer<FlowFieldCellComponent>(ff);
            var copy = new NativeArray<FlowFieldCellComponent>(solved.Length, Allocator.Temp);
            for (int i = 0; i < solved.Length; i++) copy[i] = solved[i];
            return copy;
        }

        [Test]
        public void FreePoint_RejectsTooClose()
        {
            const int w = 200, h = 200;
            var citadel = new int2(100, 100);
            var flow = OpenFlow(w, h);
            var cfg = Config(SpawnRule.FreePoint);

            Assert.IsFalse(SpawnRules.IsAllowed(new int2(159, 100), w, h, citadel, cfg, flow), "59 cells is too close");
            Assert.IsTrue(SpawnRules.IsAllowed(new int2(161, 100), w, h, citadel, cfg, flow), "61 cells is allowed");
            Assert.IsFalse(SpawnRules.IsAllowed(new int2(-1, 100), w, h, citadel, cfg, flow), "out of bounds");
            Assert.IsFalse(SpawnRules.IsAllowed(new int2(200, 100), w, h, citadel, cfg, flow), "out of bounds");

            var c = flow[100 * w + 161];
            c.IsWalkable = 0;
            flow[100 * w + 161] = c;
            Assert.IsFalse(SpawnRules.IsAllowed(new int2(161, 100), w, h, citadel, cfg, flow), "not walkable");
            flow.Dispose();
        }

        [Test]
        public void District_KeepsMarginFromItsEdges()
        {
            const int w = 240, h = 240;
            var center = new int2(120, 120);
            var half = new int2(40, 40);
            var flow = OpenFlow(w, h);
            var cfg = Config(SpawnRule.FreePoint);
            cfg.SpawnDistrictMargin = 30;

            Assert.IsFalse(SpawnRules.IsAllowed(new int2(165, 165), w, h, center, cfg, flow, half),
                "63 cells from the center but only 5 from the district corner");
            Assert.IsFalse(SpawnRules.IsAllowed(new int2(181, 120), w, h, center, cfg, flow, half), "21 cells from the edge");
            Assert.IsTrue(SpawnRules.IsAllowed(new int2(191, 120), w, h, center, cfg, flow, half), "31 cells from the edge");
            Assert.IsTrue(SpawnRules.IsAllowed(new int2(165, 165), w, h, center, cfg, flow), "no district: center rule only");
            flow.Dispose();
        }

        [Test]
        public void Edge_RejectsInterior()
        {
            // width 172: cell x=161 is 61 cells from the citadel but 10 cells from the east edge
            const int w = 172, h = 200;
            var citadel = new int2(100, 100);
            var flow = OpenFlow(w, h);
            var edge = Config(SpawnRule.Edge);

            Assert.IsTrue(SpawnRules.IsAllowed(new int2(161, 100), w, h, citadel, Config(SpawnRule.FreePoint), flow));
            Assert.IsFalse(SpawnRules.IsAllowed(new int2(161, 100), w, h, citadel, edge, flow), "10 cells inside the edge");
            Assert.IsTrue(SpawnRules.IsAllowed(new int2(169, 100), w, h, citadel, edge, flow), "2 cells from the edge");
            Assert.IsTrue(SpawnRules.IsAllowed(new int2(100, 0), w, h, citadel, edge, flow), "south edge, 100 cells away");
            Assert.IsFalse(SpawnRules.IsAllowed(new int2(100, 3), w, h, citadel, edge, flow), "3 cells is outside the strip");
            flow.Dispose();
        }

        [Test]
        public void SpawnPoint_InUnreachableCourtyard_IsRejected()
        {
            const int w = 120, h = 120;
            var citadel = new int2(60, 100);
            // a closed block of buildings (ring x 10..20, z 10..20) with an empty courtyard inside
            var flow = SolvedFlow(w, h, citadel, p =>
                p.x >= 10 && p.x <= 20 && p.y >= 10 && p.y <= 20 &&
                (p.x == 10 || p.x == 20 || p.y == 10 || p.y == 20));
            var cfg = Config(SpawnRule.FreePoint);

            int courtyard = 15 * w + 15;
            Assert.AreEqual(1, flow[courtyard].IsWalkable);
            Assert.AreEqual(float.MaxValue, flow[courtyard].Distance, "courtyard is unreachable");
            Assert.IsFalse(SpawnRules.IsAllowed(new int2(15, 15), w, h, citadel, cfg, flow), "courtyard rejected");
            Assert.IsTrue(SpawnRules.IsAllowed(new int2(5, 15), w, h, citadel, cfg, flow), "street outside the block allowed");
            flow.Dispose();
        }

        [Test]
        public void Collect_StaysOnReachableCells()
        {
            const int w = 120, h = 120;
            var citadel = new int2(60, 100);
            // buildings in a grid pattern (4x4 blocks, 2-cell streets) plus a sealed courtyard
            System.Func<int2, bool> blocked = p =>
            {
                bool ring = p.x >= 10 && p.x <= 20 && p.y >= 10 && p.y <= 20 &&
                            (p.x == 10 || p.x == 20 || p.y == 10 || p.y == 20);
                bool block = p.x > 24 && p.x < 90 && p.y < 60 && (p.x % 6) < 4 && (p.y % 6) < 4;
                return ring || block;
            };
            var flow = SolvedFlow(w, h, citadel, blocked);

            var result = new NativeList<int>(Allocator.Temp);
            SpawnRules.CollectSpawnCells(new int2(22, 15), 300, w, h, flow, result);

            Assert.AreEqual(300, result.Length, "collects as many cells as requested");
            var seen = new HashSet<int>();
            for (int i = 0; i < result.Length; i++)
            {
                int idx = result[i];
                Assert.IsTrue(idx >= 0 && idx < w * h);
                Assert.IsTrue(seen.Add(idx), "no duplicates");
                Assert.AreEqual(1, flow[idx].IsWalkable, "walkable");
                Assert.Less(flow[idx].Distance, float.MaxValue, "reachable");
            }
            Assert.IsFalse(seen.Contains(15 * w + 15), "never inside the sealed courtyard");

            // an unreachable start collects nothing
            result.Clear();
            SpawnRules.CollectSpawnCells(new int2(15, 15), 10, w, h, flow, result);
            Assert.AreEqual(0, result.Length);

            result.Dispose();
            flow.Dispose();
        }

        [Test]
        public void Default_IsFarthestAllowed()
        {
            const int w = 100, h = 100;
            var citadel = new int2(60, 74);
            var flow = OpenFlow(w, h);
            var cfg = Config(SpawnRule.FreePoint);

            Assert.AreEqual(new int2(0, 0), SpawnRules.DefaultPoint(w, h, citadel, cfg, flow));

            var c = flow[0];
            c.IsWalkable = 0;
            flow[0] = c;
            Assert.AreEqual(new int2(1, 0), SpawnRules.DefaultPoint(w, h, citadel, cfg, flow), "blocked corner skipped");

            c = flow[1];
            c.Distance = float.MaxValue;
            flow[1] = c;
            Assert.AreEqual(new int2(0, 1), SpawnRules.DefaultPoint(w, h, citadel, cfg, flow), "unreachable cell skipped");

            Assert.AreEqual(new int2(0, 1), SpawnRules.DefaultPoint(w, h, citadel, Config(SpawnRule.Edge), flow));

            var far = Config(SpawnRule.FreePoint);
            far.SpawnMinDistance = 500;
            Assert.AreEqual(new int2(-1), SpawnRules.DefaultPoint(w, h, citadel, far, flow), "nothing allowed");
            flow.Dispose();
        }
    }
}
