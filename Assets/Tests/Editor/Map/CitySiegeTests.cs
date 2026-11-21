using System.Collections.Generic;
using System.Globalization;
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
    /// End-to-end city siege: bundled real-city maps, default spawn, 10,000 units.
    /// Prints [MapReport] lines; the report test asserts suitability only.
    /// </summary>
    public class CitySiegeTests
    {
        private World _world;
        private EntityManager Em => _world.EntityManager;
        private double _time;
        private const float Dt = 1f / 30f;
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        [SetUp]
        public void SetUp()
        {
            _world = new World("CitySiegeTest");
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
        private BattlefieldData Battlefield => Em.CreateEntityQuery(typeof(BattlefieldData)).GetSingleton<BattlefieldData>();
        private DynamicBuffer<FlowFieldCellComponent> Flow =>
            Em.GetBuffer<FlowFieldCellComponent>(Em.CreateEntityQuery(typeof(FlowFieldTagComponent)).GetSingletonEntity());

        private void Send(GameCommandType type)
        {
            Em.CompleteAllTrackedJobs();
            Em.GetBuffer<GameCommand>(GameEntity).Add(new GameCommand { Type = type });
        }

        private static CityMap Rasterize(string id)
        {
            var e = BundledMaps.List().First(x => x.Id == id);
            return MapRasterizer.Rasterize(OsmParser.Parse(BundledMaps.LoadJson(id)), e.Lat, e.Lon);
        }

        private void SetCityMapData(CityMap city, Vector2Int site)
        {
            var e = Em.CreateEntity(typeof(MapData));
            Em.SetComponentData(e, MapData.FromCity(city, new int2(site.x, site.y)));
        }

        /// <summary>Boot, load the city, end in Preparation (default spawn), then start the battle.</summary>
        private void BootAndStart(CityMap city, Vector2Int site, int units)
        {
            CreateSceneSingletons(units);
            Step(1);
            Assert.AreEqual(GamePhase.MapSelect, Game.Phase);
            SetCityMapData(city, site);
            Send(GameCommandType.LoadMap);
            Step(2);
            Assert.AreEqual(GamePhase.Preparation, Game.Phase);
            Assert.AreEqual(units, Game.UnitsAlive, "default spawn places the whole horde");
            Send(GameCommandType.StartBattle);
            Step(1);
            Assert.AreEqual(GamePhase.Battle, Game.Phase);
        }

        private float MeanCitadelDistance()
        {
            var t = Grid.TargetCell;
            var target = new float2(t.x + 0.5f, t.y + 0.5f);
            var q = Em.CreateEntityQuery(typeof(UnitComponent), typeof(LocalTransform));
            var xf = q.ToComponentDataArray<LocalTransform>(Allocator.Temp);
            float sum = 0f;
            for (int i = 0; i < xf.Length; i++) sum += math.distance(xf[i].Position.xz, target);
            float mean = xf.Length > 0 ? sum / xf.Length : 0f;
            xf.Dispose();
            return mean;
        }

        /// <summary>Units standing in a Building/Water cell that is not a segment cell.</summary>
        private int CountUnitsInBlockedCells()
        {
            var grid = Grid;
            var data = Battlefield;
            var q = Em.CreateEntityQuery(typeof(UnitComponent), typeof(LocalTransform));
            var xf = q.ToComponentDataArray<LocalTransform>(Allocator.Temp);
            int bad = 0;
            for (int i = 0; i < xf.Length; i++)
            {
                int x = (int)math.floor(xf[i].Position.x), z = (int)math.floor(xf[i].Position.z);
                if (x < 0 || z < 0 || x >= grid.GridWidth || z >= grid.GridHeight) continue;
                int c = z * grid.GridWidth + x;
                if (data.CellSegment[c] >= 0) continue;
                var type = (CellType)data.Terrain[c];
                if (type == CellType.Building || type == CellType.Water) bad++;
            }
            xf.Dispose();
            return bad;
        }

        private int ReachablePercent()
        {
            var flow = Flow;
            int reached = 0;
            for (int i = 0; i < flow.Length; i++) if (flow[i].Distance < float.MaxValue) reached++;
            return flow.Length == 0 ? 0 : reached * 100 / flow.Length;
        }

        // ------------------------------------------------------------------ tests

        [Test]
        public void CitySiege_Kadikoy_UnitsAdvance()
        {
            var city = Rasterize("kadikoy");
            var suit = MapSuitability.Check(city, 160);
            Assert.IsTrue(suit.Ok, suit.ReasonTr);
            BootAndStart(city, suit.Site, 10000);

            float start = MeanCitadelDistance();
            int maxBad = CountUnitsInBlockedCells();
            Assert.AreEqual(0, maxBad, "no unit starts in a building/water cell");

            var watch = System.Diagnostics.Stopwatch.StartNew();
            const int seconds = 60;
            for (int s = 0; s < seconds; s += 5)
            {
                Step(150);
                maxBad = math.max(maxBad, CountUnitsInBlockedCells());
            }
            watch.Stop();

            float end = MeanCitadelDistance();
            var game = Game;
            string ai = "";
            using (var q = Em.CreateEntityQuery(typeof(CastleTag)))
            {
                var castle = q.GetSingletonEntity();
                foreach (var c in Em.GetBuffer<DefenseCharge>(castle)) ai += $"{c.Type}:{c.Used}/{c.Used + c.Charges} ";
            }
            Debug.Log("[MapReport] city=kadikoy siege60 ai=[" + ai + "] " +
                      $"startDist={start.ToString("0.0", Inv)} endDist={end.ToString("0.0", Inv)} " +
                      $"closed={((1f - end / start) * 100f).ToString("0", Inv)}% blockedUnitsMax={maxBad} " +
                      $"alive={game.UnitsAlive}/{game.UnitsSpawned} phase={game.Phase} sim={watch.ElapsedMilliseconds}ms/{seconds * 30}f");

            Assert.Less(end, start * 0.7f, "mean citadel distance dropped by at least 30%");
            Assert.AreEqual(0, maxBad, "units only ever stand on walkable cells");
        }

        [TestCase("kadikoy")]
        [TestCase("paris-cite")]
        [TestCase("manhattan")]
        [TestCase("rothenburg")]
        public void CitySiege_AllBundled_Report(string id)
        {
            var city = Rasterize(id);
            int buildings = city.Buildings.Count;
            int water = 0, roads = 0;
            for (int i = 0; i < city.Cells.Length; i++)
            {
                var t = (CellType)city.Cells[i];
                if (t == CellType.Water) water++;
                else if (t == CellType.Road) roads++;
            }
            float waterPct = water * 100f / city.Cells.Length;
            var suit = MapSuitability.Check(city, 160);
            Assert.IsTrue(suit.Ok, $"{id}: {suit.ReasonTr} (reachable={suit.Reachable.ToString("0.00", Inv)}, site={suit.Site})");

            BootAndStart(city, suit.Site, 10000);
            int reach = ReachablePercent();
            var spawn = Game.SpawnPoint;
            float startDist = MeanCitadelDistance();

            const int capSeconds = 120;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            int frames = 0;
            while (Game.Phase == GamePhase.Battle && frames < 30 * capSeconds)
            {
                Step(30);
                frames += 30;
            }
            watch.Stop();
            int bad = CountUnitsInBlockedCells();

            var game = Game;
            string result = game.Phase == GamePhase.Battle ? "devam ediyor" : game.Phase.ToString();
            Debug.Log($"[MapReport] city={id} suitable=Ok site=({suit.Site.x},{suit.Site.y}) reachable={suit.Reachable.ToString("0.00", Inv)} " +
                      $"flowReach={reach}% buildings={buildings} water={waterPct.ToString("0.0", Inv)}% roads={roads} " +
                      $"spawn=({spawn.x.ToString("0", Inv)},{spawn.y.ToString("0", Inv)}) startDist={startDist.ToString("0.0", Inv)} " +
                      $"result={result} t={game.BattleTime.ToString("0.0", Inv)}s alive={game.UnitsAlive}/{game.UnitsSpawned} " +
                      $"blockedUnits={bad} sim={watch.ElapsedMilliseconds}ms/{frames}f");
        }
    }
}
