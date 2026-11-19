using HordeSimulator.ECS;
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

        public static DynamicBuffer<WallSegment> Segments => EntityManager.GetBuffer<WallSegment>(CastleEntity, true);
        public static DynamicBuffer<TowerElement> Towers => EntityManager.GetBuffer<TowerElement>(CastleEntity, true);
        public static DynamicBuffer<PendingStrike> Strikes => EntityManager.GetBuffer<PendingStrike>(CastleEntity, true);
        public static DynamicBuffer<DamageZone> Zones => EntityManager.GetBuffer<DamageZone>(CastleEntity, true);
        public static DynamicBuffer<DefenderElement> Defenders => EntityManager.GetBuffer<DefenderElement>(CastleEntity, true);
        public static DynamicBuffer<DefenseCharge> DefenseCharges => EntityManager.GetBuffer<DefenseCharge>(CastleEntity, true);
        public static DynamicBuffer<AbilityCharge> Charges => EntityManager.GetBuffer<AbilityCharge>(GameEntity, true);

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

        public static void SetCorpseRamps(bool enabled)
        {
            if (!EnsureQueries() || _configQuery.IsEmpty) return;
            Sync();
            var cfg = _configQuery.GetSingleton<GameConfig>();
            cfg.EnableCorpseRamps = (byte)(enabled ? 1 : 0);
            _configQuery.SetSingleton(cfg);
        }

        public static Vector3 CellToWorld(float2 cell, float y = 0f) => new Vector3(cell.x, y, cell.y);
    }
}
