using System.Collections.Generic;
using UnityEngine;

namespace HordeSimulator.Map
{
    public enum CellType : byte { Ground = 0, Road = 1, Green = 2, Water = 3, Building = 4, Bridge = 5 }

    public static class CellTypes
    {
        public static bool IsWalkable(CellType t)
        {
            return t == CellType.Ground || t == CellType.Road || t == CellType.Green || t == CellType.Bridge;
        }
    }

    /// <summary>Kare hücre ızgarası. Hücre (0,0) güneybatı köşesidir; x doğuya, z kuzeye artar.</summary>
    public class CityMap
    {
        public int Size;
        public float MetersPerCell;
        public double CenterLat, CenterLon;
        public byte[] Cells;
        /// <summary>Hücredeki binanın Buildings indeksi, yoksa -1.</summary>
        public int[] BuildingByCell;
        public List<BuildingInfo> Buildings = new List<BuildingInfo>();
        /// <summary>
        /// Optional fine terrain for drawing only (Size·DetailScale squared, same CellType bytes), so roads
        /// and water edges look smooth. Null when not rasterized (tests); views fall back to <see cref="Cells"/>.
        /// </summary>
        public byte[] Detail;
        public int DetailScale;

        /// <summary>
        /// Siege layer (medieval warfare): per cell the <see cref="Fortification"/> standing there (0 = none),
        /// drawn from the OSM wall / tower / gate outlines at full thickness (no alley inset, so a city wall
        /// is one unbroken line), and which <see cref="Forts"/> entry it belongs to (-1 = none). The ordinary
        /// <see cref="Cells"/> are not changed by it. Null for cell-only rasters.
        /// </summary>
        public byte[] Fort;
        public int[] FortId;
        public List<FortInfo> Forts = new List<FortInfo>();

        public CityMap(int size, float metersPerCell, double centerLat, double centerLon)
        {
            Size = size;
            MetersPerCell = metersPerCell;
            CenterLat = centerLat;
            CenterLon = centerLon;
            Cells = new byte[size * size];
            BuildingByCell = new int[size * size];
            for (int i = 0; i < BuildingByCell.Length; i++) BuildingByCell[i] = -1;
        }

        public int Index(int x, int z) { return z * Size + x; }

        public bool InBounds(int x, int z) { return x >= 0 && z >= 0 && x < Size && z < Size; }

        /// <summary>Harita dışı hücreler Water sayılır (yürünemez).</summary>
        public CellType Get(int x, int z)
        {
            return InBounds(x, z) ? (CellType)Cells[z * Size + x] : CellType.Water;
        }
    }
}
