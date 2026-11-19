using Unity.Entities;

namespace HordeSimulator.ECS
{
    /// <summary>
    /// Static numbers for swarm abilities. Kept deliberately modest (design anti-goal: no OP spikes).
    /// Add a new ability: extend <see cref="AbilityType"/>, add a row here, handle it in SwarmAbilitySystem.
    /// </summary>
    public static class AbilityCatalog
    {
        public static int Cost(AbilityType type)
        {
            switch (type)
            {
                case AbilityType.AcidSpit: return 3;
                case AbilityType.FrenzyRush: return 2;
                case AbilityType.DecoySwarm: return 2;
                case AbilityType.Carapace: return 2;
                case AbilityType.CorpseDetonation: return 3;
                default: return 99;
            }
        }

        /// <summary>Targeting radius shown on the ground and used by the effect.</summary>
        public static float Radius(AbilityType type)
        {
            switch (type)
            {
                case AbilityType.AcidSpit: return 3f;
                case AbilityType.FrenzyRush: return 9f;
                case AbilityType.DecoySwarm: return 4f;     // marker size; selection is a share of the horde
                case AbilityType.Carapace: return 9f;
                case AbilityType.CorpseDetonation: return 5f;
                default: return 1f;
            }
        }

        // effect numbers
        public const float AcidFractionOfMaxHealth = 0.35f;   // spread over AcidDuration
        public const float AcidDuration = 4f;
        public const float FrenzyDuration = 4f;
        public const float DecoyDuration = 8f;
        public const float DecoyShare = 0.3f;                  // 30% of the horde follows the decoy
        public const float CarapaceShield = 15f;
        public const float CorpseDamagePerCorpse = 3f;
        public const float CorpseMaxDamageFraction = 0.6f;    // of a segment's max health

        public static void FillDefaultCharges(DynamicBuffer<AbilityCharge> charges)
        {
            charges.Clear();
            for (int i = 1; i < (int)AbilityType.Count; i++)
            {
                var t = (AbilityType)i;
                charges.Add(new AbilityCharge { Type = t, Charges = 0, Cost = Cost(t), Bought = 0 });
            }
        }
    }
}
