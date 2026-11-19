using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace HordeSimulator.ECS
{
    /// <summary>
    /// Decides which part of the city the coming wave plays on (runs when a castle build is requested,
    /// i.e. at the start of every wave). The window grows each wave and stays centered on the full map;
    /// grid coordinates == world coordinates (GridOrigin 0), so the castle offset and the target cell
    /// are recomputed for the new window. On a size change GridSettings and BattlefieldData are resized.
    /// Without a city (no MapData / HasCity 0) the baked GridSettings are used unchanged (old game).
    /// Main-thread, non-Burst: runs once per wave.
    /// </summary>
    [UpdateInGroup(typeof(HordeSimulationGroup))]
    [UpdateAfter(typeof(GameFlowSystem))]
    [UpdateBefore(typeof(CastleBuildSystem))]
    public partial struct MapBuildSystem : ISystem
    {
        private int2 _bakedSize;
        private int2 _bakedTarget;
        private byte _hasBaked;

        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<GameState>();
            state.RequireForUpdate<GameConfig>();
            state.RequireForUpdate<GridSettingsComponent>();
            state.RequireForUpdate<BattlefieldData>();
            state.RequireForUpdate<MapState>();
        }

        public void OnUpdate(ref SystemState state)
        {
            var grid = SystemAPI.GetSingleton<GridSettingsComponent>();
            if (_hasBaked == 0)
            {
                // first look at the grid is before any city resized it: remember the baked battlefield
                _bakedSize = new int2(grid.GridWidth, grid.GridHeight);
                _bakedTarget = grid.TargetCell;
                _hasBaked = 1;
            }

            var game = SystemAPI.GetSingleton<GameState>();
            if (game.RequestCastleBuild == 0) return;

            var config = SystemAPI.GetSingleton<GameConfig>();
            MapData map = SystemAPI.TryGetSingleton(out MapData found) ? found : default;
            bool city = HasCity(map);

            int2 size, target, windowMin, offset;
            if (city)
            {
                int window = WindowSize(config, math.max(1, game.Wave), map.Size);
                windowMin = new int2((map.Size - window) / 2);
                size = new int2(window);
                target = map.SiteCenter - windowMin;
                offset = target - CastleLayout.CitadelCenter;
            }
            else
            {
                size = _bakedSize;
                target = _bakedTarget;
                windowMin = int2.zero;
                offset = int2.zero;
            }

            // BattlefieldData arrays may be freed below: no job may still use them
            state.EntityManager.CompleteAllTrackedJobs();
            var battlefield = SystemAPI.GetSingletonRW<BattlefieldData>();
            state.CompleteDependency();

            bool resized = grid.GridWidth != size.x || grid.GridHeight != size.y ||
                           battlefield.ValueRO.Width != size.x || battlefield.ValueRO.Height != size.y;
            if (resized)
            {
                battlefield.ValueRW.Dispose();
                battlefield.ValueRW.Allocate(size.x, size.y);
            }

            grid.GridWidth = size.x;
            grid.GridHeight = size.y;
            grid.TargetCell = target;
            grid.GridOrigin = float3.zero; // grid == world coordinates; the city view shifts instead
            SystemAPI.SetSingleton(grid);

            var mapState = SystemAPI.GetSingletonRW<MapState>();
            var old = mapState.ValueRO;
            byte hasCity = (byte)(city ? 1 : 0);
            bool changed = resized || game.NewRun == 1 || old.HasCity != hasCity || old.WindowSize != size.x ||
                           math.any(old.WindowMin != windowMin) || math.any(old.CastleOffset != offset);

            mapState.ValueRW.WindowMin = windowMin;
            mapState.ValueRW.WindowSize = size.x;
            mapState.ValueRW.CastleOffset = offset;
            mapState.ValueRW.HasCity = hasCity;
            if (changed) mapState.ValueRW.Version++;
        }

        public void OnDestroy(ref SystemState state)
        {
            var em = state.EntityManager;
            var query = em.CreateEntityQuery(ComponentType.ReadWrite<MapData>());
            if (!query.IsEmpty)
            {
                em.CompleteAllTrackedJobs();
                var entities = query.ToEntityArray(Allocator.Temp);
                for (int i = 0; i < entities.Length; i++)
                {
                    var data = em.GetComponentData<MapData>(entities[i]);
                    if (data.Cells.IsCreated) data.Cells.Dispose();
                    em.SetComponentData(entities[i], new MapData());
                }
                entities.Dispose();
            }
            query.Dispose();
        }

        public static bool HasCity(in MapData map)
        {
            return map.HasCity == 1 && map.Size > 0 && map.Cells.IsCreated && map.Cells.Length == map.Size * map.Size;
        }

        /// <summary>Window (cells) for a wave: Start + Growth·(wave−1), capped by Max and the map size.</summary>
        public static int WindowSize(in GameConfig config, int wave, int mapSize)
        {
            var d = GameConfig.Default;
            int start = config.MapWindowStart > 0 ? config.MapWindowStart : d.MapWindowStart;
            int growth = config.MapWindowGrowth >= 0 ? config.MapWindowGrowth : d.MapWindowGrowth;
            int max = config.MapWindowMax > 0 ? config.MapWindowMax : d.MapWindowMax;
            int window = start + growth * math.max(0, wave - 1);
            return math.max(1, math.min(math.min(window, max), mapSize));
        }
    }
}
