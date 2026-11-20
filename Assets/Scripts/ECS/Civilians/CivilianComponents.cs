using Unity.Collections;
using Unity.Entities;

namespace HordeSimulator.ECS
{
    /// <summary>Marks a civilian (city maps only). Civilians flee to the shelters; the horde hunts them.</summary>
    public struct CivilianTag : IComponentData { }

    public enum CivilianMode : byte
    {
        Waiting = 0,   // before the siege / until its reaction delay passed
        Fleeing = 1,   // running to the nearest shelter along the civilian flow field
        Panic = 2      // no shelter reachable: stays put
    }

    public struct Civilian : IComponentData
    {
        public float Speed;
        public float Delay;        // battle seconds before it starts running
        public CivilianMode Mode;
        public uint Seed;
    }

    /// <summary>
    /// Escape field for civilians (window grid, recomputed when the castle is rebuilt or a shelter falls).
    /// Dist = cost to the nearest shelter door (int.MaxValue = none); Target = that shelter's segment index.
    /// Civilians may pass barricades (the defense lets them in) but not buildings.
    /// </summary>
    public struct CivilianField : IComponentData
    {
        public NativeArray<int> Dist;
        public NativeArray<int> Target;
        public int Width, Height;
        public int LayoutVersion;
        public int SheltersStanding;

        public void Dispose()
        {
            if (Dist.IsCreated) Dist.Dispose();
            if (Target.IsCreated) Target.Dispose();
        }
    }
}
