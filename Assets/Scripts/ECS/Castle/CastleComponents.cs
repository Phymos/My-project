using Unity.Entities;
using Unity.Mathematics;

namespace HordeSimulator.ECS
{
    public struct CastleTag : IComponentData { }

    public struct CastleState : IComponentData
    {
        public int LayoutVersion;        // increments every rebuild (presentation re-creates views)
        public int CitadelSegment;       // index into WallSegment buffer
        public float FlowRefreshTimer;
        public byte CostsDirty;          // wall health changed enough to refresh flow costs
        public int SegmentsDestroyed;    // this battle

        // commander
        public float ThinkTimer;
        public float LastActionTime;
        public int HottestSegment;       // for HUD / debug
    }

    /// <summary>
    /// What the castle "remembers" between waves of a run: where it was breached.
    /// Sides: x = front (south), y = left (west), z = right (east), w = back (north).
    /// </summary>
    public struct CastleMemory : IComponentData
    {
        public int4 BreachesBySide;
        /// <summary>City maps: how often the horde came from each of 8 directions (0 = east, counter-clockwise) this run.</summary>
        public int4 SpawnDirs0;
        public int4 SpawnDirs1;

        public int SpawnDir(int i) => i < 4 ? SpawnDirs0[i] : SpawnDirs1[i - 4];
    }

    /// <summary>Cells of irregular segments (city buildings, barricades). Buffer on the castle entity.</summary>
    [InternalBufferCapacity(0)]
    public struct SegmentCell : IBufferElementData
    {
        public int Segment;
        public int Index;   // grid cell index of the current window
    }

    /// <summary>One destructible piece of the castle (buffer on Castle entity).</summary>
    [InternalBufferCapacity(0)]
    public struct WallSegment : IBufferElementData
    {
        public SegmentKind Kind;
        public int2 Min;              // inclusive grid cell
        public int2 Max;              // inclusive grid cell
        public int Side;              // 0 front, 1 left, 2 right, 3 back, 4 inner
        public float2 Outward;        // normal pointing away from the castle interior
        public float Health;
        public float MaxHealth;
        public byte Destroyed;
        public byte IsRamp;           // corpse ramp formed over it (walkable, not destroyed)
        public byte CellList;         // 1 = its cells are listed in the SegmentCell buffer (Min/Max is only the bounding box)
        public int Occupants;         // SafeZone: civilians hiding inside

        public int AttackersNow;      // units hitting it this frame
        public float Pressure;        // smoothed attackers + crowd in front (AI input)

        public float AcidDps;         // swarm ability: damage over time
        public float AcidTime;
        public float RepairRate;      // commander ability: heal over time
        public float RepairTime;
        public float HitFlash;        // presentation helper (seconds)

        public float2 Center => new float2((Min.x + Max.x + 1) * 0.5f, (Min.y + Max.y + 1) * 0.5f);
        public float HealthFraction => MaxHealth > 0f ? math.saturate(Health / MaxHealth) : 0f;
        public bool Blocks => Destroyed == 0 && IsRamp == 0;
    }

    /// <summary>Defensive tower (buffer on Castle entity). Dies with its segment.</summary>
    [InternalBufferCapacity(0)]
    public struct TowerElement : IBufferElementData
    {
        public float2 Position;
        public int Segment;
        public float Range;
        public float Damage;
        public float Interval;
        public float Timer;
        public float Splash;
        public int Arrows;
        public byte Active;
        public float2 LastTarget;
    }

    /// <summary>
    /// Area that hurts units. Instant zones (Duration = 0) apply once, persistent zones
    /// apply Dps every frame until Duration runs out. Buffer on Castle entity.
    /// </summary>
    [InternalBufferCapacity(0)]
    public struct DamageZone : IBufferElementData
    {
        public float2 Center;
        public float Radius;
        public float Damage;          // instant
        public float Dps;             // persistent
        public float Duration;        // 0 = instant
        public float SlowSeconds;     // units inside get slowed
        public byte Source;           // DefenseAbilityType or 0 for towers / knights
        /// <summary>
        /// Max units this zone can hit per application (arrows in a volley, stones in a salvo).
        /// Units pile up densely, so without a cap one splash would erase hundreds. 0 = no cap.
        /// </summary>
        public int Capacity;
        /// <summary>Filled by UnitDamageSystem: chance per unit = Capacity / units inside.</summary>
        public float HitChance;
    }

    /// <summary>A telegraphed commander action waiting for its delay (readability rule).</summary>
    [InternalBufferCapacity(0)]
    public struct PendingStrike : IBufferElementData
    {
        public DefenseAbilityType Type;
        public float2 Center;
        public float Radius;
        public float Delay;
        public float TotalDelay;
        public int Segment;
    }

    /// <summary>Mobile defender (knight, soldier, police, boat, helicopter). A few hundred at most, so a buffer is enough.</summary>
    [InternalBufferCapacity(0)]
    public struct DefenderElement : IBufferElementData
    {
        public DefenderKind Kind;
        public byte Drop;             // 1 = paratrooper still in the air for the first seconds (presentation)
        public float2 Home;           // where it was posted
        public float Leash;           // 0 = free, else never moves further than this from Home
        public float ShotTimer;
        public float2 Position;
        public float2 Target;
        public float Health;
        public float MaxHealth;
        public float Speed;
        public float LifeTime;
    }

    /// <summary>Commander ability charges for this wave (buffer on Castle entity).</summary>
    [InternalBufferCapacity(9)]
    public struct DefenseCharge : IBufferElementData
    {
        public DefenseAbilityType Type;
        public int Charges;
        public int Used;
    }
}
