namespace HordeSimulator.War
{
    /// <summary>How a defending AI plays this battle (picked at random per battle unless the scenario fixes it).</summary>
    public enum DefenseStyle { Cautious, Balanced, Bold }

    /// <summary>
    /// Tuning of the defending AI and of opening / shutting gates (WarSim.Gates, WarSim.DefenseAi). Cells are
    /// 2.5 m, times in seconds. Change the numbers here, the logic reads only these.
    /// </summary>
    public static class DefenseRules
    {
        // ---- gates
        /// <summary>Opening a gate (or shutting it) takes this long; it is passable only when fully open.</summary>
        public const float GateOpenTime = 10f;

        /// <summary>At the start the attacking AI waits this long (s): the town mans its walls.</summary>
        public const float AttackHold = 60f;

        // ---- reading the enemy: the threat on each front (a gate, a siege tower at the wall, a breach)
        /// <summary>Each enemy man counts fully against the front nearest him up to this far (cells) ...</summary>
        public const float ThreatNear = 40f;
        /// <summary>... less and less beyond, down to ThreatMinWeight at this far.</summary>
        public const float ThreatFar = 200f;
        public const float ThreatMinWeight = 0.25f;
        /// <summary>A ram at (or making for) a gate counts as this many men against it.</summary>
        public const float RamThreat = 40f;
        /// <summary>Our men wanted per enemy man on a front: behind a gate, on the wall against a tower, in a breach.</summary>
        public const float NeedGate = 0.8f, NeedTower = 0.9f, NeedBreach = 1.0f;
        /// <summary>The front most threatened (the main gate) always keeps at least this share of the foot.</summary>
        public const float MainGateShare = 0.25f;
        /// <summary>Most regiments a front takes (the room behind a gate, on a wall by a tower, in a breach); the rest wait back.</summary>
        public const int MaxGateRegiments = 4, MaxTowerRegiments = 2, MaxBreachRegiments = 3;
        /// <summary>A front gives men back only when it has this much more than it needs (no running to and fro).</summary>
        public const float ReleaseSlack = 1.15f;
        /// <summary>An enemy siege tower this near (cells) its dock on our wall is a front of its own (men go up to meet it).</summary>
        public const float TowerPreempt = 40f;

        // ---- where they stand
        /// <summary>The regiments of a front stand this far apart (cells), three abreast, then a row further back.</summary>
        public const float FrontSpacing = 12f;
        /// <summary>The reserve waits this far (cells) behind the main gate (unless the scenario places it).</summary>
        public const float ReserveDepth = 22f;
        /// <summary>Reserve regiments stand side by side this far apart (cells).</summary>
        public const float ReserveSpacing = 14f;
        /// <summary>The gate below this share of its strength (or a ram at it): the reserve comes up as a second line.</summary>
        public const float SecondLineHp = 0.35f;
        /// <summary>The second line stands this far (cells) behind the gate line.</summary>
        public const float SecondLineDepth = 8f;
        /// <summary>A gate down or a breach open and our foot below this share of their start: everyone falls back to the town's middle.</summary>
        public const float LastStandShare = 0.35f;
        /// <summary>A front's regiments fight an enemy only this near (cells) their place; then they go back.</summary>
        public const float GateLeash = 25f;
        /// <summary>The reserve goes after an enemy inside this near (cells) its place.</summary>
        public const float ReserveLeash = 90f;
        /// <summary>Wall posts for the archers: walls and towers this near (cells) the front.</summary>
        public const float WallPostRange = 60f;
        /// <summary>Archers that found no stairs to climb try again this often (s).</summary>
        public const float WallRetry = 15f;
        /// <summary>Men holding a breach stand this far (cells) inside it.</summary>
        public const float BreachInset = 4f;

        // ---- the AI's temper (DefenseStyle): cautious / balanced / bold
        /// <summary>Share of the foot and horse kept in reserve (5 regiments: 1, 15: 3 when balanced).</summary>
        public static float ReserveShare(DefenseStyle s) => s == DefenseStyle.Cautious ? 0.3f : s == DefenseStyle.Bold ? 0.15f : 0.2f;
        /// <summary>Men sent to a front per man it needs.</summary>
        public static float NeedMul(DefenseStyle s) => s == DefenseStyle.Cautious ? 1.25f : s == DefenseStyle.Bold ? 0.85f : 1f;
        /// <summary>How far (cells) behind its gate a front's line stands.</summary>
        public static float LineDepth(DefenseStyle s) => s == DefenseStyle.Cautious ? 8f : s == DefenseStyle.Bold ? 5f : 6f;
        /// <summary>Sorties: men needed per guard of the engine (a cautious defender never rides out).</summary>
        public static float SortieOdds(DefenseStyle s) => s == DefenseStyle.Bold ? 1.4f : 2f;
        public static bool Sallies(DefenseStyle s) => s != DefenseStyle.Cautious;
        public static string NameTr(DefenseStyle s) => s == DefenseStyle.Cautious ? "temkinli" : s == DefenseStyle.Bold ? "atak" : "dengeli";

        // ---- sorties
        /// <summary>A sortie rides out only if the enemy men within this many cells of its way to the engine are
        /// at most this share of the riders (the engine's guard is weighed apart).</summary>
        public const float SortiePathRadius = 12f, SortiePathShare = 0.3f;
        /// <summary>A sortie goes only for an enemy engine this near (cells) the gate.</summary>
        public const float SortieRange = 110f; // (the catapults stand ~75..90 from the gate: 2026-12-07)
        /// <summary>Enemy men this near (cells) an engine guard it.</summary>
        public const float SortieGuardRadius = 14f;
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
