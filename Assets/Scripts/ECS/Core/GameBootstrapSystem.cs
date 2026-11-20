using Unity.Entities;
using Unity.Mathematics;

namespace HordeSimulator.ECS
{
    /// <summary>
    /// Creates the runtime singletons (Game, Castle, BattlefieldData, config) once the
    /// SubScene's GridSettings is available. Nothing has to be placed in the scene for
    /// the gameplay modules to work; authoring components can still override config.
    /// </summary>
    [UpdateInGroup(typeof(InitializationSystemGroup))]
    public partial struct GameBootstrapSystem : ISystem
    {
        private Entity _battlefieldEntity;

        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<GridSettingsComponent>();
        }

        public void OnUpdate(ref SystemState state)
        {
            var em = state.EntityManager;
            var grid = SystemAPI.GetSingleton<GridSettingsComponent>();

            if (!SystemAPI.HasSingleton<GameConfig>())
            {
                var e = em.CreateEntity(typeof(GameConfig));
                em.SetName(e, "GameConfig");
                em.SetComponentData(e, GameConfig.Default);
            }

            if (!SystemAPI.HasSingleton<HordeUpgrades>())
            {
                var e = em.CreateEntity(typeof(HordeUpgrades));
                em.SetName(e, "HordeUpgrades");
                em.SetComponentData(e, HordeUpgrades.Default);
            }

            if (!SystemAPI.HasSingleton<BattlefieldData>())
            {
                var data = new BattlefieldData();
                data.Allocate(grid.GridWidth, grid.GridHeight);
                _battlefieldEntity = em.CreateEntity(typeof(BattlefieldData));
                em.SetName(_battlefieldEntity, "Battlefield");
                em.SetComponentData(_battlefieldEntity, data);
            }

            if (!SystemAPI.HasSingleton<GameState>())
            {
                var e = em.CreateEntity(typeof(GameTag), typeof(GameState));
                em.SetName(e, "Game");
                em.SetComponentData(e, new GameState { Phase = GamePhase.Boot, Wave = 1, Run = 0 });
                em.AddBuffer<GameCommand>(e);
                em.AddBuffer<AbilityRequest>(e);
                em.AddBuffer<FxEvent>(e);
                em.AddBuffer<SpawnPaintCell>(e);
                var charges = em.AddBuffer<AbilityCharge>(e);
                AbilityCatalog.FillDefaultCharges(charges);
            }

            if (!SystemAPI.HasSingleton<MapState>())
            {
                var e = em.CreateEntity(typeof(MapState));
                em.SetName(e, "MapState");
                em.SetComponentData(e, new MapState
                {
                    WindowSize = grid.GridWidth,
                    WindowMin = int2.zero,
                    CastleOffset = int2.zero
                });
            }

            if (!SystemAPI.HasSingleton<CastleState>())
            {
                var e = em.CreateEntity(typeof(CastleTag), typeof(CastleState), typeof(CastleMemory));
                em.SetName(e, "Castle");
                em.AddBuffer<WallSegment>(e);
                em.AddBuffer<SegmentCell>(e);
                em.AddBuffer<TowerElement>(e);
                em.AddBuffer<DamageZone>(e);
                em.AddBuffer<PendingStrike>(e);
                em.AddBuffer<DefenderElement>(e);
                em.AddBuffer<DefenseCharge>(e);
                em.SetComponentData(e, new CastleState { CitadelSegment = -1 });
                em.SetComponentData(e, new CastleMemory { BreachesBySide = int4.zero });
            }

            state.Enabled = false;
        }

        public void OnDestroy(ref SystemState state)
        {
            if (_battlefieldEntity != Entity.Null &&
                state.EntityManager.Exists(_battlefieldEntity) &&
                state.EntityManager.HasComponent<BattlefieldData>(_battlefieldEntity))
            {
                state.EntityManager.CompleteAllTrackedJobs();
                var data = state.EntityManager.GetComponentData<BattlefieldData>(_battlefieldEntity);
                data.Dispose();
            }
        }
    }
}
