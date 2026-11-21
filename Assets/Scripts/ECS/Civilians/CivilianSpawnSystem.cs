using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace HordeSimulator.ECS
{
    /// <summary>
    /// Places the wave's civilians when <see cref="GameState.RequestCivilians"/> is set (every Preparation).
    /// Only on city maps whose defense has shelters (SafeZone segments); otherwise there are none and the
    /// old citadel rule decides the battle. A share starts inside the shelters (<see cref="WallSegment.Occupants"/>),
    /// the rest stand on random reachable street cells outside the shelters.
    /// </summary>
    [UpdateInGroup(typeof(HordeSimulationGroup))]
    [UpdateAfter(typeof(FlowFieldSystem))]
    [UpdateBefore(typeof(UnitSpawnSystem))]
    public partial struct CivilianSpawnSystem : ISystem
    {
        private EntityQuery _civilians;
        private EntityArchetype _archetype;

        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<GameState>();
            state.RequireForUpdate<GameConfig>();
            state.RequireForUpdate<CastleState>();
            state.RequireForUpdate<GridSettingsComponent>();
            state.RequireForUpdate<FlowFieldTagComponent>();
            _civilians = SystemAPI.QueryBuilder().WithAll<CivilianTag>().Build();
            _archetype = state.EntityManager.CreateArchetype(typeof(CivilianTag), typeof(Civilian), typeof(LocalTransform));
        }

        public void OnUpdate(ref SystemState state)
        {
            var gameEntity = SystemAPI.GetSingletonEntity<GameState>();
            var game = SystemAPI.GetComponent<GameState>(gameEntity);
            if (game.RequestCivilians == 0) return;

            var config = SystemAPI.GetSingleton<GameConfig>();
            var grid = SystemAPI.GetSingleton<GridSettingsComponent>();
            var castleEntity = SystemAPI.GetSingletonEntity<CastleTag>();
            var segments = SystemAPI.GetBuffer<WallSegment>(castleEntity);
            var flowBuffer = SystemAPI.GetBuffer<FlowFieldCellComponent>(SystemAPI.GetSingletonEntity<FlowFieldTagComponent>());
            int width = grid.GridWidth, height = grid.GridHeight;

            int shelters = 0;
            for (int s = 0; s < segments.Length; s++) if (segments[s].Kind == SegmentKind.SafeZone) shelters++;

            int count = shelters == 0 || flowBuffer.Length != width * height ? 0
                : math.min(config.CiviliansMax, config.CiviliansBase + config.CiviliansPerWave * math.max(0, game.Wave - 1));
            int inside = (int)(count * math.saturate(config.CivilianShelteredShare));
            var random = Random.CreateFromIndex((uint)(game.Wave * 3571 + game.Run * 92821 + 17));

            // shelters: a share of the people is already inside (spread over the shelters by size)
            int sheltered = 0;
            if (shelters > 0)
            {
                int left = inside;
                for (int s = 0; s < segments.Length; s++)
                {
                    var seg = segments[s];
                    if (seg.Kind != SegmentKind.SafeZone) continue;
                    seg.Occupants = left <= 0 ? 0 : math.max(1, inside / shelters);
                    seg.Occupants = math.min(seg.Occupants, left);
                    left -= seg.Occupants;
                    sheltered += seg.Occupants;
                    segments[s] = seg;
                }
            }

            // outside: random walkable, horde-reachable cells (not on any structure)
            int outside = count - sheltered;
            var cells = new NativeList<int>(outside, Allocator.Temp);
            if (outside > 0)
            {
                var flow = flowBuffer.AsNativeArray();
                for (int tries = 0; tries < outside * 30 && cells.Length < outside; tries++)
                {
                    int i = random.NextInt(width * height);
                    var c = flow[i];
                    if (c.IsWalkable == 1 && c.Distance < float.MaxValue) cells.Add(i);
                }
            }

            // structural changes last
            state.EntityManager.DestroyEntity(_civilians);
            if (cells.Length > 0)
            {
                var entities = state.EntityManager.CreateEntity(_archetype, cells.Length, Allocator.Temp);
                for (int k = 0; k < entities.Length; k++)
                {
                    int2 c = GridUtils.GridPos(cells[k], width);
                    var pos = grid.GridOrigin + new float3(c.x + random.NextFloat(0.15f, 0.85f), 0.2f, c.y + random.NextFloat(0.15f, 0.85f));
                    state.EntityManager.SetComponentData(entities[k], LocalTransform.FromPosition(pos));
                    state.EntityManager.SetComponentData(entities[k], new Civilian
                    {
                        Speed = random.NextFloat(config.CivilianSpeedMin, config.CivilianSpeedMax),
                        Delay = random.NextFloat(0f, math.max(0f, config.CivilianMaxDelay)),
                        Mode = CivilianMode.Waiting,
                        Seed = random.NextUInt() | 1u
                    });
                }
                entities.Dispose();
            }

            game = SystemAPI.GetComponent<GameState>(gameEntity);
            game.RequestCivilians = 0;
            game.HasCivilians = (byte)(count > 0 ? 1 : 0);
            game.CiviliansSheltered = sheltered;
            game.CiviliansAlive = sheltered + cells.Length;
            game.CiviliansCaught = 0;
            game.CiviliansEscaped = 0;
            game.NoShelterTime = 0f;
            SystemAPI.SetComponent(gameEntity, game);
            cells.Dispose();
        }
    }
}
