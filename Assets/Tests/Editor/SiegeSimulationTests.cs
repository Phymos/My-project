using System.Collections.Generic;
using HordeSimulator.ECS;
using NUnit.Framework;
using Unity.Collections;
using Unity.Core;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;
using UnityEngine;

namespace HordeSimulator.Tests
{
    /// <summary>
    /// Headless siege simulation in its own World (no rendering, no SubScene).
    /// Verifies the module chain end to end and prints a balance report to the log.
    /// </summary>
    public class SiegeSimulationTests
    {
        private World _world;
        private EntityManager Em => _world.EntityManager;
        private double _time;
        private const float Dt = 1f / 30f;

        [SetUp]
        public void SetUp()
        {
            _world = new World("SiegeTest");
            var systems = new List<System.Type>
            {
                typeof(GameBootstrapSystem),
                typeof(HordeSimulationGroup),
                typeof(GameFlowSystem),
                typeof(MapBuildSystem),
                typeof(CastleBuildSystem),
                typeof(FlowFieldSystem),
                typeof(UnitSpawnSystem),
                typeof(SwarmAbilitySystem),
                typeof(UnitMovementSystem),
                typeof(WallDamageSystem),
                typeof(TowerSystem),
                typeof(CommanderSystem),
                typeof(DefenderSystem),
                typeof(UnitDamageSystem),
                typeof(CorpseRampSystem),
                typeof(CivilianSpawnSystem),
                typeof(CivilianSystem),
                typeof(EndSimulationEntityCommandBufferSystem),
            };
            DefaultWorldInitialization.AddSystemsToRootLevelSystemGroups(_world, systems);
            _time = 0;
        }

        [TearDown]
        public void TearDown()
        {
            if (_world != null && _world.IsCreated) _world.Dispose();
        }

        private void CreateSceneSingletons(int unitCount)
        {
            var grid = Em.CreateEntity(typeof(GridSettingsComponent));
            Em.SetComponentData(grid, new GridSettingsComponent
            {
                GridWidth = 100, GridHeight = 100, CellSize = 1f, GridOrigin = float3.zero, TargetCell = new int2(50, 74)
            });

            var ff = Em.CreateEntity(typeof(FlowFieldTagComponent), typeof(FlowFieldDirtyTag));
            Em.AddBuffer<FlowFieldCellComponent>(ff);

            var prefab = Em.CreateEntity(typeof(Prefab), typeof(LocalTransform), typeof(UnitComponent),
                typeof(UnitHealth), typeof(UnitModifiers), typeof(UnitState));
            Em.SetComponentData(prefab, LocalTransform.Identity);

            var spawn = Em.CreateEntity(typeof(SpawnSettingsComponent));
            Em.SetComponentData(spawn, new SpawnSettingsComponent
            {
                UnitCount = unitCount,
                SpawnAreaMin = new float3(20f, 0f, 2f),
                SpawnAreaMax = new float3(80f, 0f, 18f),
                UnitPrefab = prefab
            });

            // boot ends in MapSelect; load the empty battlefield (no MapData) like the old game
            Step(1);
            Send(GameCommandType.LoadMap);
        }

        private void Step(int frames = 1)
        {
            for (int i = 0; i < frames; i++)
            {
                _time += Dt;
                _world.SetTime(new TimeData(_time, Dt));
                _world.Update();
            }
            Em.CompleteAllTrackedJobs();
        }

        private GameState Game => Em.CreateEntityQuery(typeof(GameState)).GetSingleton<GameState>();
        private Entity GameEntity => Em.CreateEntityQuery(typeof(GameState)).GetSingletonEntity();
        private Entity CastleEntity => Em.CreateEntityQuery(typeof(CastleState)).GetSingletonEntity();

        private void Send(GameCommandType type, int arg = 0, float2 pos = default)
        {
            Em.CompleteAllTrackedJobs();
            Em.GetBuffer<GameCommand>(GameEntity).Add(new GameCommand { Type = type, Arg = arg, Position = pos });
        }

