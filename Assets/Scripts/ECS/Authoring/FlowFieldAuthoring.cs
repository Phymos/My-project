using Unity.Entities;
using UnityEngine;

namespace HordeSimulator.ECS
{
    /// <summary>
    /// Authoring component for the flow field singleton entity.
    /// Place on a GameObject in a SubScene.
    /// Also supports marking wall cells based on child BoxColliders.
    /// </summary>
    public class FlowFieldAuthoring : MonoBehaviour
    {
        public class Baker : Unity.Entities.Baker<FlowFieldAuthoring>
        {
            public override void Bake(FlowFieldAuthoring authoring)
            {
                var entity = GetEntity(TransformUsageFlags.None);

                AddComponent<FlowFieldTagComponent>(entity);
                AddComponent<FlowFieldDirtyTag>(entity); // trigger initial calculation
                AddBuffer<FlowFieldCellComponent>(entity);
            }
        }
    }
}
