namespace HordeSimulator.War
{
    /// <summary>
    /// Tuning of the defending AI and of opening / shutting gates (WarSim.Gates, WarSim.DefenseAi). Cells are
    /// 2.5 m, times in seconds. Change the numbers here, the logic reads only these.
    /// </summary>
    public static class DefenseRules
    {
        // ---- gates
        /// <summary>Opening a gate (or shutting it) takes this long; it is passable only when fully open.</summary>
        public const float GateOpenTime = 4.5f;

        /// <summary>At the start the attacking AI waits this long (s): the town mans its walls.</summary>
        public const float AttackHold = 60f;

        // ---- the plan
        /// <summary>The AI looks again this often (s) at which gate the enemy really goes for (FollowThreat).</summary>
        public const float ThreatReplan = 10f;
        /// <summary>The gate line stands this far (cells) behind the gate, facing it.</summary>
        public const float GateLineDepth = 6f;
        /// <summary>The reserve waits this far (cells) behind the gate (unless the scenario places it).</summary>
        public const float ReserveDepth = 22f;
        /// <summary>... or this share of the way from the gate to the town's middle, if that is further.</summary>
        public const float ReserveTowardsMiddle = 0.45f;
        /// <summary>Reserve regiments stand side by side this far apart (cells).</summary>
        public const float ReserveSpacing = 14f;
        /// <summary>Guards for the other gates are taken from the foot only while more than this many stay in reserve.</summary>
        public const int ReserveKeep = 1;
        /// <summary>The gate below this share of its strength (or a ram at it): the reserve comes up as a second line.</summary>
        public const float SecondLineHp = 0.35f;
        /// <summary>The second line stands this far (cells) behind the gate line.</summary>
        public const float SecondLineDepth = 8f;
        /// <summary>Once the gate is down (or a breach open), a gate guard with no enemy this near (cells) its own gate comes to help.</summary>
        public const float GuardQuietRadius = 50f;
        /// <summary>The gate down and its line below this share of its men: everyone falls back to the town's middle.</summary>
        public const float LastStandShare = 0.35f;
        /// <summary>An enemy siege tower this near (cells) its dock on our wall: a reserve regiment goes up to meet it.</summary>
        public const float TowerPreempt = 40f;
        /// <summary>The gate line fights an enemy only this near (cells) its place; then it goes back.</summary>
        public const float GateLeash = 25f;
        /// <summary>The reserve goes after an enemy inside this near (cells) its place.</summary>
        public const float ReserveLeash = 90f;
        /// <summary>How many regiments (the biggest foot) hold the gate line; the others are the reserve.</summary>
        public const int GateLineRegiments = 2;
        /// <summary>Wall posts for the archers: walls and towers this near (cells) the gate.</summary>
        public const float WallPostRange = 60f;
        /// <summary>A breach this near (cells) the gate (or anywhere, if farther) sends the reserve to it.</summary>
        public const float BreachInset = 4f;

        // ---- sorties
        /// <summary>A sortie goes only for an enemy engine this near (cells) the gate.</summary>
        public const float SortieRange = 70f;
        /// <summary>Enemy men this near (cells) an engine guard it.</summary>
        public const float SortieGuardRadius = 14f;
        /// <summary>A sortie needs this many men per guard.</summary>
        public const float SortieOdds = 2f;
        /// <summary>The smallest regiment that rides out.</summary>
        public const int SortieMinMen = 8;
        /// <summary>No sortie while enemy foot stand this near (cells) the gate (they would rush the open door).</summary>
        public const float SortieGateClear = 14f;
        /// <summary>A sortie is called back after this long (s) ...</summary>
        public const float SortieMaxTime = 60f;
        /// <summary>... or when it has lost this share of its men ...</summary>
        public const float SortieLossShare = 0.4f;
        /// <summary>... or when enemies this near (cells) outnumber it.</summary>
        public const float SortieDangerRadius = 12f;
        /// <summary>The next sortie no sooner than this (s) after one ends.</summary>
        public const float SortieCooldown = 30f;
        /// <summary>A man counts as back inside this far (cells) past the gate on the town side.</summary>
        public const float SortieInside = 1.5f;
    }
}