        [Test]
        public void Boot_BuildsCastle_AndSpawnsHorde()
        {
            CreateSceneSingletons(2000);
            Step(5);

            var game = Game;
            Assert.AreEqual(GamePhase.Preparation, game.Phase);
            Assert.AreEqual(2000, game.UnitsSpawned);

            var segments = Em.GetBuffer<WallSegment>(CastleEntity);
            Assert.Greater(segments.Length, 20, "castle should have many segments");
            Assert.Greater(Em.GetBuffer<TowerElement>(CastleEntity).Length, 0);

            // flow field must lead somewhere from the spawn area
            var ff = Em.CreateEntityQuery(typeof(FlowFieldTagComponent)).GetSingletonEntity();
            var flow = Em.GetBuffer<FlowFieldCellComponent>(ff);
            Assert.AreEqual(100 * 100, flow.Length);
            var dir = flow[10 * 100 + 50].Direction;
            Assert.Greater(math.lengthsq(dir), 0.5f, "spawn area cell has a flow direction");
            Assert.Less(flow[10 * 100 + 50].Distance, float.MaxValue);
        }

        [Test]
        public void Preparation_ShopAndSpawnPoint_Work()
        {
            CreateSceneSingletons(500);
            Step(3);
            Assert.AreEqual(0, Game.SpawnChosen, "no spawn point chosen yet: default point is used");
            int points = Game.RaidPoints;
            var chosen = new float2(20.5f, 5.5f); // ~75 cells from the citadel center (50,74)
            Send(GameCommandType.BuyCharge, (int)AbilityType.FrenzyRush);
            Send(GameCommandType.SetSpawnPoint, 0, chosen);
            Step(2);

            var game = Game;
            Assert.AreEqual(points - AbilityCatalog.Cost(AbilityType.FrenzyRush), game.RaidPoints);
            Assert.AreEqual(1, game.SpawnChosen);
            Assert.AreEqual(chosen, game.SpawnPoint);
            Assert.AreEqual(500, game.UnitsAlive);
            Assert.Less(math.distance(MeanUnitPosition(), chosen), 15f, "horde gathers around the chosen point");

            // too close to the citadel: rejected, point unchanged, the log gets a message
            Em.GetBuffer<FxEvent>(GameEntity).Clear();
            Send(GameCommandType.SetSpawnPoint, 0, new float2(50.5f, 40.5f));
            Step(1);
            Assert.AreEqual(chosen, Game.SpawnPoint, "invalid point leaves the spawn point unchanged");
            Assert.Less(math.distance(MeanUnitPosition(), chosen), 15f, "horde did not move");
            var fx = Em.GetBuffer<FxEvent>(GameEntity);
            bool rejected = false;
            for (int i = 0; i < fx.Length; i++) rejected |= fx[i].Type == FxType.SpawnRejected;
            Assert.IsTrue(rejected, "rejection is reported to the log");

            Send(GameCommandType.SellCharge, (int)AbilityType.FrenzyRush);
            Step(1);
            Assert.AreEqual(points, Game.RaidPoints);
        }

