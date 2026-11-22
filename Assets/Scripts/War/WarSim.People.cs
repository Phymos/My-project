using Unity.Collections;
using Unity.Mathematics;

namespace HordeSimulator.War
{
    /// <summary>A soldier's character: small, felt but not decisive (about ±10 %).</summary>
    [System.Flags]
    public enum Trait : ushort
    {
        None = 0,
        Brave = 1 << 0,      // Cesur: strikes a little harder (and, with morale, will stand longer)
        Timid = 1 << 1,      // Ürkek: strikes a little softer (and, with morale, will run first)
        Strong = 1 << 2,     // Güçlü: +10 % blows
        Nimble = 1 << 3,     // Çevik: +8 % pace
        Sturdy = 1 << 4,     // Sağlam: +15 % health
        Old = 1 << 5,        // Yaşlı: slower, tougher
        Keen = 1 << 6,       // Keskin göz: arrows land closer (archers)
        Young = 1 << 7       // Genç: quicker, frailer
    }

    public static class Traits
    {
        public static readonly Trait[] All =
            { Trait.Brave, Trait.Timid, Trait.Strong, Trait.Nimble, Trait.Sturdy, Trait.Old, Trait.Keen, Trait.Young };

        public static string NameTr(Trait t) => t switch
        {
            Trait.Brave => "Cesur",
            Trait.Timid => "Ürkek",
            Trait.Strong => "Güçlü",
            Trait.Nimble => "Çevik",
            Trait.Sturdy => "Sağlam",
            Trait.Old => "Yaşlı",
            Trait.Keen => "Keskin göz",
            Trait.Young => "Genç",
            _ => ""
        };

        public static float Attack(Trait t) =>
            (t.HasFlag(Trait.Brave) ? 1.05f : 1f) * (t.HasFlag(Trait.Timid) ? 0.95f : 1f) * (t.HasFlag(Trait.Strong) ? 1.1f : 1f);

        public static float Speed(Trait t) =>
            (t.HasFlag(Trait.Nimble) ? 1.08f : 1f) * (t.HasFlag(Trait.Old) ? 0.92f : 1f) * (t.HasFlag(Trait.Young) ? 1.05f : 1f);

        public static float Health(Trait t) =>
            (t.HasFlag(Trait.Sturdy) ? 1.15f : 1f) * (t.HasFlag(Trait.Old) ? 1.1f : 1f) * (t.HasFlag(Trait.Young) ? 0.95f : 1f);

        /// <summary>Kills after which a man is a veteran (and strikes 10 % harder).</summary>
        public const int VeteranKills = 5;
    }

    /// <summary>
    /// Every man is somebody: a name (from the town's language), a trait or two, the enemies he has killed, and
    /// a veteran's edge once he has killed enough. One man of each army is its commander (a star over his head;
    /// for now he is only a man to keep an eye on).
    /// </summary>
    public partial class WarSim
    {
        public NativeArray<float> AtkMul, SpdMul;  // per man: traits and experience
        public NativeArray<int> Kills;             // per man: enemies he has killed
        public Trait[] TraitsOf;                   // per man
        private bool[] _veteran;
        public readonly int[] Commander = { -1, -1 };

        public bool IsVeteran(int i) => _veteran != null && i >= 0 && i < _veteran.Length && _veteran[i];

        /// <summary>Makes this man his army's commander.</summary>
        public void SetCommander(int team, int i)
        {
            if (i < 0 || i >= Count || Team[i] != team) return;
            Commander[team] = i;
        }

