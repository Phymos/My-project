using Unity.Mathematics;

namespace HordeSimulator.War
{
    // Medieval siege warfare (Docs/specs/2026-11-22-ortacag-kusatma-savasi-tasarim.md), milestone M1:
    // regiments, formations and the physics of a melee. Units are in grid cells (2.5 m) and seconds.

    public enum UnitType : byte { Shield = 0, Spear = 1, Archer = 2, Cavalry = 3, Ram = 4, SiegeTower = 5, Catapult = 6, Militia = 7 }

    public enum RegimentOrder : byte
    {
        Hold = 0,     // stand in formation where the anchor is
        Move = 1,     // march the anchor to Target, then face TargetFacing
        Charge = 2,   // march at the nearest enemy regiment, break ranks on contact and fight
        Retreat = 3   // march back to the home point (used by the AI; the player's retreat comes with morale)
    }

    /// <summary>Per-type numbers. Speeds in cells / s, damage in hit points, times in seconds.</summary>
    public struct UnitStats
    {
        public float Health;
        public float Attack;
        public float AttackCooldown;
        public float Reach;          // melee reach (cells, centre to centre)
        public float Speed;
        public float Mass;           // how hard it is to push (and how hard it pushes)
        public float FrontBlock;     // share of melee / arrow damage stopped from the front (shield)
        public float Spacing;        // distance between files / ranks in formation
        public float Range;          // archers: shooting range (0 = none)
        public float ShootCooldown;
        public float ArrowDamage;
        public float ChargeBonus;    // multiplier on a hit delivered at speed (cavalry)
        public float VsCavalry;      // multiplier against cavalry (spears)

        public static UnitStats For(UnitType t) => t switch
        {
            UnitType.Shield => new UnitStats
            {
                Health = 100f, Attack = 9f, AttackCooldown = 1.1f, Reach = 0.55f, Speed = 1.3f, Mass = 1.4f,
                FrontBlock = 0.65f, Spacing = 0.50f, VsCavalry = 1f, ChargeBonus = 1f
            },
            UnitType.Spear => new UnitStats
            {
                Health = 90f, Attack = 11f, AttackCooldown = 1.2f, Reach = 0.85f, Speed = 1.35f, Mass = 1.1f,
                FrontBlock = 0.2f, Spacing = 0.50f, VsCavalry = 2.5f, ChargeBonus = 1f
            },
            UnitType.Archer => new UnitStats
            {
                Health = 70f, Attack = 5f, AttackCooldown = 1.4f, Reach = 0.5f, Speed = 1.4f, Mass = 0.9f,
                FrontBlock = 0f, Spacing = 0.6f, Range = 24f, ShootCooldown = 3.5f, ArrowDamage = 14f,
                VsCavalry = 1f, ChargeBonus = 1f
            },
            // a battering ram: a roofed wagon with an iron-headed log, pushed by its crew (the crew are the
            // regiment; they barely fight, the roof keeps most arrows off them)
            UnitType.Ram => new UnitStats
            {
                Health = 110f, Attack = 3f, AttackCooldown = 1.6f, Reach = 0.5f, Speed = 0.75f, Mass = 3f,
                FrontBlock = 0.3f, Spacing = 0.55f, VsCavalry = 1f, ChargeBonus = 1f
            },
            // a siege tower: a wheeled wooden tower taller than the wall, pushed by its crew from inside
            UnitType.SiegeTower => new UnitStats
            {
                Health = 110f, Attack = 3f, AttackCooldown = 1.6f, Reach = 0.5f, Speed = 0.5f, Mass = 3f,
                FrontBlock = 0.3f, Spacing = 0.55f, VsCavalry = 1f, ChargeBonus = 1f
            },
            // a catapult (a counterweight trebuchet): throws a stone far over the walls every few seconds
            UnitType.Catapult => new UnitStats
            {
                Health = 90f, Attack = 3f, AttackCooldown = 1.6f, Reach = 0.5f, Speed = 0.65f, Mass = 2f,
                FrontBlock = 0f, Spacing = 0.6f, Range = 80f, ShootCooldown = 7f, VsCavalry = 1f, ChargeBonus = 1f
            },
            // townsfolk under arms (M2-4): half a soldier's health and blow, no shield, a loose rank
            UnitType.Militia => new UnitStats
            {
                Health = 50f, Attack = 4.5f, AttackCooldown = 1.2f, Reach = 0.55f, Speed = 1.3f, Mass = 0.9f,
                FrontBlock = 0f, Spacing = 0.65f, VsCavalry = 1f, ChargeBonus = 1f
            },
            _ => new UnitStats
            {
                Health = 160f, Attack = 14f, AttackCooldown = 1.0f, Reach = 0.65f, Speed = 3.6f, Mass = 3.5f,
                FrontBlock = 0.1f, Spacing = 0.95f, ChargeBonus = 3f, VsCavalry = 1f
            }
        };