        [Test]
        public void SpawnBrush_PaintsTwoAreas_RespectsBudgetAndRules()
        {
            CreateSceneSingletons(800);
            Step(3);
            int budget = GameFlowSystem.SpawnPaintBudget(Game, Em.CreateEntityQuery(typeof(GameConfig)).GetSingleton<GameConfig>());
            Assert.AreEqual(100, budget, "800 units / 8 per cell");

            // two separate strokes far from the citadel (50,74)
            Send(GameCommandType.PaintSpawn, 4, new float2(15.5f, 5.5f));
            Send(GameCommandType.PaintSpawn, 4, new float2(85.5f, 5.5f));
            Step(1);
            Assert.AreEqual(0, Game.SpawnPainted, "painting alone doesn't move the horde");
            Send(GameCommandType.ApplySpawnPaint);
            Step(2);

            var game = Game;
            var paint = Em.GetBuffer<SpawnPaintCell>(GameEntity);
            Assert.AreEqual(1, game.SpawnPainted);
            Assert.Greater(paint.Length, 60);
            Assert.LessOrEqual(paint.Length, budget);
            Assert.AreEqual(800, game.UnitsAlive);

            var painted = new HashSet<int>();
            for (int i = 0; i < paint.Length; i++) painted.Add(paint[i].Index);
            var q = Em.CreateEntityQuery(typeof(UnitComponent), typeof(LocalTransform));
            var ts = q.ToComponentDataArray<LocalTransform>(Allocator.Temp);
            int left = 0, right = 0;
            for (int i = 0; i < ts.Length; i++)
            {
                int x = (int)ts[i].Position.x, z = (int)ts[i].Position.z;
                Assert.IsTrue(painted.Contains(z * 100 + x), "every unit stands on a painted cell");
                if (x < 50) left++; else right++;
            }
            ts.Dispose();
            Assert.Greater(left, 200, "horde split: left area");
            Assert.Greater(right, 200, "horde split: right area");

            // budget: more strokes never exceed it
            Send(GameCommandType.PaintSpawn, 7, new float2(50.5f, 10.5f));
            Send(GameCommandType.PaintSpawn, 7, new float2(30.5f, 12.5f));
            Step(1);
            Assert.LessOrEqual(Em.GetBuffer<SpawnPaintCell>(GameEntity).Length, budget);

            // too close to the citadel: nothing added, rejection reported
            int before = Em.GetBuffer<SpawnPaintCell>(GameEntity).Length;
            Em.GetBuffer<FxEvent>(GameEntity).Clear();
            Send(GameCommandType.ResetSpawnPoint);
            Step(2);
            Assert.AreEqual(0, Em.GetBuffer<SpawnPaintCell>(GameEntity).Length, "Temizle clears the paint");
            Assert.AreEqual(0, Game.SpawnPainted);
            Send(GameCommandType.PaintSpawn, 2, new float2(50.5f, 60.5f));
            Step(1);
            Assert.AreEqual(0, Em.GetBuffer<SpawnPaintCell>(GameEntity).Length, "forbidden cells are never painted");
            var fx = Em.GetBuffer<FxEvent>(GameEntity);
            bool rejected = false;
            for (int i = 0; i < fx.Length; i++) rejected |= fx[i].Type == FxType.SpawnRejected;
            Assert.IsTrue(rejected);
            Assert.Greater(before, 0);
        }

        [Test]
        public void Spawn_ChosenPointUnusable_FallsBackHonestly()
        {
            CreateSceneSingletons(300);
            Step(3);
            var game = Game;
            Assert.AreEqual(0, game.SpawnChosen);
            float2 defaultPoint = game.SpawnPoint;
            Assert.Less(math.distance(MeanUnitPosition(), defaultPoint), 15f, "SpawnPoint reports where the default horde stands");

            // a chosen point that no longer yields any cell (outside the grid / flow field changed): forced respawn
            game.SpawnPoint = new float2(-5f, -5f);
            game.SpawnChosen = 1;
            game.RequestClearUnits = 1;
            game.RequestSpawn = 1;
            Em.SetComponentData(GameEntity, game);
            Step(1);

            game = Game;
            Assert.AreEqual(300, game.UnitsSpawned);
            Assert.AreEqual(0, game.SpawnChosen, "fallback to the default point clears SpawnChosen");
            Assert.AreEqual(defaultPoint, game.SpawnPoint, "SpawnPoint is the default point actually used");
            Assert.Less(math.distance(MeanUnitPosition(), defaultPoint), 15f);
        }