        private void BuildPeople()
        {
            AtkMul = new NativeArray<float>(Count, Allocator.Persistent);
            SpdMul = new NativeArray<float>(Count, Allocator.Persistent);
            Kills = new NativeArray<int>(Count, Allocator.Persistent);
            TraitsOf = new Trait[Count];
            _veteran = new bool[Count];
            for (int i = 0; i < Count; i++)
            {
                // the same man is the same man every time (seeded by who he is)
                var rng = new Random((uint)(i * 7919 + Team[i] * 104729 + 17));
                Trait t = Trait.None;
                float roll = rng.NextFloat();
                int n = roll < 0.25f ? 0 : roll < 0.8f ? 1 : 2;
                for (int k = 0; k < n; k++)
                {
                    var pick = Traits.All[rng.NextInt(Traits.All.Length)];
                    // opposites do not go together
                    if ((pick == Trait.Brave && t.HasFlag(Trait.Timid)) || (pick == Trait.Timid && t.HasFlag(Trait.Brave))) continue;
                    if ((pick == Trait.Old && t.HasFlag(Trait.Young)) || (pick == Trait.Young && t.HasFlag(Trait.Old))) continue;
                    t |= pick;
                }
                TraitsOf[i] = t;
                AtkMul[i] = Traits.Attack(t);
                SpdMul[i] = Traits.Speed(t);
                Hp[i] *= Traits.Health(t);
            }
            // each army's commander to start with: a man in the middle of its first foot regiment (not in the front rank)
            for (int team = 0; team < 2; team++)
                foreach (var r in Regiments)
                {
                    if (r.Team != team || r.Type == UnitType.Archer || UnitStats.IsEngine(r.Type) || r.Type == UnitType.Cavalry) continue;
                    float2 middle = 0f;
                    foreach (int i in r.Members) middle += Pos[i];
                    middle /= math.max(1, r.Members.Length);
                    int best = -1;
                    float bd = float.MaxValue;
                    foreach (int i in r.Members)
                    {
                        float d = math.distancesq(Pos[i], middle);
                        if (d < bd) { bd = d; best = i; }
                    }
                    Commander[team] = best;
                    break;
                }
        }

        private void DisposePeople()
        {
            if (AtkMul.IsCreated) AtkMul.Dispose();
            if (SpdMul.IsCreated) SpdMul.Dispose();
            if (Kills.IsCreated) Kills.Dispose();
        }

        /// <summary>A kill made outside the melee job (arrows): counted, and the man may become a veteran.</summary>
        private void CreditKill(int i)
        {
            if (i < 0 || i >= Count) return;
            Kills[i] = Kills[i] + 1;
        }

        /// <summary>Men who have killed enough become veterans: a 10 % harder blow, once.</summary>
        private void PromoteVeterans()
        {
            for (int i = 0; i < Count; i++)
            {
                if (_veteran[i] || Kills[i] < Traits.VeteranKills || Alive[i] == 0) continue;
                _veteran[i] = true;
                AtkMul[i] = AtkMul[i] * 1.1f;
            }
        }
    }

    /// <summary>Names for the men, by the town's language (German for now: the first scenario is Rothenburg).</summary>
    public static class Names
    {
        private static readonly string[] Given =
        {
            "Hans", "Konrad", "Heinrich", "Friedrich", "Ulrich", "Johann", "Peter", "Jakob", "Matthias", "Georg",
            "Wilhelm", "Kaspar", "Lorenz", "Martin", "Nikolaus", "Sebastian", "Michel", "Veit", "Wolf", "Bernhard",
            "Dietrich", "Eberhard", "Gottfried", "Hartmann", "Konz", "Lienhard", "Oswald", "Ruprecht", "Seitz", "Thomas"
        };

        private static readonly string[] Family =
        {
            "Weber", "Müller", "Schmid", "Fischer", "Wagner", "Becker", "Hoffmann", "Schuster", "Bauer", "Koch",
            "Richter", "Klein", "Wolf", "Neumann", "Schwarz", "Zimmermann", "Braun", "Krüger", "Hofmann", "Hartmann",
            "Lange", "Schmitt", "Werner", "Krause", "Meier", "Lehmann", "Huber", "Mayer", "Herrmann", "Kaiser",
            "Fuchs", "Vogel", "Keller", "Roth", "Frank", "Berger", "Gerber", "Seiler", "Kessler", "Pfeiffer"
        };

        /// <summary>The name of man i of a team (always the same for the same man).</summary>
        public static string Of(int i, int team)
        {
            var rng = new Random(((uint)i * 2654435761u + (uint)team * 40503u + 99u) | 1u);
            return Given[rng.NextInt(Given.Length)] + " " + Family[rng.NextInt(Family.Length)];
        }
    }
}
