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
                case AbilityType.Tunnel: return 3;
                case AbilityType.Blackout: return 2;
                case AbilityType.FearWave: return 2;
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
                case AbilityType.Tunnel: return TunnelSpread;
                case AbilityType.Blackout: return BlackoutRadius;
                case AbilityType.FearWave: return FearRadius;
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
        public const float TunnelShare = 0.15f;                // of the horde comes up through the tunnel
        public const int TunnelMaxUnits = 800;
        public const float TunnelSpread = 3f;
        public const float BlackoutRadius = 14f;
        public const float BlackoutDuration = 6f;
        public const float FearRadius = 12f;
        public const float FearDuration = 5f;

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
