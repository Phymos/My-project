using Unity.Entities;
using Unity.Mathematics;

namespace HordeSimulator.ECS
{
    /// <summary>
    /// (Re)builds the castle when GameState.RequestCastleBuild is set (start of every wave).
    /// Writes segments, towers and commander charges, stamps the grid and dirties the flow field.
    /// </summary>
    [UpdateInGroup(typeof(HordeSimulationGroup))]
    [UpdateAfter(typeof(GameFlowSystem))]
    public partial struct CastleBuildSystem : ISystem
    {
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<GameState>();
            state.RequireForUpdate<CastleState>();
            state.RequireForUpdate<BattlefieldData>();
            state.RequireForUpdate<GameConfig>();
            state.RequireForUpdate<GridSettingsComponent>();
            state.RequireForUpdate<FlowFieldTagComponent>();
        }

        public void OnUpdate(ref SystemState state)
        {
            var game = SystemAPI.GetSingletonRW<GameState>();
            if (game.ValueRO.RequestCastleBuild == 0) return;

            var config = SystemAPI.GetSingleton<GameConfig>();
            var grid = SystemAPI.GetSingleton<GridSettingsComponent>();
            var battlefield = SystemAPI.GetSingletonRW<BattlefieldData>();
            state.CompleteDependency(); // arrays are read on the main thread
            var castleEntity = SystemAPI.GetSingletonEntity<CastleTag>();
            var castle = SystemAPI.GetComponentRW<CastleState>(castleEntity);
            var memory = SystemAPI.GetComponentRW<CastleMemory>(castleEntity);

            if (game.ValueRO.NewRun == 1)
            {
                memory.ValueRW.BreachesBySide = int4.zero;
                game.ValueRW.NewRun = 0;
            }

            var segments = SystemAPI.GetBuffer<WallSegment>(castleEntity);
            var towers = SystemAPI.GetBuffer<TowerElement>(castleEntity);

            var ctx = new CastleLayout.Context
            {
                Config = config,
                Wave = math.max(1, game.ValueRO.Wave),
                Breaches = memory.ValueRO.BreachesBySide
            };
            CastleLayout.Build(ctx, segments, towers, out int citadel);
            CastleLayout.FillDefenseCharges(ctx.Wave, SystemAPI.GetBuffer<DefenseCharge>(castleEntity));

            SystemAPI.GetBuffer<DamageZone>(castleEntity).Clear();
            SystemAPI.GetBuffer<PendingStrike>(castleEntity).Clear();
            SystemAPI.GetBuffer<DefenderElement>(castleEntity).Clear();

            // corpses from the previous siege are cleared away
            var data = battlefield.ValueRW;
            for (int i = 0; i < data.Corpses.Length; i++) data.Corpses[i] = 0;

            var ffEntity = SystemAPI.GetSingletonEntity<FlowFieldTagComponent>();
            var flow = SystemAPI.GetBuffer<FlowFieldCellComponent>(ffEntity);
            FlowFieldSystem.EnsureSized(flow, grid.GridWidth * grid.GridHeight);
            CastleLayout.StampGrid(segments, data.CellSegment, flow, grid.GridWidth, grid.GridHeight, config);

            castle.ValueRW.CitadelSegment = citadel;
            castle.ValueRW.LayoutVersion++;
            castle.ValueRW.SegmentsDestroyed = 0;
            castle.ValueRW.CostsDirty = 0;
            castle.ValueRW.FlowRefreshTimer = 0f;
            castle.ValueRW.ThinkTimer = 0f;
            castle.ValueRW.LastActionTime = -100f;
            castle.ValueRW.HottestSegment = -1;

            game.ValueRW.CitadelDestroyed = 0;
            game.ValueRW.RequestCastleBuild = 0;

            // structural change last: it invalidates the RefRW / buffer handles above
            if (!state.EntityManager.HasComponent<FlowFieldDirtyTag>(ffEntity))
                state.EntityManager.AddComponent<FlowFieldDirtyTag>(ffEntity);
        }
    }
}
