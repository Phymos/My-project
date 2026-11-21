using System.Collections.Generic;
using System.Linq;
using HordeSimulator.ECS;
using HordeSimulator.Map;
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
    /// ECS siege on a real city (bundled Kadıköy) in its own World: map phase,
    /// per-wave growing window, castle moved onto the defense site, terrain in the flow field.
    /// </summary>
    public class CityMapEcsTests
    {
        private static CityMap _city;
        private static Vector2Int _site;

        private World _world;
        private EntityManager Em => _world.EntityManager;
        private double _time;
        private const float Dt = 1f / 30f;

        [OneTimeSetUp]
        public void LoadCity()
        {
            if (_city != null) return;
            var k = BundledMaps.List().First(e => e.Id == "kadikoy");
            _city = MapRasterizer.Rasterize(OsmParser.Parse(BundledMaps.LoadJson("kadikoy")), k.Lat, k.Lon);
            var r = MapSuitability.Check(_city, 160);
            Assert.IsTrue(r.Ok, r.ReasonTr);
            _site = r.Site;
        }

        [SetUp]
        public void SetUp()
        {
            _world = new World("CityMapTest");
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

        // ------------------------------------------------------------------ helpers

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
        private GridSettingsComponent Grid => Em.CreateEntityQuery(typeof(GridSettingsComponent)).GetSingleton<GridSettingsComponent>();
        private MapState Map => Em.CreateEntityQuery(typeof(MapState)).GetSingleton<MapState>();
        private BattlefieldData Battlefield => Em.CreateEntityQuery(typeof(BattlefieldData)).GetSingleton<BattlefieldData>();
        private DynamicBuffer<FlowFieldCellComponent> Flow =>
            Em.GetBuffer<FlowFieldCellComponent>(Em.CreateEntityQuery(typeof(FlowFieldTagComponent)).GetSingletonEntity());

        private void Send(GameCommandType type, int arg = 0, float2 pos = default)
        {
            Em.CompleteAllTrackedJobs();
            Em.GetBuffer<GameCommand>(GameEntity).Add(new GameCommand { Type = type, Arg = arg, Position = pos });
        }

        private void SetCityMapData()
        {
            var q = Em.CreateEntityQuery(typeof(MapData));
            var data = MapData.FromCity(_city, new int2(_site.x, _site.y));
            if (q.IsEmpty)
            {
                var e = Em.CreateEntity(typeof(MapData));
                Em.SetComponentData(e, data);
            }
            else
            {
                var old = q.GetSingleton<MapData>();
                old.DisposeArrays();
                q.SetSingleton(data);
            }
        }

        /// <summary>Boot to MapSelect, give the world Kadıköy and load it (→ Preparation, wave 1).</summary>
        private void BootCity(int units = 100, int windowStart = 160) // window mechanics are tested at 160 (default is 240)
        {
            CreateSceneSingletons(units);
            Step(1);
            Assert.AreEqual(GamePhase.MapSelect, Game.Phase, "boot ends in MapSelect");
            if (windowStart > 0)
            {
                var q = Em.CreateEntityQuery(typeof(GameConfig));
                var c = q.GetSingleton<GameConfig>();
                c.MapWindowStart = windowStart;
                q.SetSingleton(c);
            }
            SetCityMapData();
            Send(GameCommandType.LoadMap);
            Step(2);
            Assert.AreEqual(GamePhase.Preparation, Game.Phase);
        }

        /// <summary>Castle footprint + plaza margin in window cells (max exclusive).</summary>
        private RectInt PlazaInWindow(in MapState map)
        {
            var rel = CastleLayout.FootprintRelative;
            int m = MapSuitability.PlazaMargin;
            int sx = _site.x - map.WindowMin.x, sz = _site.y - map.WindowMin.y;
            return new RectInt(sx + rel.xMin - m, sz + rel.yMin - m, rel.width + 2 * m, rel.height + 2 * m);
        }

        private CellType CityAt(in MapState map, int x, int z) => _city.Get(x + map.WindowMin.x, z + map.WindowMin.y);

        private void WinWave()
        {
            Send(GameCommandType.StartBattle);
            Step(1);
            var segs = Em.GetBuffer<WallSegment>(CastleEntity);
            for (int s = 0; s < segs.Length; s++)
            {
                if (!SegmentKinds.IsObjective(segs[s].Kind)) continue; // every shelter must fall
                var c = segs[s];
                c.Health = 0.001f;
                c.AcidDps = 1000f;
                c.AcidTime = 1f;
                segs[s] = c;
            }
            Step(3);
            KillAllCivilians();
            Step(2);
            Assert.AreEqual(GamePhase.Victory, Game.Phase);
            Send(GameCommandType.Continue);
            Step(3);
        }

        private void KillAllCivilians()
        {
            Em.CompleteAllTrackedJobs();
            Em.DestroyEntity(Em.CreateEntityQuery(typeof(CivilianTag)));
            var segs = Em.GetBuffer<WallSegment>(CastleEntity);
            for (int s = 0; s < segs.Length; s++) { var c = segs[s]; c.Occupants = 0; segs[s] = c; }
            var q = Em.CreateEntityQuery(typeof(GameState));
            var g = q.GetSingleton<GameState>();
            g.CiviliansAlive = 0;
            g.CiviliansSheltered = 0;
            q.SetSingleton(g);
        }

        private int CivilianCount => Em.CreateEntityQuery(typeof(CivilianTag)).CalculateEntityCount();

        private int Occupants()
        {
            var segs = Em.GetBuffer<WallSegment>(CastleEntity);
            int n = 0;
            for (int s = 0; s < segs.Length; s++) n += segs[s].Occupants;
            return n;
        }

        [Test]
        public void Civilians_SpawnOnWalkableCells_ShareInShelters()
        {
            BootCity();
            var game = Game;
            var cfg = Em.CreateEntityQuery(typeof(GameConfig)).GetSingleton<GameConfig>();
            Assert.AreEqual(1, game.HasCivilians);
            Assert.AreEqual(cfg.CiviliansBase, game.CiviliansAlive, "wave 1 count");
            Assert.AreEqual(game.CiviliansAlive, CivilianCount + Occupants(), "alive = outside + sheltered");
            Assert.Greater(Occupants(), 0, "a share starts inside the shelters");

            var flow = Flow;
            var xs = Em.CreateEntityQuery(typeof(CivilianTag), typeof(Unity.Transforms.LocalTransform))
                .ToComponentDataArray<Unity.Transforms.LocalTransform>(Unity.Collections.Allocator.Temp);
            foreach (var x in xs)
                Assert.AreEqual(1, flow[(int)x.Position.z * 160 + (int)x.Position.x].IsWalkable, "civilians stand on walkable cells");
            xs.Dispose();
        }

        [Test]
        public void Civilians_FleeIntoShelters_DuringTheSiege()
        {
            BootCity(10);
            int before = Occupants();
            Send(GameCommandType.StartBattle);
            Step(30 * 25);
            Assert.Greater(Occupants(), before, "civilians reached the shelters");
            Assert.AreEqual(Game.CiviliansAlive, CivilianCount + Occupants());
        }

        [Test]
        public void Civilians_AreCaughtByTheHorde_ForBiomass()
        {
            BootCity(300); // civilians run from the horde: a dense crowd on top of one is needed
            // put the whole horde on top of a civilian
            Em.CompleteAllTrackedJobs();
            var civ = Em.CreateEntityQuery(typeof(CivilianTag), typeof(Unity.Transforms.LocalTransform))
                .ToEntityArray(Unity.Collections.Allocator.Temp)[0];
            var at = Em.GetComponentData<Unity.Transforms.LocalTransform>(civ).Position;
            var units = Em.CreateEntityQuery(typeof(UnitComponent), typeof(Unity.Transforms.LocalTransform)).ToEntityArray(Unity.Collections.Allocator.Temp);
            foreach (var u in units)
            {
                var t = Em.GetComponentData<Unity.Transforms.LocalTransform>(u);
                t.Position = at;
                Em.SetComponentData(u, t);
            }
            int alive = Game.CiviliansAlive;
            Send(GameCommandType.StartBattle);
            Step(30);
            Assert.Greater(Game.CiviliansCaught, 0, "the horde catches civilians");
            Assert.Less(Game.CiviliansAlive, alive);
            Assert.Greater(Game.BiomassEarned, 0f);
        }

        [Test]
        public void Civilians_FallenShelter_ReleasesItsPeople_AndIsNotAVictory()
        {
            BootCity(10);
            Send(GameCommandType.StartBattle);
            Step(1);
            Em.CompleteAllTrackedJobs();
            var segs = Em.GetBuffer<WallSegment>(CastleEntity);
            int shelter = -1;
            for (int s = 0; s < segs.Length; s++) if (segs[s].Kind == SegmentKind.SafeZone && segs[s].Occupants > 0) { shelter = s; break; }
            Assert.GreaterOrEqual(shelter, 0);
            int inside = segs[shelter].Occupants;
            int outside = CivilianCount;
            for (int s = 0; s < segs.Length; s++)
            {
                if (!SegmentKinds.IsObjective(segs[s].Kind)) continue; // every shelter falls
                var c = segs[s];
                c.Health = 0.001f;
                c.AcidDps = 1000f;
                c.AcidTime = 1f;
                segs[s] = c;
            }
            Step(3);
            Assert.AreEqual(0, Em.GetBuffer<WallSegment>(CastleEntity)[shelter].Occupants);
            Assert.GreaterOrEqual(CivilianCount, outside + inside - 5, "its people came out (a few may be caught at once)");
            Assert.AreEqual(GamePhase.Battle, Game.Phase, "shelters down is not a win while civilians live");

            KillAllCivilians();
            Step(2);
            Assert.AreEqual(GamePhase.Victory, Game.Phase, "no civilian left = victory");
        }

        [Test]
        public void Civilians_NoShelterLeft_RunOffTheMap()
        {
            BootCity(10);
            Send(GameCommandType.StartBattle);
            Step(1);
            Em.CompleteAllTrackedJobs();
            var segs = Em.GetBuffer<WallSegment>(CastleEntity);
            for (int s = 0; s < segs.Length; s++)
            {
                if (!SegmentKinds.IsObjective(segs[s].Kind)) continue;
                var c = segs[s];
                c.Health = 0.001f;
                c.AcidDps = 1000f;
                c.AcidTime = 1f;
                segs[s] = c;
            }
            Step(60 * 25);
            Assert.Greater(Game.CiviliansEscaped, 0, "with every shelter down civilians run off the map");
            Assert.AreEqual(Game.CiviliansAlive, CivilianCount + Occupants(), "escaped ones are no longer alive in the city");
        }

        // ------------------------------------------------------------------ tests

        [Test]
        public void Boot_GoesToMapSelect_ThenPreparationOnLoad()
        {
            CreateSceneSingletons(100);
            Step(3);
            Assert.AreEqual(GamePhase.MapSelect, Game.Phase);
            Assert.AreEqual(0, Game.UnitsSpawned, "nothing spawns before a map is chosen");

            Send(GameCommandType.StartBattle); // ignored outside Preparation
            Step(1);
            Assert.AreEqual(GamePhase.MapSelect, Game.Phase);

            Send(GameCommandType.LoadMap); // no MapData → empty battlefield
            Step(2);
            Assert.AreEqual(GamePhase.Preparation, Game.Phase);
            Assert.AreEqual(1, Game.Run);
            Assert.AreEqual(1, Game.Wave);
            Assert.AreEqual(100, Game.UnitsSpawned);
            Assert.AreEqual(100, Grid.GridWidth, "empty map keeps the baked grid");
            Assert.AreEqual(int2.zero, Map.CastleOffset);

            Send(GameCommandType.LoadMap); // ignored outside MapSelect
            Step(1);
            Assert.AreEqual(1, Game.Run);

            Send(GameCommandType.ChangeMap);
            Step(1);
            Assert.AreEqual(GamePhase.MapSelect, Game.Phase);
            Assert.AreEqual(0, Game.UnitsAlive, "units are cleared when leaving for map select");

            Send(GameCommandType.LoadMap);
            Step(2);
            Assert.AreEqual(GamePhase.Preparation, Game.Phase);
            Assert.AreEqual(2, Game.Run, "loading a map starts a new run");
        }

        [Test]
        public void City_Wave1_DefenseBuiltFromCity()
        {
            BootCity();
            var grid = Grid;
            var map = Map;
            Assert.AreEqual(160, grid.GridWidth);
            Assert.AreEqual(160, grid.GridHeight);
            Assert.AreEqual(float3.zero, grid.GridOrigin);
            Assert.AreEqual(160, map.WindowSize);
            Assert.AreEqual(new int2(80, 80), map.WindowMin);
            Assert.AreEqual(1, map.HasCity);
            Assert.AreEqual(160 * 160, Flow.Length);
            Assert.AreEqual(160, Battlefield.Width);

            var castle = Em.GetComponentData<CastleState>(CastleEntity);
            var segs = Em.GetBuffer<WallSegment>(CastleEntity);
            var cells = Em.GetBuffer<SegmentCell>(CastleEntity);
            Assert.IsNotNull(CityDefensePlanner.LastPlan, "city defense AI built this wave");
            Assert.AreEqual(SegmentKind.SafeZone, segs[castle.CitadelSegment].Kind);
            Assert.AreEqual((int2)CityDefensePlanner.LastPlan.District.Center, grid.TargetCell, "spawn rules use the fortified district's center");

            int safe = 0;
            for (int s = 0; s < segs.Length; s++)
            {
                var seg = segs[s];
                Assert.AreEqual(1, seg.CellList, $"segment {s} is a city structure");
                Assert.IsTrue(seg.Kind == SegmentKind.SafeZone || seg.Kind == SegmentKind.Garrison || seg.Kind == SegmentKind.Barricade);
                Assert.IsTrue(seg.Min.x >= 0 && seg.Min.y >= 0 && seg.Max.x < 160 && seg.Max.y < 160, $"segment {s} inside the window");
                if (seg.Kind == SegmentKind.SafeZone) safe++;
            }
            Assert.AreEqual(CityDefensePlanner.ShelterCount(1), safe, "wave 1: the district's shelter buildings");

            var flow = Flow;
            var data = Battlefield;
            for (int k = 0; k < cells.Length; k++)
            {
                var c = cells[k];
                var kind = segs[c.Segment].Kind;
                var t = (CellType)data.Terrain[c.Index];
                if (kind == SegmentKind.Barricade) Assert.IsTrue(CellTypes.IsWalkable(t), "barricades stand on streets");
                else Assert.AreEqual(CellType.Building, t, "safe zones / garrisons are real buildings");
                Assert.AreEqual(c.Segment, data.CellSegment[c.Index]);
                Assert.Greater(flow[c.Index].WallCost, 0f, "defended structures are breakable (attackable)");
                if (kind == SegmentKind.SafeZone) Assert.AreEqual(1, flow[c.Index].IsTarget);
            }

            var towers = Em.GetBuffer<TowerElement>(CastleEntity);
            Assert.Greater(towers.Length, 0);
            for (int t = 0; t < towers.Length; t++)
                Assert.AreEqual(segs[towers[t].Segment].Center, towers[t].Position, "archers sit on their building");

            int reached = 0;
            for (int i = 0; i < flow.Length; i++) if (flow[i].Distance < float.MaxValue) reached++;
            Assert.Greater(reached, flow.Length / 4);
        }

        [Test]
        public void City_BuildingsAndWater_AreNotWalkable()
        {
            BootCity();
            var map = Map;
            var plaza = PlazaInWindow(map);
            var flow = Flow;
            var data = Battlefield;
            int blocked = 0, open = 0;
            for (int z = 0; z < 160; z++)
                for (int x = 0; x < 160; x++)
                {
                    if (plaza.Contains(new Vector2Int(x, z))) continue;
                    int i = z * 160 + x;
                    if (data.CellSegment[i] >= 0) continue;
                    var type = CityAt(map, x, z);
                    Assert.AreEqual((byte)type, data.Terrain[i], $"terrain copied at ({x},{z})");
                    if (type == CellType.Building || type == CellType.Water)
                    {
                        Assert.AreEqual(0, flow[i].IsWalkable, $"{type} at ({x},{z}) walkable");
                        Assert.AreEqual(0f, flow[i].WallCost, $"{type} at ({x},{z}) breakable");
                        blocked++;
                    }
                    else
                    {
                        Assert.AreEqual(1, flow[i].IsWalkable, $"{type} at ({x},{z}) blocked");
                        open++;
                    }
                }
            Debug.Log($"[MapReport] window160 blocked={blocked} open={open}");
            Assert.Greater(blocked, 1000, "Kadıköy window has many building cells");
            Assert.Greater(open, 1000);
        }

        [Test]
        public void City_NoCastlePlaza_TerrainIsTheCity()
        {
            BootCity();
            var map = Map;
            var data = Battlefield;
            for (int z = 0; z < 160; z++)
                for (int x = 0; x < 160; x++)
                    Assert.AreEqual((byte)CityAt(map, x, z), data.Terrain[z * 160 + x], $"terrain ({x},{z}) is the real city");
        }

        [Test]
        public void City_DestroyedGarrison_BecomesWalkableRubble()
        {
            BootCity();
            var segs = Em.GetBuffer<WallSegment>(CastleEntity);
            int g = -1;
            for (int s = 0; s < segs.Length; s++) if (segs[s].Kind == SegmentKind.Garrison) { g = s; break; }
            Assert.GreaterOrEqual(g, 0, "the plan has a garrison");

            Send(GameCommandType.StartBattle);
            Step(1);
            Em.CompleteAllTrackedJobs();
            segs = Em.GetBuffer<WallSegment>(CastleEntity);
            var seg = segs[g];
            seg.Health = 0.01f;
            seg.AcidDps = 1000f;
            seg.AcidTime = 1f;
            segs[g] = seg;
            Step(3);

            Assert.AreEqual(1, Em.GetBuffer<WallSegment>(CastleEntity)[g].Destroyed);
            var cells = Em.GetBuffer<SegmentCell>(CastleEntity);
            var flow = Flow;
            int checkedCells = 0;
            for (int k = 0; k < cells.Length; k++)
            {
                if (cells[k].Segment != g) continue;
                Assert.AreEqual(1, flow[cells[k].Index].IsWalkable, "rubble is walkable");
                Assert.AreEqual(1, flow[cells[k].Index].Rubble, "and marked as rubble (slow)");
                checkedCells++;
            }
            Assert.Greater(checkedCells, 0);
            Assert.AreNotEqual(GamePhase.Victory, Game.Phase, "a garrison is not the objective");
        }

        [Test]
        public void City_Fallen_ContinueGoesToMapSelect()
        {
            BootCity(50);
            WinWaveNoContinue();
            Assert.AreEqual(GamePhase.Victory, Game.Phase);
            Send(GameCommandType.Continue);
            Step(2);
            Assert.AreEqual(GamePhase.MapSelect, Game.Phase, "no persistence between cities: pick the next one");
        }

        private void WinWaveNoContinue()
        {
            Send(GameCommandType.StartBattle);
            Step(1);
            Em.CompleteAllTrackedJobs();
            var segs = Em.GetBuffer<WallSegment>(CastleEntity);
            for (int s = 0; s < segs.Length; s++)
            {
                if (!SegmentKinds.IsObjective(segs[s].Kind)) continue;
                var c = segs[s];
                c.Health = 0.001f;
                c.AcidDps = 1000f;
                c.AcidTime = 1f;
                segs[s] = c;
            }
            Step(3);
            KillAllCivilians();
            Step(2);
        }

        private void SetWave(int wave)
        {
            var q = Em.CreateEntityQuery(typeof(GameState));
            var g = q.GetSingleton<GameState>();
            g.Wave = wave;
            q.SetSingleton(g);
        }

        [Test]
        public void City_Round_DamagePersists_BarricadesRebuilt_SurvivorsCarried()
        {
            BootCity(50);
            var plan = CityDefensePlanner.LastPlan;
            int version = HordeBridgeFreeLayoutVersion();
            Send(GameCommandType.StartBattle);
            Step(1);
            Em.CompleteAllTrackedJobs();
            var segs = Em.GetBuffer<WallSegment>(CastleEntity);
            int barricade = -1, shelter = -1;
            for (int s = 0; s < segs.Length; s++)
            {
                if (barricade < 0 && segs[s].Kind == SegmentKind.Barricade) barricade = s;
                if (shelter < 0 && segs[s].Kind == SegmentKind.SafeZone) shelter = s;
            }
            Assert.GreaterOrEqual(barricade, 0);
            Assert.GreaterOrEqual(shelter, 0);
            foreach (int s in new[] { barricade, shelter })
            {
                var c = segs[s];
                c.Health = 0.001f;
                c.AcidDps = 1000f;
                c.AcidTime = 1f;
                segs[s] = c;
            }
            Step(3);
            Assert.AreEqual(1, Em.GetBuffer<WallSegment>(CastleEntity)[barricade].Destroyed);
            int alive = Game.CiviliansAlive;

            Send(GameCommandType.Surrender); // "Geri çekil"
            Step(1);
            Assert.AreEqual(GamePhase.RoundOver, Game.Phase, "retreat ends the round, not the siege");
            int carried = Game.CarriedUnits;
            Assert.AreEqual((int)(Game.UnitsAlive * GameConfig.Default.RoundCarryFraction), carried, "half of the survivors join the next round");
            alive = Game.CiviliansAlive;

            Send(GameCommandType.Continue);
            Step(2);
            Assert.AreEqual(GamePhase.Preparation, Game.Phase);
            Assert.AreEqual(2, Game.Wave);
            Assert.AreEqual(1, Game.Run, "same siege");
            Assert.AreSame(plan, CityDefensePlanner.LastPlan, "no new plan between rounds");
            Assert.AreEqual(160, Grid.GridWidth, "the window stays during a siege");
            Assert.AreEqual(alive, Game.CiviliansAlive, "dead civilians stay dead, nobody new arrives");
            Assert.AreEqual((int)(50 * (1f + GameConfig.Default.HordeGrowthPerRound)) + carried, Game.UnitsSpawned, "the horde grows, survivors join the new arrivals");

            segs = Em.GetBuffer<WallSegment>(CastleEntity);
            Assert.AreEqual(0, segs[barricade].Destroyed, "fallen barricades are rebuilt");
            Assert.AreEqual(segs[barricade].MaxHealth * 0.5f, segs[barricade].Health, 0.01f);
            Assert.AreEqual(1, segs[shelter].Destroyed, "a fallen shelter stays rubble");
            Assert.AreEqual(0, CivilianCount, "civilians took shelter during the lull");
            Assert.AreEqual(Game.CiviliansAlive, Game.CiviliansSheltered);
            Assert.Greater(HordeBridgeFreeLayoutVersion(), version);
        }

        [Test]
        public void City_ArmyArrivesAfterArmyRound_AndPostsAtShelters()
        {
            BootCity(50);
            int armyRound = GameConfig.Default.ArmyRound;
            SetWave(armyRound - 1);
            Send(GameCommandType.StartBattle);
            Step(1);
            Send(GameCommandType.Surrender);
            Step(1);
            Send(GameCommandType.Continue);
            Step(2);
            Assert.AreEqual(armyRound, Game.Wave);
            Assert.AreEqual(0, Em.GetBuffer<DefenderElement>(CastleEntity).Length, "no army yet in round " + armyRound);

            Send(GameCommandType.StartBattle);
            Step(1);
            Send(GameCommandType.Surrender);
            Step(1);
            Send(GameCommandType.Continue);
            Step(2);
            Assert.AreEqual(armyRound + 1, Game.Wave);
            Em.CompleteAllTrackedJobs();
            var units = Em.GetBuffer<DefenderElement>(CastleEntity);
            Assert.Greater(units.Length, 0, "the army is posted before the round starts");
            var data = Em.CreateEntityQuery(typeof(BattlefieldData)).GetSingleton<BattlefieldData>();
            for (int i = 0; i < units.Length; i++)
            {
                Assert.AreEqual(DefenderKind.Soldier, units[i].Kind);
                Assert.Greater(units[i].Leash, 0f, "the army holds its post");
                var c = (Unity.Mathematics.int2)Unity.Mathematics.math.floor(units[i].Position);
                Assert.IsTrue(DefenderUnits.CanStand(DefenderKind.Soldier, data.Terrain, data.CellSegment,
                    data.Width, data.Height, c), "soldiers stand on streets, not in buildings");
            }
            bool heli = false;
            foreach (var ch in Em.GetBuffer<DefenseCharge>(CastleEntity))
                if (ch.Type == DefenseAbilityType.Helicopters && ch.Charges == 2) heli = true;
            Assert.IsTrue(heli, "the army brings a second helicopter call");

            // the round runs with the army on the streets: soldiers stay within their leash
            Send(GameCommandType.StartBattle);
            Step(90);
            Em.CompleteAllTrackedJobs();
            units = Em.GetBuffer<DefenderElement>(CastleEntity);
            for (int i = 0; i < units.Length; i++)
                Assert.LessOrEqual(Unity.Mathematics.math.distance(units[i].Position, units[i].Home), units[i].Leash + 0.5f);
        }

        [Test]
        public void Tunnel_BringsAGroupUpBehindTheBarricades()
        {
            BootCity(400);
            Send(GameCommandType.BuyCharge, (int)AbilityType.Tunnel);
            Step(1);
            Send(GameCommandType.StartBattle);
            Step(1);
            Em.CompleteAllTrackedJobs();
            var plan = CityDefensePlanner.LastPlan;
            var segs = Em.GetBuffer<WallSegment>(CastleEntity);
            int shelter = -1;
            for (int s = 0; s < segs.Length; s++) if (segs[s].Kind == SegmentKind.SafeZone) { shelter = s; break; }
            Assert.GreaterOrEqual(shelter, 0);
            var exitWanted = segs[shelter].Center + new Unity.Mathematics.float2(segs[shelter].Max.x - segs[shelter].Min.x + 3, 0);

            Send(GameCommandType.UseAbility, (int)AbilityType.Tunnel, exitWanted);
            Step(2);
            Em.CompleteAllTrackedJobs();
            var xs = Em.CreateEntityQuery(typeof(UnitComponent), typeof(Unity.Transforms.LocalTransform))
                .ToComponentDataArray<Unity.Transforms.LocalTransform>(Unity.Collections.Allocator.Temp);
            int near = 0;
            foreach (var x in xs)
                if (Unity.Mathematics.math.distance(x.Position.xz, exitWanted) < 9f) near++;
            int expected = (int)(xs.Length * AbilityCatalog.TunnelShare);
            Assert.Greater(near, expected / 2, $"about {expected} units come up at the exit, got {near}");
            Assert.Less(near, xs.Length / 2, "only a small group, not the horde");
        }

        [Test]
        public void Blackout_And_FearWave_CoverTheirArea()
        {
            var g = new GameState { BlackoutCenter = new Unity.Mathematics.float2(50, 50), BlackoutTime = 1f,
                FearCenter = new Unity.Mathematics.float2(10, 10), FearTime = 1f };
            Assert.IsTrue(g.Blinded(new Unity.Mathematics.float2(55, 50)));
            Assert.IsFalse(g.Blinded(new Unity.Mathematics.float2(50 + AbilityCatalog.BlackoutRadius + 1, 50)));
            Assert.IsTrue(g.Frightened(new Unity.Mathematics.float2(12, 10)));
            g.FearTime = 0f;
            Assert.IsFalse(g.Frightened(new Unity.Mathematics.float2(12, 10)), "only while it lasts");
        }

        private int HordeBridgeFreeLayoutVersion() =>
            Em.GetComponentData<CastleState>(CastleEntity).LayoutVersion;

        [Test]
        public void City_Defeat_StaysOnSameMap_ChangeMapToEmptyRestoresGrid()
        {
            BootCity(50);
            Send(GameCommandType.StartBattle);
            Step(1);
            Send(GameCommandType.Surrender);
            Step(1);
            Assert.AreEqual(GamePhase.RoundOver, Game.Phase);
            Send(GameCommandType.Continue);
            Step(2);
            Assert.AreEqual(GamePhase.Preparation, Game.Phase);
            Assert.AreEqual(2, Game.Wave);

            // the last round: the city is saved
            SetWave(GameConfig.Default.MaxRounds);
            Send(GameCommandType.StartBattle);
            Step(1);
            Send(GameCommandType.Surrender);
            Step(1);
            Assert.AreEqual(GamePhase.Defeat, Game.Phase, "after the last round the city is saved");
            Send(GameCommandType.Continue);
            Step(2);
            Assert.AreEqual(GamePhase.Preparation, Game.Phase, "defeat does not go back to map select");
            Assert.AreEqual(2, Game.Run);
            Assert.AreEqual(1, Game.Wave);
            Assert.AreEqual(160, Grid.GridWidth);
            Assert.AreEqual(1, Map.HasCity);
            Send(GameCommandType.ChangeMap);
            Step(1);
            Assert.AreEqual(GamePhase.MapSelect, Game.Phase);

            // empty field: no city cells
            var q = Em.CreateEntityQuery(typeof(MapData));
            var old = q.GetSingleton<MapData>();
            old.DisposeArrays();
            q.SetSingleton(new MapData());
            Send(GameCommandType.LoadMap);
            Step(2);
            Assert.AreEqual(GamePhase.Preparation, Game.Phase);
            var grid = Grid;
            Assert.AreEqual(100, grid.GridWidth);
            Assert.AreEqual(100, grid.GridHeight);
            Assert.AreEqual(new int2(50, 74), grid.TargetCell, "baked target restored");
            Assert.AreEqual(int2.zero, Map.CastleOffset);
            Assert.AreEqual(0, Map.HasCity);
            var data = Battlefield;
            for (int i = 0; i < data.Terrain.Length; i++) Assert.AreEqual(0, data.Terrain[i]);
            Assert.AreEqual(CastleLayout.CitadelMin,
                Em.GetBuffer<WallSegment>(CastleEntity)[Em.GetComponentData<CastleState>(CastleEntity).CitadelSegment].Min);
        }

        [Test]
        public void City_FlowField_Perf320()
        {
            BootCity(10, windowStart: 320);
            Assert.AreEqual(320, Grid.GridWidth);
            Assert.AreEqual(320 * 320, Flow.Length);

            var ff = Em.CreateEntityQuery(typeof(FlowFieldTagComponent)).GetSingletonEntity();
            var handle = _world.Unmanaged.GetExistingUnmanagedSystem<FlowFieldSystem>();
            long first = -1, best = long.MaxValue;
            for (int run = 0; run < 4; run++)
            {
                Em.CompleteAllTrackedJobs();
                Em.AddComponent<FlowFieldDirtyTag>(ff);
                var watch = System.Diagnostics.Stopwatch.StartNew();
                handle.Update(_world.Unmanaged);
                Em.CompleteAllTrackedJobs();
                watch.Stop();
                Assert.IsFalse(Em.HasComponent<FlowFieldDirtyTag>(ff), "flow field ran");
                long ms = watch.ElapsedMilliseconds;
                if (first < 0) first = ms;
                if (ms < best) best = ms;
            }

            var flow = Flow;
            int reached = 0;
            for (int i = 0; i < flow.Length; i++) if (flow[i].Distance < float.MaxValue) reached++;
            Debug.Log($"[MapReport] flow320 ms={best} first={first} reached={reached}/{flow.Length}");
            Assert.Greater(reached, flow.Length / 4, "most of the city reaches the citadel");
            Assert.Less(best, 200, "flow field on the full 320 window");
        }
    }
}
