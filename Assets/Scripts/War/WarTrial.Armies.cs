using System.Collections.Generic;
using Unity.Mathematics;

namespace HordeSimulator.War
{
    /// <summary>
    /// The armies of the battle trial: how many men a side brings, in regiments of what size and kind, the
    /// attackers' engines, and the order they stand in (the nearest the enemy first). Change the numbers here.
    /// </summary>
    public partial class WarTrial
    {
        /// <summary>Soldiers per side in a field battle (the engines' crews come on top).</summary>
        private const int ArmyMen = 8000;
        /// <summary>
        /// A siege (2026-12-06, Yavuz: as in history): the attackers bring several times the town's soldiers (an
        /// assault on walls wanted 3 to 1 at the least, often far more); the town makes up the rest with its walls,
        /// gates, oil, the watch and its people under arms.
        /// </summary>
        private const int SiegeAttackers = 9000, SiegeDefenders = 3200;
        /// <summary>About this many men a regiment.</summary>
        private const int RegimentMen = 500;
        /// <summary>The town's defenders in a siege fight in its streets: smaller regiments (about 240, a block of
        /// ~22 m that fits an alley) - as many men, twice the regiments.</summary>
        private const int TownRegimentMen = 240;
        /// <summary>Each side's mix: the share of its men of each kind.</summary>
        private static readonly (UnitType type, float share)[] ArmyMix =
        {
            (UnitType.Spear, 0.30f), (UnitType.Shield, 0.30f), (UnitType.Archer, 0.25f), (UnitType.Cavalry, 0.15f)
        };
        /// <summary>A town's garrison: more bows for the walls, few horse.</summary>
        private static readonly (UnitType type, float share)[] TownMix =
        {
            (UnitType.Spear, 0.30f), (UnitType.Shield, 0.30f), (UnitType.Archer, 0.35f), (UnitType.Cavalry, 0.05f)
        };
        /// <summary>The attackers' engines in a siege (crews of 12, 16 and 10).</summary>
        private const int Rams = 1, SiegeTowers = 2, Catapults = 2;

        private struct RegimentSpec
        {
            public UnitType Type;
            public int Men, Files;
        }

        /// <summary>
        /// A side's regiments in the order they stand: foot (spear and shield in turn), archers, horse; in a siege
        /// the attackers' ram goes first, the towers behind the foot, the catapults at the very back.
        /// </summary>
        private List<RegimentSpec> ArmyOf(int team, bool siege)
        {
            var byType = new Dictionary<UnitType, List<RegimentSpec>>();
            bool town = siege && team == 0;
            int total = !siege ? ArmyMen : town ? SiegeDefenders : SiegeAttackers;
            foreach (var (type, share) in town ? TownMix : ArmyMix)
            {
                int men = (int)math.round(total * share);
                int per = town ? TownRegimentMen : RegimentMen;
                int n = math.max(1, (int)math.round(men / (float)per));
                var l = new List<RegimentSpec>();
                for (int i = 0; i < n; i++)
                {
                    int count = men / n + (i < men % n ? 1 : 0);
                    l.Add(new RegimentSpec { Type = type, Men = count, Files = FilesFor(type, count) });
                }
                byType[type] = l;
            }
            var army = new List<RegimentSpec>();
            var spear = byType[UnitType.Spear];
            var shield = byType[UnitType.Shield];
            for (int i = 0; i < math.max(spear.Count, shield.Count); i++)
            {
                if (i < spear.Count) army.Add(spear[i]);
                if (i < shield.Count) army.Add(shield[i]);
            }
            int afterFoot = army.Count;
            army.AddRange(byType[UnitType.Archer]);
            army.AddRange(byType[UnitType.Cavalry]);
            if (siege && team == 1)
            {
                for (int i = 0; i < SiegeTowers; i++) army.Insert(afterFoot, new RegimentSpec { Type = UnitType.SiegeTower, Men = 16, Files = 4 });
                for (int i = 0; i < Rams; i++) army.Insert(0, new RegimentSpec { Type = UnitType.Ram, Men = 12, Files = 2 });
                for (int i = 0; i < Catapults; i++) army.Add(new RegimentSpec { Type = UnitType.Catapult, Men = 10, Files = 5 });
            }
            return army;
        }

        /// <summary>Files of a regiment: about twice as wide as deep for foot, squarer for horse.</summary>
        private static int FilesFor(UnitType t, int men) =>
            t == UnitType.Cavalry ? math.clamp((int)math.round(math.sqrt(men * 1.5f)), 8, 40)
                                  : math.clamp((int)math.round(math.sqrt(men * 2.5f)), 8, 48);

        /// <summary>Room (cells) a regiment needs around its spot when the armies are set out.</summary>
        private static float SpotRoom(RegimentSpec s) => UnitStats.IsEngine(s.Type) ? 8f : math.max(10f, s.Files * UnitStats.For(s.Type).Spacing + 4f);
    }
}