        /// <summary>Number of unit types (array sizes).</summary>
        public const int Types = 8;

        /// <summary>Siege engines (ram, tower, catapult): their crews do not fight in the line or hack at gates.</summary>
        public static bool IsEngine(UnitType t) => t == UnitType.Ram || t == UnitType.SiegeTower || t == UnitType.Catapult;

        /// <summary>Share of an arrow's damage that reaches the crew inside a siege tower.</summary>
        public const float TowerWallsArrows = 0.15f;

        /// <summary>A stone: damage to men at the point of impact (less further out) and to wall cells.</summary>
        /// (A siege engine for walls: it wounds the men it lands on rather than killing a crowd; a wall cell takes
        /// several stones, see WallCellHp.)
        public const float StoneManDamage = 60f, StoneSplash = 1.0f, StoneWallDamage = 200f;

        /// <summary>Hit points of one cell of wall / tower against stones: four or five good hits bring a cell down
        /// (2026-12-06: was 220 / 360, two stones a cell; the walls were open long before the assault).</summary>
        public const float WallCellHp = 700f, TowerCellHp = 1100f;

        /// <summary>A stone landing at a gate: damage to the gate.</summary>
        public const float StoneGateDamage = 220f;

        /// <summary>Gate damage per second of a fully crewed ram at the door (an oak gate of ~1600 lasts ~35 s).</summary>
        public const float RamDamagePerSecond = 45f;

        /// <summary>Share of an arrow's damage that gets through a ram's roof.</summary>
        public const float RamRoofArrows = 0.2f;

        public static string NameTr(UnitType t) => t switch
        {
            UnitType.Shield => "Kalkanlı piyade",
            UnitType.Spear => "Mızraklı",
            UnitType.Archer => "Okçu",
            UnitType.Ram => "Koçbaşı",
            UnitType.SiegeTower => "Kuşatma kulesi",
            UnitType.Catapult => "Mancınık",
            UnitType.Militia => "Halk milisi",
            _ => "Süvari"
        };

        public static string ShortTr(UnitType t) => t switch
        {
            UnitType.Shield => "KAL",
            UnitType.Spear => "MZR",
            UnitType.Archer => "OKÇ",
            UnitType.Ram => "KOÇ",
            UnitType.SiegeTower => "KULE",
            UnitType.Catapult => "MNC",
            UnitType.Militia => "MİL",
            _ => "SÜV"
        };
    }

    /// <summary>A regiment: a few hundred soldiers that obey one order and keep one formation.</summary>
    public class Regiment
    {
        public int Id;
        public int Team;                 // 0 = blue (player by default), 1 = red
        public UnitType Type;
        public int[] Members;            // soldier indices (dead ones are skipped); changes when split or merged
        public int Alive;
        public int Initial;

