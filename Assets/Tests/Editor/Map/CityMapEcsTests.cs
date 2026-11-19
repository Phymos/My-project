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
            var data = new MapData
            {
                Cells = new NativeArray<byte>(_city.Cells, Allocator.Persistent),
                Size = _city.Size,
                SiteCenter = new int2(_site.x, _site.y),
                HasCity = 1
            };
            if (q.IsEmpty)
            {
                var e = Em.CreateEntity(typeof(MapData));
                Em.SetComponentData(e, data);
            }
            else
            {
                var old = q.GetSingleton<MapData>();
                if (old.Cells.IsCreated) old.Cells.Dispose();
                q.SetSingleton(data);
            }
        }

        /// <summary>Boot to MapSelect, give the world Kadıköy and load it (→ Preparation, wave 1).</summary>
        private void BootCity(int units = 100, int windowStart = 0)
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
        public void City_Wave1_WindowIs160_CastleOnLand()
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
            Assert.AreEqual(new int2(_site.x, _site.y) - map.WindowMin, grid.TargetCell);
            Assert.AreEqual(new int2(_site.x, _site.y) - map.WindowMin - new int2(49, 70), map.CastleOffset);
            Assert.AreEqual(160 * 160, Flow.Length);
            Assert.AreEqual(160, Battlefield.Width);
            Assert.AreEqual(160 * 160, Battlefield.Terrain.Length);

            var castle = Em.GetComponentData<CastleState>(CastleEntity);
            var segs = Em.GetBuffer<WallSegment>(CastleEntity);
            var citadel = segs[castle.CitadelSegment];
            Assert.AreEqual(CastleLayout.CitadelMin + map.CastleOffset, citadel.Min, "citadel moved onto the site");

            for (int s = 0; s < segs.Length; s++)
            {
                var seg = segs[s];
                Assert.IsTrue(seg.Min.x >= 0 && seg.Min.y >= 0 && seg.Max.x < 160 && seg.Max.y < 160, $"segment {s} inside the window");
            }
            for (int z = citadel.Min.y; z <= citadel.Max.y; z++)
                for (int x = citadel.Min.x; x <= citadel.Max.x; x++)
                    Assert.AreNotEqual(CellType.Water, CityAt(map, x, z), $"citadel cell ({x},{z}) on water");

            var towers = Em.GetBuffer<TowerElement>(CastleEntity);
            for (int t = 0; t < towers.Length; t++)
                Assert.AreEqual(segs[towers[t].Segment].Center, towers[t].Position, "tower moved with its segment");

            // most of the window can reach the citadel
            var flow = Flow;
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
        public void City_CastlePlaza_IsCleared()
        {
            BootCity();
            var map = Map;
            var plaza = PlazaInWindow(map);
            var flow = Flow;
            var data = Battlefield;
            int cleared = 0, checkedCells = 0;
            for (int z = plaza.yMin; z < plaza.yMax; z++)
                for (int x = plaza.xMin; x < plaza.xMax; x++)
                {
                    if (x < 0 || z < 0 || x >= 160 || z >= 160) continue;
                    int i = z * 160 + x;
                    Assert.AreEqual((byte)CellType.Ground, data.Terrain[i], $"plaza terrain ({x},{z})");
                    if (data.CellSegment[i] >= 0) continue;
                    Assert.AreEqual(1, flow[i].IsWalkable, $"plaza cell ({x},{z}) walkable");
                    checkedCells++;
                    if (!CellTypes.IsWalkable(CityAt(map, x, z))) cleared++;
                }
            Debug.Log($"[MapReport] plaza cells={checkedCells} clearedFromBlocked={cleared}");
            Assert.Greater(checkedCells, 1000);
        }

        [Test]
        public void City_Wave2_GrowsTo200_BuildingStaysInPlace()
        {
            BootCity(50);
            var map1 = Map;
            var plaza1 = PlazaInWindow(map1);
            var data1 = Battlefield;
            var citadel1 = Em.GetBuffer<WallSegment>(CastleEntity)[Em.GetComponentData<CastleState>(CastleEntity).CitadelSegment].Min;

            // a few building cells (outside the plaza) in wave-1 window coordinates
            var buildings = new List<int2>();
            for (int z = 5; z < 155 && buildings.Count < 20; z += 7)
                for (int x = 5; x < 155 && buildings.Count < 20; x += 11)
                    if (!plaza1.Contains(new Vector2Int(x, z)) && data1.Terrain[z * 160 + x] == (byte)CellType.Building)
                        buildings.Add(new int2(x, z));
            Assert.Greater(buildings.Count, 5);

            WinWave();
            Assert.AreEqual(GamePhase.Preparation, Game.Phase);
            Assert.AreEqual(2, Game.Wave);
            var grid = Grid;
            var map2 = Map;
            Assert.AreEqual(200, grid.GridWidth);
            Assert.AreEqual(200, grid.GridHeight);
            Assert.AreEqual(new int2(60, 60), map2.WindowMin);
            Assert.Greater(map2.Version, map1.Version);
            Assert.AreEqual(map1.CastleOffset + new int2(20, 20), map2.CastleOffset);
            Assert.AreEqual(200 * 200, Flow.Length);

            var data2 = Battlefield;
            var flow = Flow;
            Assert.AreEqual(200, data2.Width);
            foreach (var b in buildings)
            {
                int i = (b.y + 20) * 200 + b.x + 20;
                Assert.AreEqual((byte)CellType.Building, data2.Terrain[i], $"building {b} moved");
                Assert.AreEqual(0, flow[i].IsWalkable);
            }
            var citadel2 = Em.GetBuffer<WallSegment>(CastleEntity)[Em.GetComponentData<CastleState>(CastleEntity).CitadelSegment].Min;
            Assert.AreEqual(citadel1 + new int2(20, 20), citadel2, "castle stays on the same city cells");
        }

        [Test]
        public void City_Defeat_StaysOnSameMap_ChangeMapToEmptyRestoresGrid()
        {
            BootCity(50);
            Send(GameCommandType.StartBattle);
            Step(1);
            Send(GameCommandType.Surrender);
            Step(1);
            Send(GameCommandType.Continue);
            Step(2);
            Assert.AreEqual(GamePhase.Preparation, Game.Phase, "defeat does not go back to map select");
            Assert.AreEqual(2, Game.Run);
            Assert.AreEqual(160, Grid.GridWidth);
            Assert.AreEqual(1, Map.HasCity);

            Send(GameCommandType.ChangeMap);
            Step(1);
            Assert.AreEqual(GamePhase.MapSelect, Game.Phase);

            // empty field: no city cells
            var q = Em.CreateEntityQuery(typeof(MapData));
            var old = q.GetSingleton<MapData>();
            old.Cells.Dispose();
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
