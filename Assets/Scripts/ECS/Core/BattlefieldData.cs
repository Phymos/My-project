using Unity.Collections;
using Unity.Entities;

namespace HordeSimulator.ECS
{
    /// <summary>
    /// Per-cell runtime grids shared by many systems. Arrays are Persistent and owned by
    /// <see cref="GameBootstrapSystem"/>; <see cref="MapBuildSystem"/> reallocates them when the
    /// city window changes size.
    ///
    /// Threading rule: the parallel unit jobs write with atomics (see <see cref="AtomicGrid"/>).
    /// Every system that touches these arrays must access this singleton with
    /// <c>SystemAPI.GetSingletonRW</c> so ECS orders the jobs through the component type.
    /// Main-thread readers (presentation) call <c>EntityManager.CompleteAllTrackedJobs()</c> first.
    /// </summary>
    public struct BattlefieldData : IComponentData
    {
        public int Width;
        public int Height;

        /// <summary>Units per cell, written this frame by the movement job.</summary>
        public NativeArray<int> Density;
        /// <summary>Last frame's density; read by movement (separation) and the AI.</summary>
        public NativeArray<int> DensityPrev;
        /// <summary>Units pushing into an obstacle cell (wall / citadel) this frame.</summary>
        public NativeArray<int> Attackers;
        /// <summary>Accumulated dead units per cell (corpse pile).</summary>
        public NativeArray<int> Corpses;
        /// <summary>Wall segment index occupying each cell, -1 if none.</summary>
        public NativeArray<int> CellSegment;
        /// <summary>[0] deaths this frame, [1] corpses changed flag.</summary>
        public NativeArray<int> Counters;
        /// <summary>
        /// City cell type per window cell (<see cref="HordeSimulator.Map.CellType"/>), plaza already
        /// cleared. All Ground (0) on the empty battlefield. Written by CastleBuildSystem.
        /// </summary>
        public NativeArray<byte> Terrain;

        /// <summary>Sub-cells per cell side of the fine density grid (unit-to-unit pushing).</summary>
        public const int FineScale = 3;
        /// <summary>Units per sub-cell (FineScale x finer than the grid), written this frame / last frame.</summary>
        public NativeArray<int> FineDensity;
        public NativeArray<int> FineDensityPrev;

        public bool IsCreated => Density.IsCreated;

        public void Allocate(int width, int height)
        {
            Width = width;
            Height = height;
            int n = width * height;
            Density = new NativeArray<int>(n, Allocator.Persistent);
            DensityPrev = new NativeArray<int>(n, Allocator.Persistent);
            Attackers = new NativeArray<int>(n, Allocator.Persistent);
            Corpses = new NativeArray<int>(n, Allocator.Persistent);
            CellSegment = new NativeArray<int>(n, Allocator.Persistent);
            Counters = new NativeArray<int>(4, Allocator.Persistent);
            Terrain = new NativeArray<byte>(n, Allocator.Persistent);
            FineDensity = new NativeArray<int>(n * FineScale * FineScale, Allocator.Persistent);
            FineDensityPrev = new NativeArray<int>(n * FineScale * FineScale, Allocator.Persistent);
            for (int i = 0; i < n; i++) CellSegment[i] = -1;
        }

        public void Dispose()
        {
            if (Density.IsCreated) Density.Dispose();
            if (DensityPrev.IsCreated) DensityPrev.Dispose();
            if (Attackers.IsCreated) Attackers.Dispose();
            if (Corpses.IsCreated) Corpses.Dispose();
            if (CellSegment.IsCreated) CellSegment.Dispose();
            if (Counters.IsCreated) Counters.Dispose();
            if (Terrain.IsCreated) Terrain.Dispose();
            if (FineDensity.IsCreated) FineDensity.Dispose();
            if (FineDensityPrev.IsCreated) FineDensityPrev.Dispose();
        }
    }
}
