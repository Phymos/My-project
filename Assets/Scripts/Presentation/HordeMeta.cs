using System;
using System.IO;
using HordeSimulator.ECS;
using UnityEngine;

namespace HordeSimulator.Presentation
{
    public enum UpgradeId
    {
        Vitality = 0,   // unit health
        Swiftness = 1,  // unit speed
        Ferocity = 2,   // wall / knight damage
        Brood = 3,      // more units per wave
        Tactics = 4     // more raid points per wave
    }

    /// <summary>
    /// Persistent meta progression (biomass + upgrade levels), saved as JSON in persistentDataPath.
    /// Growth is deliberately small per level (design: slow, gradual power).
    /// </summary>
    [Serializable]
    public class HordeMetaData
    {
        public int Version = 1;
        public float Biomass;
        public int[] Levels = new int[5];
        public int BestWave;
        public int RunsPlayed;
        public bool CorpseRamps;
    }

    public static class HordeMeta
    {
        public const int UpgradeCount = 5;
        public const int MaxLevel = 10;

        private static HordeMetaData _data;
        private static string PathOnDisk => Path.Combine(Application.persistentDataPath, "horde_meta.json");

        public static HordeMetaData Data
        {
            get
            {
                if (_data == null) Load();
                return _data;
            }
        }

        public static void Load()
        {
            try
            {
                if (File.Exists(PathOnDisk))
                    _data = JsonUtility.FromJson<HordeMetaData>(File.ReadAllText(PathOnDisk));
            }
            catch (Exception e)
            {
                Debug.LogWarning("[HordeMeta] Could not read save, starting fresh: " + e.Message);
            }
            if (_data == null) _data = new HordeMetaData();
            if (_data.Levels == null || _data.Levels.Length != UpgradeCount)
            {
                var levels = new int[UpgradeCount];
                if (_data.Levels != null) Array.Copy(_data.Levels, levels, Math.Min(levels.Length, _data.Levels.Length));
                _data.Levels = levels;
            }
        }

        public static void Save()
        {
            try
            {
                File.WriteAllText(PathOnDisk, JsonUtility.ToJson(Data, true));
            }
            catch (Exception e)
            {
                Debug.LogWarning("[HordeMeta] Could not write save: " + e.Message);
            }
        }

        /// <summary>
        /// A new city siege starts from zero (İş 4: no persistence between cities): biomass and upgrade levels are
        /// dropped, stats are kept. Returns true if anything was reset.
        /// </summary>
        public static bool ResetSiege()
        {
            var d = Data;
            bool any = d.Biomass > 0f;
            for (int i = 0; i < d.Levels.Length; i++) { any |= d.Levels[i] != 0; d.Levels[i] = 0; }
            d.Biomass = 0f;
            Save();
            return any;
        }

        public static void ResetAll()
        {
            _data = new HordeMetaData();
            Save();
        }

        public static int Level(UpgradeId id) => Data.Levels[(int)id];

        public static int Cost(UpgradeId id)
        {
            int baseCost = id switch
            {
                UpgradeId.Brood => 60,
                UpgradeId.Tactics => 80,
                _ => 40
            };
            return Mathf.RoundToInt(baseCost * Mathf.Pow(1.45f, Level(id)));
        }

        public static bool CanBuy(UpgradeId id) => Level(id) < MaxLevel && Data.Biomass >= Cost(id);

        public static bool Buy(UpgradeId id)
        {
            if (!CanBuy(id)) return false;
            Data.Biomass -= Cost(id);
            Data.Levels[(int)id]++;
            Save();
            return true;
        }

        public static string Name(UpgradeId id) => id switch
        {
            UpgradeId.Vitality => "Diriliş (Can)",
            UpgradeId.Swiftness => "Çeviklik (Hız)",
            UpgradeId.Ferocity => "Vahşet (Hasar)",
            UpgradeId.Brood => "Kuluçka (+Birim)",
            UpgradeId.Tactics => "Taktik (+Akın Puanı)",
            _ => id.ToString()
        };

        public static string Describe(UpgradeId id)
        {
            var u = ToUpgrades();
            return id switch
            {
                UpgradeId.Vitality => $"Birim canı x{u.HealthMul:0.00}  (+8%/sv)",
                UpgradeId.Swiftness => $"Birim hızı x{u.SpeedMul:0.00}  (+5%/sv)",
                UpgradeId.Ferocity => $"Duvar hasarı x{u.DamageMul:0.00}  (+8%/sv)",
                UpgradeId.Brood => $"+{u.ExtraUnits} birim  (+750/sv)",
                UpgradeId.Tactics => $"+{u.BonusRaidPoints} akın puanı  (+1/sv)",
                _ => ""
            };
        }

        public static HordeUpgrades ToUpgrades()
        {
            var d = Data;
            return new HordeUpgrades
            {
                HealthMul = 1f + 0.08f * d.Levels[(int)UpgradeId.Vitality],
                SpeedMul = 1f + 0.05f * d.Levels[(int)UpgradeId.Swiftness],
                DamageMul = 1f + 0.08f * d.Levels[(int)UpgradeId.Ferocity],
                ExtraUnits = 750 * d.Levels[(int)UpgradeId.Brood],
                BonusRaidPoints = d.Levels[(int)UpgradeId.Tactics]
            };
        }

        /// <summary>Banks the biomass of a finished battle. Called once per result.</summary>
        public static void BankResult(in GameState game)
        {
            var d = Data;
            d.Biomass += game.BiomassEarned;
            if (game.Phase == GamePhase.Victory) d.BestWave = Math.Max(d.BestWave, game.Wave);
            if (game.Phase == GamePhase.Defeat) d.RunsPlayed++;
            Save();
        }
    }
}
