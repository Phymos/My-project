using Unity.Entities;

namespace HordeSimulator.ECS
{
    /// <summary>
    /// All gameplay tunables in one singleton. Created with <see cref="Default"/> by
    /// <see cref="GameBootstrapSystem"/> unless a <c>GameConfigAuthoring</c> bakes one.
    /// Balance numbers are first guesses; tune by playing.
    /// </summary>
    [System.Serializable]
    public struct GameConfig : IComponentData
    {
        // ---------- Units ----------
        public float UnitBaseHealth;
        public float UnitWallDps;            // damage per second one unit deals to a wall segment
        public float UnitMinSpeed;
        public float UnitMaxSpeed;
        public float SeparationStrength;     // push away from crowded cells
        public int MaxAttackersPerCell;      // how many units can hit the same wall cell
        public int CellCapacity;             // units per cell before others queue (congestion)
        public int BaseUnitCount;            // used when SpawnSettings is missing
        public float UnitScale;

        // ---------- Castle ----------
        public float WallSegmentHealth;
        public float GateHealth;
        public float TowerSegmentHealth;
        public float CitadelHealth;
        public float CastleHealthGrowthPerWave; // +x per wave (0.15 = +15%)
        public float WallBaseCost;           // flow field cost to "path through" an intact wall cell
        public float WallHealthCost;         // extra cost scaled by remaining health fraction
        public float FlowRefreshInterval;    // seconds between cost refreshes in battle

        // ---------- Towers ----------
        public float TowerRange;
        public float TowerDamage;
        public float TowerInterval;
        public float TowerSplash;
        public int TowerArrows;              // max units one volley can hit
        public float TowerGrowthPerWave;

        // ---------- Battle ----------
        public float BattleTimeLimit;
        public float CommanderThinkInterval;
        public float CommanderMinActionGap;  // readability: AI never acts twice within this gap

        // ---------- Economy ----------
        public int BaseRaidPoints;
        public int RaidPointsPerWave;
        public float BiomassPerKill;
        public int VictoryBiomassBonus;
        // city siege (İş 4): a city falls over several rounds, damage persists
        public int MaxRounds;                // the city is saved if civilians remain after this round
        public int ArmyRound;                // the army arrives after this round (4d)
        public float RoundRepair;            // fraction of missing health repaired between rounds
        public int MaxChargesPerAbility;

        // ---------- Corpses ----------
        public byte EnableCorpseRamps;       // design doc 7: optional, off by default
        public int CorpseRampThreshold;

        // ---------- City map ----------
        public int MapWindowStart;           // playable window (cells) in wave 1
        public int MapWindowGrowth;          // + cells per wave
        public int MapWindowMax;             // never larger than this (full map is 320)
        public SpawnRule SpawnRule;
        public int SpawnMinDistance;         // cells from the citadel center
        public int SpawnDistrictMargin;      // cells from the edge of the protected district (city maps)
        public int SpawnEdgeDepth;           // Edge rule: cells from the window border
        public int UnitsPerSpawnCell;

        // ---------- City defense (İş 2) ----------
        public float DefenseBudgetBase;      // points the AI spends on a city each wave
        public float DefenseBudgetPerWave;
        public float SafeZoneCost;
        public float GarrisonCost;           // per garrisoned building
        public float ArcherCost;             // per archer in it
        public float BarricadeCellCost;

        // ---------- Civilians (İş 3) ----------
        public int CiviliansBase;
        public int CiviliansPerWave;
        public int CiviliansMax;
        public float CivilianShelteredShare; // already inside the shelters when the wave starts
        public float CivilianSpeedMin;
        public float CivilianSpeedMax;
        public float CivilianMaxDelay;       // seconds after the siege starts before the last ones react
        public float CivilianCatchRate;      // per horde unit in the same cell, per second
        public float CivilianEvacSeconds;    // after the last shelter falls, whoever is still outside counts as escaped (the city falls)
        public int ShelterArchers;           // city shelters defend themselves from the roof (free, not from the budget)
        public float CityArcherMul;          // city garrisons: arrows per volley multiplier (İş 4e balance)
        public float CityShelterHealthMul;   // city shelters: health multiplier (İş 4e balance)
        public float RoundCarryFraction;
        public float HordeGrowthPerRound;    // city siege: +x base units per round (0.25 = +25%)     // share of the surviving horde that joins the next round (İş 4e balance)
        public float BiomassPerCivilian;
        public float CivilianRecruitShare;   // share of caught civilians who rise as new horde units on the spot

