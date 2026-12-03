namespace HordeSimulator.War
{
    /// <summary>
    /// The numbers of the townsfolk (M2-4, Docs/specs/2026-11-28-siviller-isgucu-tasarim.md): civilians, shelters,
    /// work (barricades, repairs), the militia and resistance. Cells (2.5 m) and seconds. Tune here.
    /// </summary>
    public static class CivilianRules
    {
        // ---- the crowd
        /// <summary>Walking pace (cells / s), each civilian somewhere in between.</summary>
        public const float SpeedMin = 1.0f, SpeedMax = 1.5f;
        /// <summary>Running from danger: pace multiplier.</summary>
        public const float RunMul = 1.7f;
        /// <summary>They set off for the shelters this long after the battle starts (a random delay up to it).</summary>
        public const float StartDelayMax = 45f;
        /// <summary>Before they set off: they mill about the streets at this share of their pace ...</summary>
        public const float WanderMul = 0.35f;
        /// <summary>... turning to a new way this often (s).</summary>
        public const float WanderTurn = 4f;
        /// <summary>A shelter holds this many people per cell of its building; when full, the rest crowd at its doors.</summary>
        public const int ShelterPerCell = 3;
        /// <summary>An enemy this close (cells) and they run for it (workers drop their work).</summary>
        public const float PanicRadius = 12f;
        /// <summary>No shelter left to reach: they panic and run from the enemy. The run-away map is redrawn this often (s).</summary>
        public const float FleeReplan = 0.5f;
        /// <summary>Panicked: pace multiplier (on top of nothing: they always run).</summary>
        public const float FleeMul = 1.9f;
        /// <summary>Body radius (cells) of a civilian for the crowd's own pushing.</summary>
        public const float Radius = 0.15f;
        /// <summary>A soldier slows by this much per civilian in his cell (the crowd blocks the street).</summary>
        public const float CrowdSlow = 0.3f;
        /// <summary>Share of the townsfolk who are able-bodied men (they can be armed).</summary>
        public const float AbleShare = 0.3f;

        // ---- killing
        /// <summary>An enemy soldier within this reach (cells) of an unarmed civilian may kill him.</summary>
        public const float KillReach = 0.75f;
        /// <summary>Kills per second for each enemy in reach (chance = 1 - e^(-rate n dt)).</summary>
        public const float KillRate = 1.2f;

        // ---- shelters
        /// <summary>A shelter falls when this many enemies stand at its doors and none of its own side is near.</summary>
        public const int OverrunEnemies = 3;
        /// <summary>Distance (cells) from a door that counts as "at the door" / "near" for the overrun check.</summary>
        public const float OverrunReach = 2.5f, DefendReach = 6f;

        // ---- work
        /// <summary>Jobs that can be worked at once (each owns a path field of the map).</summary>
        public const int MaxJobs = 8;
        /// <summary>Barricades the battle can hold (built or being built).</summary>
        public const int MaxBarricades = 32;
        /// <summary>Workers a job takes.</summary>
        public const int WorkersPerJob = 6;
        /// <summary>The longest barricade (cells).</summary>
        public const int BarricadeMaxCells = 8;
        /// <summary>Worker-seconds a barricade takes (6 workers: 25 s).</summary>
        public const float BarricadeWork = 150f;
        /// <summary>A barricade's hit points; swords hack it this many times harder than a gate, at most this much a second.</summary>
        public const float BarricadeHp = 150f, BarricadeSwordMul = 5f, BarricadeMaxDps = 25f;
        /// <summary>A gate's hit points mended per worker-second; a broken gate shuts again at this share of its hit points.</summary>
        public const float GateRepairPerWorker = 3f, GateReclose = 0.35f;
        /// <summary>Worker-seconds to wall up one breached cell (and the share of a wall cell's hit points it gets back).</summary>
        public const float BreachCellWork = 60f, BreachRepairHp = 0.5f;
        /// <summary>Breached cells one repair job takes on (the ones nearest the click, touching each other).</summary>
        public const int BreachCellsPerJob = 6;
        /// <summary>An enemy this close (cells) to a job: the workers run, the work waits.</summary>
        public const float JobDanger = 10f;
        /// <summary>Workers stand within this many steps of the work.</summary>
        public const int WorkReachSteps = 1;

        // ---- attacker AI and barricades
        /// <summary>The way round a barricade is taken if it is at most this many times (+ the slack) the way through.</summary>
        public const float DetourFactor = 1.5f;
        public const int DetourSlack = 10;

        // ---- militia and resistance
        /// <summary>Share of a shelter's able-bodied men who take up arms when the player arms it.</summary>
        public const float ArmShare = 0.5f;
        /// <summary>Fewest men a militia band is worth calling out.</summary>
        public const int MinMilitia = 4;
        /// <summary>Resistance = 1 - e^(-massacred / scale); the defenders strike up to this much harder at full resistance.</summary>
        public const float ResistanceScale = 250f, ResistanceAttack = 0.15f;
    }
}
