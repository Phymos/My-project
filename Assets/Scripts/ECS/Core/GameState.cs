using Unity.Entities;
using Unity.Mathematics;

namespace HordeSimulator.ECS
{
    /// <summary>Singleton describing the current siege. Lives on the "Game" entity.</summary>
    public struct GameState : IComponentData
    {
        public GamePhase Phase;
        public int Wave;                 // 1-based wave inside the current run
        public int Run;                  // how many runs started this session
        public float BattleTime;
        /// <summary>
        /// Spawn point (world xz == grid cell coords). Set by the SetSpawnPoint command; after every spawn
        /// UnitSpawnSystem rewrites it to where the horde actually stands (the default point if not chosen).
        /// </summary>
        public float2 SpawnPoint;
        /// <summary>1 = the player's point is in use; 0 → SpawnRules.DefaultPoint (also when the chosen point became unusable).</summary>
        public byte SpawnChosen;
        /// <summary>1 = the horde stands on the brush-painted cells (<see cref="SpawnPaintCell"/>); has priority over SpawnChosen.</summary>
        public byte SpawnPainted;

        public int RaidPoints;           // spent on ability charges, reset each wave
        public int UnitsSpawned;
        public int UnitsAlive;           // refreshed by GameFlowSystem
        public int UnitsKilled;          // this battle
        public float BiomassEarned;      // this battle (presentation banks it)

        // civilians (city maps, İş 3): the horde wins when none is left
        public byte HasCivilians;        // 1 = this wave has civilians (win condition = all of them)
        public int CiviliansAlive;       // outside + sheltered
        public int CiviliansSheltered;
        public int CiviliansCaught;      // this battle
        public int CiviliansEscaped;     // this battle: ran off the map after the last shelter fell
        public float NoShelterTime;      // seconds since the last shelter fell (evacuation, see GameConfig.CivilianEvacSeconds)

        // flags consumed by other systems
        public byte RequestCastleBuild;  // CastleBuildSystem rebuilds layout
        public byte RequestSpawn;        // UnitSpawnSystem (re)spawns horde
        public byte RequestClearUnits;   // UnitSpawnSystem destroys all units
        public byte RequestCivilians;    // CivilianSpawnSystem (re)places the civilians
        public byte CitadelDestroyed;    // set by WallDamageSystem
        public byte ResultBanked;        // presentation sets when biomass was saved
        public byte NewRun;              // castle memory is reset on next build
        public byte RequestRefit;        // city siege: CastleBuildSystem repairs the standing defense (next round)
        public int CarriedUnits;         // city siege: survivors of the last round, they join the next one

        // decoy target (DecoySwarm ability)
        public float2 DecoyTarget;
        public float DecoyTimeLeft;

        // İş 4e player abilities
        public float2 BlackoutCenter;
        public float BlackoutTime;
        public float2 FearCenter;
        public float FearTime;

        public bool Blinded(float2 p) => BlackoutTime > 0f &&
            math.distancesq(p, BlackoutCenter) <= AbilityCatalog.BlackoutRadius * AbilityCatalog.BlackoutRadius;
        public bool Frightened(float2 p) => FearTime > 0f &&
            math.distancesq(p, FearCenter) <= AbilityCatalog.FearRadius * AbilityCatalog.FearRadius;
    }

    /// <summary>Tag for the entity that holds GameState and the command/charge buffers.</summary>
    public struct GameTag : IComponentData { }

    /// <summary>UI → simulation command queue (buffer on the Game entity).</summary>
    [InternalBufferCapacity(8)]
    public struct GameCommand : IBufferElementData
    {
        public GameCommandType Type;
        public int Arg;
        public float2 Position;
    }

    /// <summary>
    /// Spawn cells painted with the brush in Preparation (grid index, buffer on the Game entity).
    /// At most ceil(UnitsSpawned / UnitsPerSpawnCell) cells, so the horde can't be spread thinner than that.
    /// Cleared at every BeginPreparation (the window, hence the grid indices, may change).
    /// </summary>
    [InternalBufferCapacity(0)]
    public struct SpawnPaintCell : IBufferElementData
    {
        public int Index;
    }

    /// <summary>Swarm ability charges bought for this wave (buffer on the Game entity).</summary>
    [InternalBufferCapacity(8)]
    public struct AbilityCharge : IBufferElementData
    {
        public AbilityType Type;
        public int Charges;
        public int Cost;
        public int Bought;   // bought this preparation (can be sold back)
    }

    /// <summary>Validated ability usages waiting to be executed this frame.</summary>
    [InternalBufferCapacity(4)]
    public struct AbilityRequest : IBufferElementData
    {
        public AbilityType Type;
        public float2 Position;
    }

    /// <summary>
    /// Visual / log events (buffer on the Game entity). Presentation reads and clears them
    /// every frame; the simulation only appends.
    /// </summary>
    [InternalBufferCapacity(16)]
    public struct FxEvent : IBufferElementData
    {
        public FxType Type;
        public float3 From;
        public float3 To;
        public float Radius;
    }
}
