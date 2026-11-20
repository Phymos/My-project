using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace HordeSimulator.ECS
{
    /// <summary>
    /// The full downloaded city (Size x Size cells, <see cref="HordeSimulator.Map.CellType"/> bytes,
    /// cell (0,0) south-west). Created / replaced by <c>HordeBridge.LoadCity</c> (or a test).
    /// <see cref="Cells"/> is Persistent: whoever replaces it disposes the old array, and
    /// <see cref="MapBuildSystem"/> disposes the current one when the world goes away.
    /// HasCity == 0 (or no MapData at all) means the old empty battlefield.
    /// </summary>
    public struct MapData : IComponentData
    {
        public NativeArray<byte> Cells;
        /// <summary>Building id per full-map cell (-1 = none), same layout as Cells. May be empty (no defense planning).</summary>
        public NativeArray<int> BuildingIds;
        /// <summary>Height in meters per building id.</summary>
        public NativeArray<float> BuildingHeights;
        public int Size;
        /// <summary>Defense AI seed for this map (0 = always the best plan). Run n plays CityDefensePlanner.RunSeed(Seed, n).</summary>
        public int Seed;
        /// <summary>Runs started on this map so far (CastleBuildSystem increments it at every new run).</summary>
        public int RunsOnMap;
        /// <summary>Citadel center cell in full-map coordinates (the defense site).</summary>
        public int2 SiteCenter;
        public byte HasCity;

        /// <summary>Copies a rasterized city into Persistent arrays (caller owns them, see <see cref="DisposeArrays"/>).</summary>
        public static MapData FromCity(HordeSimulator.Map.CityMap city, int2 site, int seed = 0)
        {
            int n = city.Size * city.Size;
            int count = city.Buildings != null ? city.Buildings.Count : 0;
            var heights = new NativeArray<float>(math.max(1, count), Allocator.Persistent);
            for (int i = 0; i < count; i++) heights[i] = city.Buildings[i].HeightMeters;
            var ids = new NativeArray<int>(n, Allocator.Persistent);
            for (int i = 0; i < n; i++)
                ids[i] = city.BuildingByCell != null && i < city.BuildingByCell.Length ? city.BuildingByCell[i] : -1;
            return new MapData
            {
                Cells = new NativeArray<byte>(city.Cells, Allocator.Persistent),
                BuildingIds = ids,
                BuildingHeights = heights,
                Size = city.Size,
                Seed = seed,
                SiteCenter = site,
                HasCity = 1
            };
        }

        public void DisposeArrays()
        {
            if (Cells.IsCreated) Cells.Dispose();
            if (BuildingIds.IsCreated) BuildingIds.Dispose();
            if (BuildingHeights.IsCreated) BuildingHeights.Dispose();
        }
    }

    /// <summary>
    /// Which part of the city the current wave plays on. Written by <see cref="MapBuildSystem"/>.
    /// Grid (== world) cell (x,z) is full-map cell WindowMin + (x,z).
    /// </summary>
    public struct MapState : IComponentData
    {
        public int2 WindowMin;
        public int WindowSize;
        /// <summary>Added to the 100x100 castle layout so the citadel center lands on the site.</summary>
        public int2 CastleOffset;
        /// <summary>Incremented whenever the window, its offset or the map changes (views rebuild).</summary>
        public int Version;
        public byte HasCity;
    }
}