        [Test]
        public void Spawn_RuleChange_ResetSpawnPoint_RespawnsWhereRuleAllows()
        {
            CreateSceneSingletons(300);
            Step(3);
            var interior = new float2(20.5f, 20.5f); // free point: allowed (far from citadel), not on the edge
            Send(GameCommandType.SetSpawnPoint, 0, interior);
            Step(2);
            Assert.AreEqual(1, Game.SpawnChosen);

            // what HordeBridge.SetSpawnRule does in Preparation: write the rule, then ResetSpawnPoint
            var q = Em.CreateEntityQuery(typeof(GameConfig));
            var cfg = q.GetSingleton<GameConfig>();
            cfg.SpawnRule = SpawnRule.Edge;
            q.SetSingleton(cfg);
            Send(GameCommandType.ResetSpawnPoint);
            Step(2);

            var game = Game;
            Assert.AreEqual(0, game.SpawnChosen, "rule change drops the chosen point");
            Assert.AreEqual(300, game.UnitsAlive);
            var grid = Em.CreateEntityQuery(typeof(GridSettingsComponent)).GetSingleton<GridSettingsComponent>();
            var flow = Em.GetBuffer<FlowFieldCellComponent>(Em.CreateEntityQuery(typeof(FlowFieldTagComponent)).GetSingletonEntity());
            var cell = new int2((int)math.floor(game.SpawnPoint.x), (int)math.floor(game.SpawnPoint.y));
            Assert.IsTrue(SpawnRules.IsAllowed(cell, grid.GridWidth, grid.GridHeight, grid.TargetCell, cfg, flow.AsNativeArray(), grid.ProtectHalf, grid.SecondProtect),
                "the horde stands on a point the edge rule allows");
            Assert.Less(math.distance(MeanUnitPosition(), game.SpawnPoint), 15f);
        }

        private float2 MeanUnitPosition()
        {
            var query = Em.CreateEntityQuery(typeof(UnitComponent), typeof(LocalTransform));
            var transforms = query.ToComponentDataArray<LocalTransform>(Allocator.Temp);
            float2 sum = float2.zero;
            for (int i = 0; i < transforms.Length; i++) sum += transforms[i].Position.xz;
            float2 mean = transforms.Length > 0 ? sum / transforms.Length : new float2(-1000f);
            transforms.Dispose();
            return mean;
        }

        [Test]
        public void Siege_DamagesWalls_KillsUnits_CommanderActs()
        {
            CreateSceneSingletons(6000);
            Step(3);
            Send(GameCommandType.BuyCharge, (int)AbilityType.AcidSpit);
            Send(GameCommandType.BuyCharge, (int)AbilityType.FrenzyRush);
            Step(1);
            Send(GameCommandType.StartBattle);
            Step(1);
            Assert.AreEqual(GamePhase.Battle, Game.Phase);

            bool usedAcid = false;
            float maxSeconds = 240f;
            int frames = 0;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            while (Game.Phase == GamePhase.Battle && frames * Dt < maxSeconds)
            {
                Step(30);
                frames += 30;

                // use acid on the hottest segment once the horde reached the walls
                if (!usedAcid && frames * Dt > 25f)
                {
                    var castle = Em.GetComponentData<CastleState>(CastleEntity);
                    if (castle.HottestSegment >= 0)
                    {
                        var seg = Em.GetBuffer<WallSegment>(CastleEntity)[castle.HottestSegment];
                        Send(GameCommandType.UseAbility, (int)AbilityType.AcidSpit, seg.Center);
                        usedAcid = true;
                    }
                }
            }
            watch.Stop();

            var game = Game;
            var segments = Em.GetBuffer<WallSegment>(CastleEntity);
            var charges = Em.GetBuffer<DefenseCharge>(CastleEntity);
            float damage = 0f;
            int destroyed = 0;
            for (int i = 0; i < segments.Length; i++)
            {
                damage += segments[i].MaxHealth - segments[i].Health;
                if (segments[i].Destroyed == 1) destroyed++;
            }
            int aiUsed = 0;
            var aiLog = new System.Text.StringBuilder();
            for (int i = 0; i < charges.Length; i++)
            {
                aiUsed += charges[i].Used;
                aiLog.Append($"{charges[i].Type}:{charges[i].Used}/{charges[i].Used + charges[i].Charges} ");
            }

            int corpses = 0;
            var data = Em.CreateEntityQuery(typeof(BattlefieldData)).GetSingleton<BattlefieldData>();
            for (int i = 0; i < data.Corpses.Length; i++) corpses += data.Corpses[i];

            Debug.Log($"[SiegeReport] phase={game.Phase} t={game.BattleTime:0.0}s alive={game.UnitsAlive}/{game.UnitsSpawned} " +
                      $"wallDamage={damage:0} destroyed={destroyed}/{segments.Length} corpses={corpses} ai=[{aiLog}] " +
                      $"usedAcid={usedAcid} simWall={watch.ElapsedMilliseconds}ms for {frames} frames");

            Assert.Greater(damage, 0f, "horde should damage walls");
            Assert.Less(game.UnitsAlive, game.UnitsSpawned, "towers should kill units");
            Assert.Greater(corpses, 0, "dead units leave corpses");
            Assert.Greater(aiUsed, 0, "commander should use at least one charge");
        }

