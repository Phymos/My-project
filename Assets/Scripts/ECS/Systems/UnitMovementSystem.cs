using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace HordeSimulator.ECS
{
    /// <summary>
    /// Moves all alive units along the flow field every frame.
    /// Uses IJobEntity for parallel Burst-compiled processing.
    /// </summary>
    [BurstCompile]
    [UpdateAfter(typeof(FlowFieldSystem))]
    public partial struct UnitMovementSystem : ISystem
    {
        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<GridSettingsComponent>();
            state.RequireForUpdate<FlowFieldTagComponent>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var gridSettings = SystemAPI.GetSingleton<GridSettingsComponent>();
            var ffEntity = SystemAPI.GetSingletonEntity<FlowFieldTagComponent>();
            var flowBuffer = SystemAPI.GetBuffer<FlowFieldCellComponent>(ffEntity);

            // Copy buffer to NativeArray for parallel job access (read-only)
            var flowArray = new NativeArray<FlowFieldCellComponent>(
                flowBuffer.Length, Allocator.TempJob);
            flowBuffer.AsNativeArray().CopyTo(flowArray);

            float dt = SystemAPI.Time.DeltaTime;

            var job = new MoveUnitsJob
            {
                FlowField = flowArray,
                GridWidth = gridSettings.GridWidth,
                GridHeight = gridSettings.GridHeight,
                CellSize = gridSettings.CellSize,
                GridOrigin = gridSettings.GridOrigin,
                DeltaTime = dt
            };

            state.Dependency = job.ScheduleParallel(state.Dependency);
            state.Dependency = flowArray.Dispose(state.Dependency);
        }
    }

    [BurstCompile]
    public partial struct MoveUnitsJob : IJobEntity
    {
        [ReadOnly] public NativeArray<FlowFieldCellComponent> FlowField;
        public int GridWidth;
        public int GridHeight;
        public float CellSize;
        public float3 GridOrigin;
        public float DeltaTime;

        public void Execute(ref LocalTransform transform, in UnitComponent unit)
        {
            if (unit.IsAlive == 0)
                return;

            // Get current grid cell
            int2 gridPos = GridUtils.WorldToGrid(transform.Position, GridOrigin, CellSize);

            if (!GridUtils.IsInBounds(gridPos, GridWidth, GridHeight))
                return;

            int cellIndex = GridUtils.GridIndex(gridPos, GridWidth);

            if (cellIndex < 0 || cellIndex >= FlowField.Length)
                return;

            var cell = FlowField[cellIndex];

            if (cell.IsWalkable == 0)
                return;

            // Move along flow direction (XZ plane)
            float2 dir = cell.Direction;
            float3 movement = new float3(dir.x, 0f, dir.y) * unit.Speed * DeltaTime;
            transform.Position += movement;
        }
    }
}