        public float2 Anchor;            // front-centre of the formation
        public float2 Facing = new float2(0f, 1f);
        public int Files = 20;           // soldiers per rank the player asked for
        public int FilesNow = 20;        // what fits the street right here
        public float WiderFor;           // a column: how long the street has been wider than its files (it widens only then)
        public float BlockedFor;         // marching: how long a friendly block has stood in its way (WarSim.FriendInWay)
        public RegimentOrder Order;
        public float2 Target;
        public float2 TargetFacing = new float2(0f, 1f);
        public int ChargeTarget = -1;    // regiment id being charged
        public float2 Home;
        public bool Engaged;             // soldiers are in melee contact
        public bool Broken;              // ranks broken for a charge (soldiers fight free)
        public int GarrisonOn = -1;      // structure it holds (or is marching to hold)
        public bool Climbed;             // its men are up on the wall
        public float2 WallAt;            // the spot on the wall it lines up around
        public int Stair = -1;           // the flight it goes up by (WarSim.Stairs; -1: none, up at once)
        public int RamGate = -1;         // rams: the gate it is ordered to batter
        public bool Ramming;             // rams: at the door and swinging
        public int ShootTarget = -1;     // archers: the regiment to shoot at when it is in range (else the nearest)
        // catapults
        public bool Bombarding;          // ordered to throw stones (at BombardAt, or at BombardRegiment if >= 0)
        public float2 BombardAt;
        public int BombardRegiment = -1;
        public float Reload;             // seconds to the next stone
        public float SinceShot = 99f;    // seconds since the last stone (the arm's swing)
        // siege towers
        public int SiegeOn = -1;         // the wall / tower it is ordered against
        public int BoardTower = -1;      // foot: the siege tower it is boarding (over its bridge onto the wall)
        public bool Watch;               // the town watch along the walls (WarSim.Watch): the AI leaves it where it stands
        public bool Parked;              // siege days (WarSim.SiegeDays): kept off the field (an engine not yet built, the relief army on its way)
        public bool Relief;              // siege days: the relief army (its own simple AI; the town's AI leaves it alone)
        // a column on the march follows its head: the way the anchor came (newest first, a point every TrailStep),
        // and whether the ranks stand along it (Snake) instead of in a rigid block behind the anchor
        public readonly System.Collections.Generic.List<float2> Trail = new System.Collections.Generic.List<float2>();
        public bool Snake;
        // morale (WarSim.Morale): 1 steady .. 0 broken; a broken regiment runs (Routing) and takes no orders until it rallies
        public float Morale = 1f;
        public bool Routing;
        public int MoraleSeen = -1;      // men alive at the last morale update (the losses since)
        // breaking (WarSim.Leadership): worn down it wavers (a sign the player can see); a blow of fate breaks it
        public bool Wavering;
        public float WaverSince;         // when it began to waver
        public int Shock;                // the shocks of this morale update (flank/rear, a stone, a friend running, a gate falling...)
        public string ShockWhy;          // the last of them (for the player: why it broke)
        public bool Guard;               // the commander's guard (the commander among them): the AI leaves it to follow the army
        // timed actions (WarSim.Tactics)
        public float VolleyUntil = -1f;  // archers: "fire now": a hard volley until then
        public float VolleyReady;
        public bool VolleyShook;         // archers: the volley has shaken the regiment it fell on        // archers: the next volley can be called from then
        public int BuildBarricade = -1;  // foot: the barricade its men are throwing up
        public float BuildProgress;
        public float2 SiegeAccess;       // where it docks
        public bool Docked;              // against the wall, bridge down
        public readonly System.Collections.Generic.List<int> Bridge = new System.Collections.Generic.List<int>();
        public bool Selected;
        public int Parent = -1;          // a detachment still belonging to that regiment (it rejoins on the regiment's next order)
        public float2 Centroid;

        public readonly System.Collections.Generic.List<float2> Waypoints = new System.Collections.Generic.List<float2>();

        /// <summary>Where the march ends: the last point of the route (or the target when there is no route).</summary>
        public float2 Destination => Waypoints.Count > 0 ? Waypoints[Waypoints.Count - 1] : Target;
        public int[] Field;              // distance (steps) to Target over walkable cells; null = none
        public float FieldAge;
        public float RepathTimer;
    }
}