        public static GameConfig Default => new GameConfig
        {
            UnitBaseHealth = 10f,
            UnitWallDps = 2f,
            UnitMinSpeed = 2f,
            UnitMaxSpeed = 4f,
            SeparationStrength = 0.35f,
            MaxAttackersPerCell = 4,
            CellCapacity = 10,
            BaseUnitCount = 7000,
            UnitScale = 0.4f,

            WallSegmentHealth = 900f,
            GateHealth = 1600f,
            TowerSegmentHealth = 1800f,
            CitadelHealth = 9000f,
            CastleHealthGrowthPerWave = 0.18f,
            WallBaseCost = 6f,
            WallHealthCost = 30f,
            FlowRefreshInterval = 1.0f,

            TowerRange = 14f,
            TowerDamage = 25f,
            TowerInterval = 1.2f,
            TowerSplash = 1.6f,
            TowerArrows = 24,
            TowerGrowthPerWave = 0.12f,

            BattleTimeLimit = 240f,
            CommanderThinkInterval = 0.5f,
            CommanderMinActionGap = 2.5f,

            BaseRaidPoints = 6,
            RaidPointsPerWave = 2,
            BiomassPerKill = 0.05f,
            VictoryBiomassBonus = 150,
            MaxRounds = 6,
            ArmyRound = 4,
            RoundRepair = 0.5f,
            MaxChargesPerAbility = 3,

            EnableCorpseRamps = 0,
            CorpseRampThreshold = 120,

            MapWindowStart = 240,             // 600 m
            MapWindowGrowth = 40,
            MapWindowMax = 320,
            SpawnRule = SpawnRule.FreePoint,
            SpawnMinDistance = 60,
            SpawnDistrictMargin = 30,
            SpawnEdgeDepth = 3,
            UnitsPerSpawnCell = 8,

            DefenseBudgetBase = 180f,
            DefenseBudgetPerWave = 30f,
            SafeZoneCost = 30f,
            GarrisonCost = 8f,
            ArcherCost = 2f,
            BarricadeCellCost = 0.6f,

            CiviliansBase = 1500,
            CiviliansPerWave = 350,
            CiviliansMax = 3500,
            CivilianShelteredShare = 0.25f,
            CivilianSpeedMin = 2.2f,
            CivilianSpeedMax = 3.2f,
            CivilianMaxDelay = 6f,
            CivilianCatchRate = 0.6f,
            CivilianEvacSeconds = 30f,
            RoundCarryFraction = 0.5f,
            HordeGrowthPerRound = 0.25f,
            CityArcherMul = 2f,
            ShelterArchers = 4,
            CityShelterHealthMul = 1.5f,
            BiomassPerCivilian = 0.3f,
            CivilianRecruitShare = 1f
        };
    }

    /// <summary>
    /// Persistent horde upgrades (meta progression). Written by the presentation layer
    /// from the save file, read by spawning and combat systems.
    /// </summary>
    public struct HordeUpgrades : IComponentData
    {
        public float HealthMul;
        public float SpeedMul;
        public float DamageMul;
        public int ExtraUnits;
        public int BonusRaidPoints;

        public static HordeUpgrades Default => new HordeUpgrades
        {
            HealthMul = 1f,
            SpeedMul = 1f,
            DamageMul = 1f,
            ExtraUnits = 0,
            BonusRaidPoints = 0
        };
    }
}
