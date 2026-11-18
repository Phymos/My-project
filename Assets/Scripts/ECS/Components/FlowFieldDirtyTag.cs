using Unity.Entities;

namespace HordeSimulator.ECS
{
    /// <summary>
    /// Add this tag to the flow field entity to trigger a recalculation.
    /// The FlowFieldSystem removes it after computing.
    /// </summary>
    public struct FlowFieldDirtyTag : IComponentData { }
}
