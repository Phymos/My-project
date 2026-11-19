using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace HordeSimulator.ECS
{
    /// <summary>
    /// Authoring component for spawn settings.
    /// Place on a GameObject in a SubScene.
    /// </summary>
    public class SpawnSettingsAuthoring : MonoBehaviour
    {
        [Header("Unit Count")]
        public int unitCount = 10000;

        [Header("Spawn Area (world space)")]
        public Vector3 spawnAreaMin = new Vector3(10f, 0f, 0f);
        public Vector3 spawnAreaMax = new Vector3(90f, 0f, 15f);

        [Header("Unit Prefab")]
        public GameObject unitPrefab;

        public class Baker : Unity.Entities.Baker<SpawnSettingsAuthoring>
        {
            public override void Bake(SpawnSettingsAuthoring authoring)
            {
                var entity = GetEntity(TransformUsageFlags.None);

                AddComponent(entity, new SpawnSettingsComponent
                {
                    UnitCount = authoring.unitCount,
                    SpawnAreaMin = authoring.spawnAreaMin,
                    SpawnAreaMax = authoring.spawnAreaMax,
                    UnitPrefab = authoring.unitPrefab != null
                        ? GetEntity(authoring.unitPrefab, TransformUsageFlags.Dynamic)
                        : Entity.Null,
                    HasSpawned = 0
                });
            }
        }
    }
}
