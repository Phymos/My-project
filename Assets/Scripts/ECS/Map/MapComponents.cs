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
        public int Size;
        /// <summary>Citadel center cell in full-map coordinates (the defense site).</summary>
        public int2 SiteCenter;
        public byte HasCity;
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
