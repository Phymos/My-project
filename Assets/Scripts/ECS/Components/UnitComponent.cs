using Unity.Entities;
using Unity.Mathematics;

namespace HordeSimulator.ECS
{
    public struct UnitComponent : IComponentData
    {
        public float Speed;
        public byte IsAlive;
    }

    public struct UnitHealth : IComponentData
    {
        public float Value;
        public float Shield;   // Carapace ability, absorbs damage first
    }

    /// <summary>Timed buffs / debuffs. Plain fields, so no structural changes when abilities hit.</summary>
    public struct UnitModifiers : IComponentData
    {
        public float FrenzyTime;   // speed x2 while > 0
        public float SlowTime;     // speed x0.5 while > 0 (boiling oil)
        public float DecoyTime;    // follows GameState.DecoyTarget while > 0
        public uint Seed;          // per-unit random (decoy selection, jitter)
    }

    /// <summary>Written by the movement job each frame.</summary>
    public struct UnitState : IComponentData
    {
        public int Cell;           // grid index the unit stands in
        public int AttackCell;     // obstacle cell it is pushing into, -1 if none
        public float2 Velocity;    // world units / s on the ground plane (inertia: pushes ease in and out)
    }
}
