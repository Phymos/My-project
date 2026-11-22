using HordeSimulator.ECS;
using HordeSimulator.Map;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace HordeSimulator.Presentation
{
    /// <summary>
    /// The only door between MonoBehaviour presentation code and the ECS simulation.
    /// Read state through the properties, change it only through <see cref="Send"/> commands.
    /// Call <see cref="Sync"/> once per frame (HordeGameRoot does it in LateUpdate) before reading.
    /// </summary>
    public static class HordeBridge
    {
        private static EntityQuery _gameQuery;
        private static EntityQuery _castleQuery;
        private static EntityQuery _battlefieldQuery;
        private static EntityQuery _configQuery;
        private static EntityQuery _upgradesQuery;
        private static EntityQuery _gridQuery;
        private static EntityQuery _mapDataQuery;
        private static EntityQuery _mapStateQuery;
        private static EntityQuery _flowQuery;
        private static EntityQuery _civilianQuery;
        private static World _queryWorld;

        public static World World => World.DefaultGameObjectInjectionWorld;
        public static EntityManager EntityManager => World.EntityManager;

        public static bool IsReady
        {
            get
            {
                if (!EnsureQueries()) return false;
                return !_gameQuery.IsEmpty && !_castleQuery.IsEmpty && !_battlefieldQuery.IsEmpty;
            }
        }

        /// <summary>Completes simulation jobs so main-thread reads are safe. Cheap when nothing is running.</summary>
        public static void Sync()
        {
            if (World == null || !World.IsCreated) return;
            EntityManager.CompleteAllTrackedJobs();
        }

        private static bool EnsureQueries()
        {
            var world = World;
            if (world == null || !world.IsCreated) return false;
            if (_queryWorld == world) return true;

            var em = world.EntityManager;
            _gameQuery = em.CreateEntityQuery(typeof(GameState));
            _castleQuery = em.CreateEntityQuery(typeof(CastleState));
            _battlefieldQuery = em.CreateEntityQuery(typeof(BattlefieldData));
            _configQuery = em.CreateEntityQuery(typeof(GameConfig));
            _upgradesQuery = em.CreateEntityQuery(typeof(HordeUpgrades));
            _gridQuery = em.CreateEntityQuery(typeof(GridSettingsComponent));
            _mapDataQuery = em.CreateEntityQuery(typeof(MapData));
            _mapStateQuery = em.CreateEntityQuery(typeof(MapState));
            _flowQuery = em.CreateEntityQuery(typeof(FlowFieldTagComponent), typeof(FlowFieldCellComponent));
            _civilianQuery = em.CreateEntityQuery(typeof(CivilianTag), typeof(Unity.Transforms.LocalTransform));
            _queryWorld = world;
            return true;
        }

        // ------------------------------------------------------------------ read

        public static Entity GameEntity => _gameQuery.GetSingletonEntity();
        public static Entity CastleEntity => _castleQuery.GetSingletonEntity();

        public static GameState Game => _gameQuery.GetSingleton<GameState>();
        public static CastleState Castle => _castleQuery.GetSingleton<CastleState>();
        public static CastleMemory CastleMemory => EntityManager.GetComponentData<CastleMemory>(CastleEntity);
        public static GameConfig Config => _configQuery.IsEmpty ? GameConfig.Default : _configQuery.GetSingleton<GameConfig>();
        public static BattlefieldData Battlefield => _battlefieldQuery.GetSingleton<BattlefieldData>();
        public static GridSettingsComponent Grid => _gridQuery.GetSingleton<GridSettingsComponent>();
        /// <summary>Current city window (WindowMin/WindowSize/CastleOffset/Version). Default before boot.</summary>
        public static MapState MapState => _mapStateQuery.IsEmpty ? default : _mapStateQuery.GetSingleton<MapState>();

        /// <summary>
        /// The managed city last handed to <see cref="LoadCity"/> (buildings, heights, kinds for the views);
        /// null after <see cref="LoadEmptyMap"/>. Read-only for views; the simulation only sees MapData.
        /// </summary>
        public static CityMap CurrentCity { get; private set; }
        /// <summary>Citadel center of <see cref="CurrentCity"/> in full-map cells.</summary>
        public static Vector2Int CurrentSite { get; private set; }

        /// <summary>Current flow field (grid sized) for read-only use this frame; false before it exists.</summary>
        public static bool TryGetFlow(out NativeArray<FlowFieldCellComponent> flow)
        {
            flow = default;
            if (!EnsureQueries() || _flowQuery.IsEmpty) return false;
            var buffer = EntityManager.GetBuffer<FlowFieldCellComponent>(_flowQuery.GetSingletonEntity(), true);
            flow = buffer.AsNativeArray();
            return true;
        }

        public static DynamicBuffer<WallSegment> Segments => EntityManager.GetBuffer<WallSegment>(CastleEntity, true);
        /// <summary>Civilian positions (caller disposes).</summary>
        public static NativeArray<Unity.Transforms.LocalTransform> CivilianTransforms(Allocator allocator) =>
            _civilianQuery.ToComponentDataArray<Unity.Transforms.LocalTransform>(allocator);
        public static DynamicBuffer<SegmentCell> SegmentCells => EntityManager.GetBuffer<SegmentCell>(CastleEntity, true);
        /// <summary>True when this wave's castle is the city defense AI's plan (no castle / plaza).</summary>
        public static bool CityDefenseActive => CityDefensePlanner.LastPlan != null;
        public static DynamicBuffer<TowerElement> Towers => EntityManager.GetBuffer<TowerElement>(CastleEntity, true);
        public static DynamicBuffer<PendingStrike> Strikes => EntityManager.GetBuffer<PendingStrike>(CastleEntity, true);
        public static DynamicBuffer<DamageZone> Zones => EntityManager.GetBuffer<DamageZone>(CastleEntity, true);
        public static DynamicBuffer<DefenderElement> Defenders => EntityManager.GetBuffer<DefenderElement>(CastleEntity, true);
        public static DynamicBuffer<DefenseCharge> DefenseCharges => EntityManager.GetBuffer<DefenseCharge>(CastleEntity, true);
        public static DynamicBuffer<AbilityCharge> Charges => EntityManager.GetBuffer<AbilityCharge>(GameEntity, true);
        /// <summary>Brush-painted spawn cells (grid indices of the current window).</summary>
        public static DynamicBuffer<SpawnPaintCell> SpawnPaint => EntityManager.GetBuffer<SpawnPaintCell>(GameEntity, true);

        public static AbilityCharge GetCharge(AbilityType type)
        {
            var charges = Charges;
            for (int i = 0; i < charges.Length; i++)
                if (charges[i].Type == type) return charges[i];
            return default;
        }

        /// <summary>Copies and clears this frame's FX events.</summary>
        public static void DrainFx(NativeList<FxEvent> into)
        {
            var buffer = EntityManager.GetBuffer<FxEvent>(GameEntity);
            for (int i = 0; i < buffer.Length; i++) into.Add(buffer[i]);
            buffer.Clear();
        }

        // ------------------------------------------------------------------ write

        public static void Send(GameCommandType type, int arg = 0, Vector3 position = default)
        {
            if (!IsReady) return;
            Sync();
            var buffer = EntityManager.GetBuffer<GameCommand>(GameEntity);
            buffer.Add(new GameCommand { Type = type, Arg = arg, Position = new float2(position.x, position.z) });
        }

        /// <summary>
        /// MapSelect only: hands the full city to the simulation (copied into a Persistent array)
        /// and starts a new run on it. <paramref name="site"/> is the citadel center in full-map cells.
        /// Returns false (and logs why) when nothing was loaded.
        /// </summary>
        public static bool LoadCity(CityMap map, Vector2Int site, int seed = 0)
        {
            if (map == null || map.Cells == null || map.Cells.Length != map.Size * map.Size)
            {
                Debug.LogWarning("HordeBridge.LoadCity: geçersiz harita.");
                return false;
            }
            if (!CanLoadMap("LoadCity")) return false;
            CurrentCity = map;
            CurrentSite = site;
            ReplaceMapData(MapData.FromCity(map, new int2(site.x, site.y), seed));
            Send(GameCommandType.LoadMap);
            return true;
        }

        /// <summary>MapSelect only: plays on the old empty battlefield. Returns false (and logs why) otherwise.</summary>
        public static bool LoadEmptyMap()
        {
            if (!CanLoadMap("LoadEmptyMap")) return false;
            CurrentCity = null;
            ReplaceMapData(new MapData());
            Send(GameCommandType.LoadMap);
            return true;
        }

        private static bool CanLoadMap(string caller)
        {
            if (!IsReady)
            {
                Debug.LogWarning($"HordeBridge.{caller}: simülasyon hazır değil.");
                return false;
            }
            Sync();
            var phase = Game.Phase;
            if (phase != GamePhase.MapSelect)
            {
                Debug.LogWarning($"HordeBridge.{caller}: yalnız harita seçiminde çağrılabilir (faz: {phase}).");
                return false;
            }
            return true;
        }

        /// <summary>Back to the map selection (from Preparation / Victory / Defeat).</summary>
        public static void ChangeMap()
        {
            CityDefensePlanner.LastPlan = null;
            Send(GameCommandType.ChangeMap);
        }

        private static void ReplaceMapData(MapData data)
        {
            CityDefensePlanner.LastPlan = null; // the next castle build plans again (or builds the old castle)
            var em = EntityManager;
            if (_mapDataQuery.IsEmpty)
            {
                var e = em.CreateEntity(typeof(MapData));
                em.SetName(e, "MapData");
            }
            var old = _mapDataQuery.GetSingleton<MapData>();
            old.DisposeArrays();
            _mapDataQuery.SetSingleton(data);
        }

        public static void SetUpgrades(HordeUpgrades upgrades)
        {
            if (!EnsureQueries() || _upgradesQuery.IsEmpty) return;
            Sync();
            _upgradesQuery.SetSingleton(upgrades);
        }

        public static void MarkResultBanked()
        {
            if (!IsReady) return;
            Sync();
            var game = Game;
            game.ResultBanked = 1;
            _gameQuery.SetSingleton(game);
        }

        /// <summary>Removes every horde unit (Preparation only; ResetSpawnPoint brings them back).</summary>
        public static void ClearHorde()
        {
            if (!EnsureQueries()) return;
            Sync();
            var g = _gameQuery.GetSingleton<GameState>();
            g.RequestClearUnits = 1;
            _gameQuery.SetSingleton(g);
        }

        public static void SetCorpseRamps(bool enabled)
        {
            if (!EnsureQueries() || _configQuery.IsEmpty) return;
            Sync();
            var cfg = _configQuery.GetSingleton<GameConfig>();
            cfg.EnableCorpseRamps = (byte)(enabled ? 1 : 0);
            _configQuery.SetSingleton(cfg);
        }

        /// <summary>
        /// Spawn rule for SetSpawnPoint and the default point. A change during Preparation also drops the
        /// chosen point and respawns the horde at the default point, so it never stands where the rule forbids.
        /// </summary>
        public static void SetSpawnRule(SpawnRule rule)
        {
            if (!EnsureQueries() || _configQuery.IsEmpty) return;
            Sync();
            var cfg = _configQuery.GetSingleton<GameConfig>();
            if (cfg.SpawnRule == rule) return;
            cfg.SpawnRule = rule;
            _configQuery.SetSingleton(cfg);
            if (IsReady && Game.Phase == GamePhase.Preparation) Send(GameCommandType.ResetSpawnPoint);
        }

        public static Vector3 CellToWorld(float2 cell, float y = 0f) => new Vector3(cell.x, y, cell.y);
    }
}