        /// <summary>No abilities, just the horde vs the castle. Prints a balance line; only sanity asserts.</summary>
        [TestCase(10000, 1)]
        [TestCase(10000, 3)]
        [TestCase(14000, 5)]
        public void BalanceReport(int units, int wave)
        {
            CreateSceneSingletons(units);
            Step(2);
            Em.CompleteAllTrackedJobs();
            var ge = GameEntity;
            var gs = Em.GetComponentData<GameState>(ge);
            gs.Wave = wave;
            gs.RequestCastleBuild = 1;
            gs.RequestSpawn = 1;
            Em.SetComponentData(ge, gs);
            Step(3);
            Send(GameCommandType.StartBattle);
            Step(1);

            float firstBreach = -1f;
            int frames = 0;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            while (Game.Phase == GamePhase.Battle && frames < 30 * 300)
            {
                Step(15);
                frames += 15;
                if (firstBreach < 0f && Em.GetComponentData<CastleState>(CastleEntity).SegmentsDestroyed > 0)
                    firstBreach = Game.BattleTime;
            }
            watch.Stop();

            var game = Game;
            var castle = Em.GetComponentData<CastleState>(CastleEntity);
            var charges = Em.GetBuffer<DefenseCharge>(CastleEntity);
            var ai = new System.Text.StringBuilder();
            for (int i = 0; i < charges.Length; i++) ai.Append($"{charges[i].Type}:{charges[i].Used}/{charges[i].Used + charges[i].Charges} ");
            var segs = Em.GetBuffer<WallSegment>(CastleEntity);
            float citadel = segs[castle.CitadelSegment].HealthFraction;

            Debug.Log($"[BalanceReport] units={units} wave={wave} result={game.Phase} t={game.BattleTime:0.0}s " +
                      $"alive={game.UnitsAlive}/{game.UnitsSpawned} firstBreach={firstBreach:0.0}s destroyed={castle.SegmentsDestroyed}/{segs.Length} " +
                      $"citadelHp={citadel:P0} towers={Em.GetBuffer<TowerElement>(CastleEntity).Length} ai=[{ai}] " +
                      $"sim={watch.ElapsedMilliseconds}ms/{frames}f ({watch.ElapsedMilliseconds / (float)math.max(1, frames):0.00}ms/f)");

            Assert.AreNotEqual(GamePhase.Battle, game.Phase, "battle should end within the time limit");
        }

