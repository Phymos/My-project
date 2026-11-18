using Unity.Entities;
using UnityEngine;

namespace HordeSimulator.ECS
{
    /// <summary>
    /// Authoring component for a unit prefab.
    /// Attach to the unit prefab GameObject in a SubScene.
    /// The GameObject should also have a MeshFilter + MeshRenderer
    /// (or just a quad) for Entities Graphics to pick up.
    /// </summary>
    public class UnitAuthoring : MonoBehaviour
    {
        [Header("Default Values")]
        public float defaultSpeed = 3f;

        public class Baker : Baker<UnitAuthoring>
        {
            public override void Bake(UnitAuthoring authoring)
            {
                var entity = GetEntity(TransformUsageFlags.Dynamic);

                AddComponent(entity, new UnitComponent
                {
                    Speed = authoring.defaultSpeed,
                    IsAlive = 1
                });
            }
        }
    }
}
