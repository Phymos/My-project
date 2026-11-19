using Unity.Entities;
using UnityEngine;

namespace HordeSimulator.ECS
{
    /// <summary>
    /// Optional: put on a GameObject inside the SubScene to tune balance from the Inspector.
    /// Without it, GameBootstrapSystem uses <see cref="GameConfig.Default"/>.
    /// Right-click the component → "Reset To Defaults" to copy the code defaults in.
    /// </summary>
    public class GameConfigAuthoring : MonoBehaviour
    {
        public GameConfig config = GameConfig.Default;

        [ContextMenu("Reset To Defaults")]
        private void ResetToDefaults() => config = GameConfig.Default;

        private void Reset() => config = GameConfig.Default;

        public class Baker : Unity.Entities.Baker<GameConfigAuthoring>
        {
            public override void Bake(GameConfigAuthoring authoring)
            {
                var entity = GetEntity(TransformUsageFlags.None);
                AddComponent(entity, authoring.config);
            }
        }
    }
}