        [Test]
        public void Diagnostic_WallContact()
        {
            CreateSceneSingletons(10000);
            Step(3);
            Send(GameCommandType.StartBattle);
            Step(1);
            var sb = new System.Text.StringBuilder();
            for (int sec = 5; sec <= 40; sec += 5)
            {
                Step(150);
                var q = Em.CreateEntityQuery(typeof(UnitState), typeof(LocalTransform));
                var states = q.ToComponentDataArray<UnitState>(Allocator.Temp);
                var xf = q.ToComponentDataArray<LocalTransform>(Allocator.Temp);
                int attacking = 0, nearFront = 0;
                float zSum = 0;
                for (int i = 0; i < states.Length; i++)
                {
                    if (states[i].AttackCell >= 0) attacking++;
                    zSum += xf[i].Position.z;
                    if (xf[i].Position.z > 44f && xf[i].Position.z < 50f) nearFront++;
                }
                var segs = Em.GetBuffer<WallSegment>(CastleEntity);
                int segAtt = 0; float dmg = 0;
                for (int s = 0; s < segs.Length; s++) { segAtt += segs[s].AttackersNow; dmg += segs[s].MaxHealth - segs[s].Health; }
                var data = Em.CreateEntityQuery(typeof(BattlefieldData)).GetSingleton<BattlefieldData>();
                int maxDensity = 0, rawAtt = 0, maxIdx = 0;
                for (int i = 0; i < data.Density.Length; i++) { if (data.Density[i] > maxDensity) { maxDensity = data.Density[i]; maxIdx = i; } rawAtt += data.Attackers[i]; }
                {
                    var ffe = Em.CreateEntityQuery(typeof(FlowFieldTagComponent)).GetSingletonEntity();
                    var fl = Em.GetBuffer<FlowFieldCellComponent>(ffe);
                    int mx = maxIdx % 100, mz = maxIdx / 100;
                    sb.Append($"   peak=({mx},{mz}) ");
                    for (int dz = 1; dz >= -1; dz--)
                    {
                        sb.Append(" | ");
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int ci = (mz + dz) * 100 + mx + dx;
                            sb.Append($"[{(fl[ci].IsWalkable == 1 ? "." : "#")} d{data.Density[ci]} a{data.Attackers[ci]} {fl[ci].Direction.x:0.0},{fl[ci].Direction.y:0.0}] ");
                        }
                    }
                    int cnt = 0; float sx = 0, sz = 0;
                    for (int i = 0; i < xf.Length; i++) { var g = (int2)math.floor(xf[i].Position.xz); if (g.x == mx && g.y == mz) { cnt++; sx += xf[i].Position.x - mx; sz += xf[i].Position.z - mz; } }
                    sb.AppendLine($" sub=({sx / math.max(1, cnt):0.00},{sz / math.max(1, cnt):0.00})");
                }
                sb.AppendLine($"t={sec}s units={states.Length} attacking={attacking} rawAtt={rawAtt} segAttackers={segAtt} nearFront={nearFront} avgZ={zSum / math.max(1, states.Length):0.0} maxDensity={maxDensity} wallDmg={dmg:0}");
                states.Dispose(); xf.Dispose();
            }
            // flow sample along z at x=36
            var ff = Em.CreateEntityQuery(typeof(FlowFieldTagComponent)).GetSingletonEntity();
            var flow = Em.GetBuffer<FlowFieldCellComponent>(ff);
            for (int z = 40; z <= 54; z++)
            {
                var c = flow[z * 100 + 36];
                sb.AppendLine($"  cell(36,{z}) walk={c.IsWalkable} cost={c.WallCost:0} dist={c.Distance:0.0} dir={c.Direction}");
            }
            Debug.Log("[Diag]\n" + sb);
        }

        [Test]
        public void Victory_AdvancesWave_AndCastleGrowsStronger()
        {
            CreateSceneSingletons(200);
            Step(3);
            float wave1Hp = Em.GetBuffer<WallSegment>(CastleEntity)[0].MaxHealth;
            int wave1Towers = Em.GetBuffer<TowerElement>(CastleEntity).Length;

            Send(GameCommandType.StartBattle);
            Step(1);

            // destroy the citadel directly
            var castle = Em.GetComponentData<CastleState>(CastleEntity);
            var segs = Em.GetBuffer<WallSegment>(CastleEntity);
            var c = segs[castle.CitadelSegment];
            c.Health = 0.001f;
            c.AcidDps = 1000f;
            c.AcidTime = 1f;
            segs[castle.CitadelSegment] = c;
            Step(3);
            Assert.AreEqual(GamePhase.Victory, Game.Phase);

            Send(GameCommandType.Continue);
            Step(3);
            var game = Game;
            Assert.AreEqual(GamePhase.Preparation, game.Phase);
            Assert.AreEqual(2, game.Wave);
            Assert.Greater(Em.GetBuffer<WallSegment>(CastleEntity)[0].MaxHealth, wave1Hp);
            Assert.Greater(Em.GetBuffer<TowerElement>(CastleEntity).Length, wave1Towers);
        }

        [Test]
        public void Defeat_StartsNewRun()
        {
            CreateSceneSingletons(100);
            Step(3);
            Send(GameCommandType.StartBattle);
            Step(1);
            Send(GameCommandType.Surrender);
            Step(1);
            Assert.AreEqual(GamePhase.Defeat, Game.Phase);
            Send(GameCommandType.Continue);
            Step(2);
            var game = Game;
            Assert.AreEqual(GamePhase.Preparation, game.Phase);
            Assert.AreEqual(1, game.Wave);
            Assert.AreEqual(2, game.Run);
        }
    }
}
