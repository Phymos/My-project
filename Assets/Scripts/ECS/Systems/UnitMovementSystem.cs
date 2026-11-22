using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace HordeSimulator.ECS
{
    /// <summary>
    /// Moves units along the flow field (or toward the decoy point), applies a cheap
    /// density-based separation, and records per-cell density and wall attackers with atomics.
    /// Units only move during the Battle phase, but density is always recorded so the
    /// presentation can show the horde in Preparation too.
    /// </summary>
    [BurstCompile]
    [UpdateInGroup(typeof(HordeSimulationGroup))]
    [UpdateAfter(typeof(SwarmAbilitySystem))]
    public partial struct UnitMovementSystem : ISystem
    {
        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<GridSettingsComponent>();
            state.RequireForUpdate<FlowFieldTagComponent>();
            state.RequireForUpdate<BattlefieldData>();
            state.RequireForUpdate<GameState>();
            state.RequireForUpdate<GameConfig>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var gridSettings = SystemAPI.GetSingleton<GridSettingsComponent>();
            var game = SystemAPI.GetSingleton<GameState>();
            var config = SystemAPI.GetSingleton<GameConfig>();
            var ffEntity = SystemAPI.GetSingletonEntity<FlowFieldTagComponent>();
            var flowBuffer = SystemAPI.GetBuffer<FlowFieldCellComponent>(ffEntity);
            if (flowBuffer.Length != gridSettings.GridWidth * gridSettings.GridHeight) return;

            // RW access orders us after every reader of last frame's grids
            var data = SystemAPI.GetSingletonRW<BattlefieldData>().ValueRW;
            state.CompleteDependency(); // arrays are read on the main thread
            data.DensityPrev.CopyFrom(data.Density);
            ClearArray(data.Density);
            ClearArray(data.Attackers);
            bool fine = data.FineDensity.IsCreated && data.FineDensity.Length == data.Density.Length * BattlefieldData.FineScale * BattlefieldData.FineScale;
            if (fine)
            {
                data.FineDensityPrev.CopyFrom(data.FineDensity);
                ClearArray(data.FineDensity);
            }

            var flowArray = new NativeArray<FlowFieldCellComponent>(flowBuffer.Length, Allocator.TempJob);
            flowBuffer.AsNativeArray().CopyTo(flowArray);

            var job = new MoveUnitsJob
            {
                FlowField = flowArray,
                DensityPrev = data.DensityPrev,
                Density = new AtomicGrid(data.Density),
                Attackers = new AtomicGrid(data.Attackers),
                GridWidth = gridSettings.GridWidth,
                GridHeight = gridSettings.GridHeight,
                CellSize = gridSettings.CellSize,
                GridOrigin = gridSettings.GridOrigin,
                DeltaTime = SystemAPI.Time.DeltaTime,
                CanMove = (byte)(game.Phase == GamePhase.Battle ? 1 : 0),
                Separation = config.SeparationStrength,
                CrowdThreshold = 6,
                CellCapacity = config.CellCapacity,
                MaxPileHeight = 3.5f,
                LateralSpread = 0.9f,
                DecoyTarget = game.DecoyTarget,
                DecoyActive = (byte)(game.DecoyTimeLeft > 0f ? 1 : 0),
                HasFine = (byte)(fine ? 1 : 0),
                FinePrev = fine ? data.FineDensityPrev : data.DensityPrev,
                Fine = new AtomicGrid(fine ? data.FineDensity : data.Density),
                UnitPush = 0.2f,
                Inertia = 7f
            };

            state.Dependency = job.ScheduleParallel(state.Dependency);
            state.Dependency = flowArray.Dispose(state.Dependency);
        }

        private static void ClearArray(NativeArray<int> array)
        {
            unsafe
            {
                Unity.Collections.LowLevel.Unsafe.UnsafeUtility.MemClear(
                    Unity.Collections.LowLevel.Unsafe.NativeArrayUnsafeUtility.GetUnsafePtr(array),
                    (long)array.Length * sizeof(int));
            }
        }
    }

    [BurstCompile]
    public partial struct MoveUnitsJob : IJobEntity
    {
        [ReadOnly] public NativeArray<FlowFieldCellComponent> FlowField;
        [ReadOnly] [NativeDisableContainerSafetyRestriction] public NativeArray<int> DensityPrev;
        /// <summary>Speed multiplier on rubble of destroyed city structures.</summary>
        public const float RubbleSpeed = 0.6f;
        public AtomicGrid Density;
        public AtomicGrid Attackers;
        public int GridWidth;
        public int GridHeight;
        public float CellSize;
        public float3 GridOrigin;
        public float DeltaTime;
        public byte CanMove;
        public float Separation;
        public int CrowdThreshold;
        public int CellCapacity;
        public float MaxPileHeight;
        public float LateralSpread;
        public float2 DecoyTarget;
        public byte DecoyActive;
        // unit-to-unit pushing: a FineScale x finer density grid; each unit is shoved out of crowded
        // sub-cells, and velocity eases toward the wanted one so shoves ripple through a crowd
        public byte HasFine;
        [ReadOnly] [NativeDisableContainerSafetyRestriction] public NativeArray<int> FinePrev;
        public AtomicGrid Fine;
        public float UnitPush;
        public float Inertia;

        public void Execute(ref LocalTransform transform, ref UnitState unitState, ref UnitModifiers mods,
            in UnitComponent unit)
        {
            if (unit.IsAlive == 0) return;

            int2 gridPos = GridUtils.WorldToGrid(transform.Position, GridOrigin, CellSize);
            gridPos = math.clamp(gridPos, int2.zero, new int2(GridWidth - 1, GridHeight - 1));
            int cellIndex = GridUtils.GridIndex(gridPos, GridWidth);
            unitState.AttackCell = -1;

            if (CanMove == 1 && DeltaTime > 0f)
            {
                // timers
                if (mods.FrenzyTime > 0f) mods.FrenzyTime -= DeltaTime;
                if (mods.SlowTime > 0f) mods.SlowTime -= DeltaTime;
                if (mods.DecoyTime > 0f) mods.DecoyTime -= DeltaTime;

                float2 pos2 = transform.Position.xz;
                float2 dir;
                if (mods.DecoyTime > 0f && DecoyActive == 1)
                {
                    float2 toDecoy = DecoyTarget - pos2;
                    dir = math.lengthsq(toDecoy) > 1f ? math.normalize(toDecoy) : float2.zero;
                }
                else
                {
                    dir = FlowField[cellIndex].Direction;

                    // wall contact: a unit touching a breakable wall that is on its way (lower
                    // distance) hits that wall right here instead of queueing toward the single
                    // cheapest crossing. This spreads the assault along the whole wall face.
                    float ownDist = FlowField[cellIndex].Distance;
                    int2 best = int2.zero;
                    float bestDist = ownDist;
                    for (int n = 0; n < 4; n++)
                    {
                        int2 off = n == 0 ? new int2(1, 0) : n == 1 ? new int2(-1, 0) : n == 2 ? new int2(0, 1) : new int2(0, -1);
                        int2 nc = gridPos + off;
                        if (!GridUtils.IsInBounds(nc, GridWidth, GridHeight)) continue;
                        var c = FlowField[GridUtils.GridIndex(nc, GridWidth)];
                        bool attackable = c.IsWalkable == 0 && (c.WallCost > 0f || c.IsTarget == 1);
                        if (attackable && c.Distance < bestDist)
                        {
                            bestDist = c.Distance;
                            best = off;
                        }
                    }
                    if (best.x != 0 || best.y != 0) dir = new float2(best.x, best.y);
                }

                // separation: slide away from crowded neighbour cells (last frame's density)
                int dl = Sample(gridPos.x - 1, gridPos.y);
                int dr = Sample(gridPos.x + 1, gridPos.y);
                int dd = Sample(gridPos.x, gridPos.y - 1);
                int du = Sample(gridPos.x, gridPos.y + 1);
                float2 gradient = new float2(dr - dl, du - dd);
                float2 push = -gradient * (Separation / 8f);
                float pushLen = math.length(push);
                if (pushLen > 0.8f) push *= 0.8f / pushLen;

                // crowd spreading: in a packed cell the gradient is ~0, so every unit gets a fixed
                // preferred side and slides along the obstacle / flow front instead of stacking
                int own = DensityPrev[cellIndex];
                if (own > CrowdThreshold && math.lengthsq(dir) > 0.01f)
                {
                    // slide toward the emptier side; seed only breaks ties
                    float2 perp = new float2(-dir.y, dir.x);
                    float g = math.dot(gradient, perp);
                    float side = g > 1f ? -1f : g < -1f ? 1f : ((mods.Seed & 1u) == 0u ? 1f : -1f);
                    // the lateral spread replaces the (capped) gradient push along that axis
                    push -= perp * math.dot(push, perp);
                    push += perp * (side * math.saturate((own - CrowdThreshold) / 12f) * LateralSpread);
                }

                // pushing: shoved away from the neighbours in the surrounding sub-cells (personal space)
                float2 shove = HasFine == 1 ? Shove(pos2, mods.Seed) : float2.zero;

                float2 moveDir = dir + push + shove;
                float len = math.length(moveDir);
                if (len > 0.0001f) moveDir /= math.max(len, 1f);
                else moveDir = float2.zero;

                float speed = unit.Speed;
                if (mods.FrenzyTime > 0f) speed *= 2f;
                if (mods.SlowTime > 0f) speed *= 0.5f;
                if (cellIndex >= 0 && cellIndex < FlowField.Length && FlowField[cellIndex].Rubble == 1) speed *= RubbleSpeed;
                float2 vel = unitState.Velocity;
                vel += (moveDir * speed - vel) * math.saturate(DeltaTime * Inertia);

                // pushing into a wall = attacking it (by the wanted step, not the eased velocity: a unit
                // stopped by the wall keeps attacking it even though it no longer moves)
                int blocked = BlockingCell(pos2 + moveDir * speed * DeltaTime);
                if (blocked >= 0 && (FlowField[blocked].WallCost > 0f || FlowField[blocked].IsTarget == 1))
                    unitState.AttackCell = blocked;

                if (math.lengthsq(vel) > 1e-8f)
                {
                    float2 from = pos2;
                    float2 step = vel * DeltaTime;
                    float2 next = pos2 + step;

                    if (CanStand(next, cellIndex))
                    {
                        pos2 = next;
                    }
                    else
                    {
                        // wall or packed cell ahead: try sliding along one axis
                        float2 slideX = new float2(next.x, pos2.y);
                        float2 slideZ = new float2(pos2.x, next.y);
                        if (math.abs(step.x) > math.abs(step.y))
                        {
                            if (CanStand(slideX, cellIndex)) pos2 = slideX;
                            else if (CanStand(slideZ, cellIndex)) pos2 = slideZ;
                        }
                        else
                        {
                            if (CanStand(slideZ, cellIndex)) pos2 = slideZ;
                            else if (CanStand(slideX, cellIndex)) pos2 = slideX;
                        }
                    }

                    float maxX = GridOrigin.x + GridWidth * CellSize - 0.01f;
                    float maxZ = GridOrigin.z + GridHeight * CellSize - 0.01f;
                    pos2.x = math.clamp(pos2.x, GridOrigin.x, maxX);
                    pos2.y = math.clamp(pos2.y, GridOrigin.z, maxZ);
                    transform.Position = new float3(pos2.x, transform.Position.y, pos2.y);
                    vel = (pos2 - from) / DeltaTime; // blocked or slid: keep only what really happened

                    gridPos = GridUtils.WorldToGrid(transform.Position, GridOrigin, CellSize);
                    gridPos = math.clamp(gridPos, int2.zero, new int2(GridWidth - 1, GridHeight - 1));
                    cellIndex = GridUtils.GridIndex(gridPos, GridWidth);
                }
                unitState.Velocity = vel;
            }

            // living pile: units in a packed cell climb on top of each other, so a crowd pressed
            // against a wall reads as a mound rising up the wall (the game's visual hook)
            int packed = DensityPrev[cellIndex];
            float rank = (math.hash(new uint2(mods.Seed, 77u)) & 0xFFFF) / 65535f;
            float targetY = 0.25f + math.min(math.max(packed - CellCapacity, 0) / 30f, MaxPileHeight) * rank;
            float y = transform.Position.y;
            y += (targetY - y) * math.saturate(DeltaTime * 3f);
            transform.Position = new float3(transform.Position.x, y, transform.Position.z);

            unitState.Cell = cellIndex;
            Density.Increment(cellIndex);
            if (HasFine == 1) Fine.Increment(FineIndex(transform.Position.xz));
            if (unitState.AttackCell >= 0) Attackers.Increment(unitState.AttackCell);
        }

        private int FineIndex(float2 p)
        {
            int fw = GridWidth * BattlefieldData.FineScale, fh = GridHeight * BattlefieldData.FineScale;
            int2 f = (int2)math.floor((p - GridOrigin.xz) / CellSize * BattlefieldData.FineScale);
            f = math.clamp(f, int2.zero, new int2(fw - 1, fh - 1));
            return f.y * fw + f.x;
        }

        private int FineSample(int2 f)
        {
            int fw = GridWidth * BattlefieldData.FineScale, fh = GridHeight * BattlefieldData.FineScale;
            if (f.x < 0 || f.y < 0 || f.x >= fw || f.y >= fh) return 3;
            int cell = (f.y / BattlefieldData.FineScale) * GridWidth + f.x / BattlefieldData.FineScale;
            return FlowField[cell].IsWalkable == 0 ? 3 : FinePrev[f.y * fw + f.x];
        }

        /// <summary>
        /// Away from fuller sub-cells (last frame's counts). In an evenly packed spot the gradient is ~0, so a
        /// unit sharing its sub-cell drifts a little in its own random direction until it finds room.
        /// </summary>
        private float2 Shove(float2 p, uint seed)
        {
            int2 f = (int2)math.floor((p - GridOrigin.xz) / CellSize * BattlefieldData.FineScale);
            float2 grad = new float2(FineSample(f + new int2(1, 0)) - FineSample(f - new int2(1, 0)),
                                     FineSample(f + new int2(0, 1)) - FineSample(f - new int2(0, 1)));
            float2 shove = -grad * UnitPush;
            int own = FineSample(f);
            if (own >= 2)
            {
                float a = (math.hash(new uint2(seed, 911u)) & 0xFFFF) / 65535f * 6.2831853f;
                shove += new float2(math.cos(a), math.sin(a)) * (0.3f * math.saturate((own - 1) / 4f));
            }
            float l = math.length(shove);
            return l > 0.9f ? shove * (0.9f / l) : shove;
        }

        private int Sample(int x, int z)
        {
            if (x < 0 || z < 0 || x >= GridWidth || z >= GridHeight) return 0;
            int idx = z * GridWidth + x;
            // obstacles push like a full cell so units don't hug walls they are not attacking
            return FlowField[idx].IsWalkable == 0 ? 6 : DensityPrev[idx];
        }

        /// <summary>
        /// Walkable and not over-crowded. Entering a cell above CellCapacity is only allowed when
        /// it is emptier than the cell we leave, so crowds drain from dense to sparse like a fluid.
        /// </summary>
        private bool CanStand(float2 p, int fromIdx)
        {
            int2 g = GridUtils.WorldToGrid(new float3(p.x, 0f, p.y), GridOrigin, CellSize);
            if (!GridUtils.IsInBounds(g, GridWidth, GridHeight)) return false;
            int idx = GridUtils.GridIndex(g, GridWidth);
            if (FlowField[idx].IsWalkable == 0) return false;
            if (idx == fromIdx) return true;
            int d = DensityPrev[idx];
            return d < CellCapacity || d < DensityPrev[fromIdx];
        }

        /// <summary>Returns the blocking cell index at a world position, or -1 if walkable.</summary>
        private int BlockingCell(float2 p)
        {
            int2 g = GridUtils.WorldToGrid(new float3(p.x, 0f, p.y), GridOrigin, CellSize);
            if (!GridUtils.IsInBounds(g, GridWidth, GridHeight)) return -1;
            int idx = GridUtils.GridIndex(g, GridWidth);
            return FlowField[idx].IsWalkable == 0 ? idx : -1;
        }
    }
}
