namespace HordeSimulator.ECS
{
    /// <summary>High level phase of a single siege (one wave of a run).</summary>
    public enum GamePhase : byte
    {
        Boot = 0,        // waiting for SubScene / singletons
        Preparation = 1, // time frozen for the horde, player buys charges and picks the spawn point
        Battle = 2,      // horde flows, castle AI reacts
        Victory = 3,     // citadel destroyed
        Defeat = 4,      // horde wiped out or time limit reached
        MapSelect = 5,   // waiting for the player to pick a city (or the empty field)
        RoundOver = 6    // city siege: a round ended (horde spent / retreated), the siege goes on (İş 4)
    }

    /// <summary>Swarm (player) abilities. Charge based, no cooldowns.</summary>
    public enum AbilityType : byte
    {
        None = 0,
        AcidSpit = 1,
        FrenzyRush = 2,
        DecoySwarm = 3,
        Carapace = 4,
        CorpseDetonation = 5,
        // İş 4e
        Tunnel = 6,       // a group of the horde comes up at the target (behind the barricades)
        Blackout = 7,     // archers and soldiers in the area cannot see for a while
        FearWave = 8,     // civilians in the area freeze for a while
        Count = 9
    }

    /// <summary>Castle commander (AI) abilities. Charge based, no cooldowns.</summary>
    public enum DefenseAbilityType : byte
    {
        None = 0,
        Catapult = 1,
        BoilingOil = 2,
        FieldRepair = 3,
        Sortie = 4,
        // city bombardments (İş 4c), see Bombardment
        AirBomb = 5,
        FireBomb = 6,
        Artillery = 7,
        // mobile units (İş 4d), see DefenderUnits
        Paratroopers = 8,
        ArmedPolice = 9,
        Helicopters = 10,
        Gunboats = 11,
        Count = 12
    }

    public enum SegmentKind : byte
    {
        Wall = 0,
        Gate = 1,
        Tower = 2,
        Citadel = 3,
        // city defense (İş 2): irregular cell sets listed in the castle's SegmentCell buffer
        SafeZone = 4,   // objective (like Citadel): the horde wins when every one is destroyed
        Garrison = 5,   // building with archers
        Barricade = 6   // breakable street block
    }

    public static class SegmentKinds
    {
        /// <summary>Flow-field targets whose destruction wins the siege (all of them).</summary>
        public static bool IsObjective(SegmentKind k) => k == SegmentKind.Citadel || k == SegmentKind.SafeZone;
    }

    /// <summary>Commands sent from UI / presentation into the simulation.</summary>
    public enum GameCommandType : byte
    {
        None = 0,
        StartBattle = 1,
        BuyCharge = 2,      // Arg = AbilityType
        SellCharge = 3,     // Arg = AbilityType
        // 4 was SetCorridor (removed: the player now picks a spawn point)
        UseAbility = 5,     // Arg = AbilityType, Position = target
        Continue = 6,       // after Victory/Defeat
        Surrender = 7,
        RestartRun = 8,
        LoadMap = 9,        // MapSelect only: MapData is ready, start a new run on it
        SetSpawnPoint = 10, // Preparation only: Position = chosen spawn point (world xz), see SpawnRules
        ChangeMap = 11,     // back to MapSelect from Preparation / Victory / Defeat
        ResetSpawnPoint = 12, // Preparation only: drop the chosen point / painted area, respawn at SpawnRules.DefaultPoint (e.g. after a rule change)
        PaintSpawn = 13,    // Preparation only: Position = brush center (world xz), Arg = brush radius in cells; adds allowed cells (no respawn yet)
        ApplySpawnPaint = 14 // Preparation only: end of a brush stroke, respawn the horde on the painted cells
    }

    /// <summary>Where the player may place the horde's spawn point on a city map.</summary>
    public enum SpawnRule : byte
    {
        FreePoint = 0,
        Edge = 1
    }

    /// <summary>Short-lived visual events for the presentation layer.</summary>
    public enum FxType : byte
    {
        None = 0,
        TowerShot = 1,
        CatapultImpact = 2,
        SegmentDestroyed = 3,
        AcidSplash = 4,
        CorpseBlast = 5,
        Repair = 6,
        OilPour = 7,
        Frenzy = 8,
        Decoy = 9,
        Carapace = 10,
        SortieHorn = 11,
        RampFormed = 12,
        SpawnRejected = 13,  // From = rejected spawn point (log: "Buradan çıkılamaz")
        AirBomb = 14,
        FireBomb = 15,
        ArtilleryShell = 16, // To.y = 1 on the first shell of a barrage (one log line)
        Gunfire = 17,        // From = shooter, To = target
        Paradrop = 18,
        PoliceArmed = 19,
        HelicoptersIn = 20,
        GunboatsIn = 21,
        ArmyArrived = 22,
        Tunnel = 23,
        Blackout = 24,
        FearWave = 25
    }
}
