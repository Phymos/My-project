using Unity.Entities;
using UnityEngine;

namespace HordeSimulator.ECS
{
    /// <summary>
    /// Authoring component for a unit prefab.
    /// Attach to the unit prefab GameObject in a SubScene.
    /// The GameObject should also have a MeshFilter + MeshRenderer
    /// (or just a quad) for Entities Graphics to pick up.
    /// UnitSpawnSystem also adds any missing runtime components to the prefab entity,
    /// so an old baked prefab keeps working.
    /// </summary>
    public class UnitAuthoring : MonoBehaviour
    {
        [Header("Default Values")]
        public float defaultSpeed = 3f;
        public float defaultHealth = 10f;

        public class Baker : Unity.Entities.Baker<UnitAuthoring>
        {
            public override void Bake(UnitAuthoring authoring)
            {
                var entity = GetEntity(TransformUsageFlags.Dynamic);

                AddComponent(entity, new UnitComponent
                {
                    Speed = authoring.defaultSpeed,
                    IsAlive = 1
                });
                AddComponent(entity, new UnitHealth { Value = authoring.defaultHealth });
                AddComponent(entity, new UnitModifiers());
                AddComponent(entity, new UnitState { Cell = 0, AttackCell = -1 });
            }
        }
    }
}
