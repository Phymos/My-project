using Unity.Entities;
using Unity.Transforms;

namespace HordeSimulator.ECS
{
    /// <summary>
    /// All gameplay systems run inside this group, in this order:
    /// GameFlow → CastleBuild → FlowField → UnitSpawn → SwarmAbility → UnitMovement →
    /// WallDamage → Tower → Commander → Defender → UnitDamage → CorpseRamp
    /// </summary>
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    [UpdateBefore(typeof(TransformSystemGroup))]
    public partial class HordeSimulationGroup : ComponentSystemGroup { }
}
