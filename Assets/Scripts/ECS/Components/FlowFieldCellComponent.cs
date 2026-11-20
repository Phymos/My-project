using Unity.Entities;
using Unity.Mathematics;

namespace HordeSimulator.ECS
{
    [InternalBufferCapacity(0)]
    public struct FlowFieldCellComponent : IBufferElementData
    {
        public float2 Direction;
        /// <summary>1 = units can stand here.</summary>
        public byte IsWalkable;
        /// <summary>1 = flow field source (citadel cells). Falls back to GridSettings.TargetCell if none.</summary>
        public byte IsTarget;
        /// <summary>
        /// &gt; 0 on non-walkable cells that can be broken (walls). The flow field "paths through"
        /// them with this extra cost, so the horde picks the cheapest wall to attack.
        /// 0 on a non-walkable cell means it is impassable rock.
        /// </summary>
        public float WallCost;
        /// <summary>1 = rubble of a destroyed city structure: walkable but slow (extra flow cost, units slowed).</summary>
        public byte Rubble;
        /// <summary>Distance-to-target from the last flow field pass (debug / AI).</summary>
        public float Distance;
    }
}
