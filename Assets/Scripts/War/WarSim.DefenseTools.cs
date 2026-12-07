using Unity.Mathematics;

namespace HordeSimulator.War
{
    /// <summary>
    /// The defending AI's use of the player's tools (2026-12-07, Yavuz): it throws up a soldiers' barricade across
    /// a breach (and behind a gate that is giving way), and calls the townsfolk to arms when the enemy is inside
    /// or its soldiers are worn down. (Its sallies at the engines: WarSim.DefenseAi, StepSortie.)
    /// </summary>
    public partial class WarSim
    {
        /// <summary>Seconds between the AI's barricade orders, and between its calls to arms.</summary>
        private const float BarricadeAiEvery = 8f, MilitiaAiEvery = 15f;
        /// <summary>It arms the town when its soldiers still standing fall to this share (or the enemy is inside).</summary>
        private const float MilitiaAt = 0.6f;
        /// <summary>Barricade builders come from this near (cells).</summary>
        private const float BuilderReach = 45f;

        private readonly float[] _barricadeAiNext = new float[2], _militiaAiNext = new float[2];

        /// <summary>A barricade in each breach, and one behind a gate that is giving way, if none stands (or is going up) there.</summary>
        private void BarricadeAi(int team, System.Collections.Generic.List<Front> fronts, Front main, bool failing, float2 inDir)
        {
            if (Time < _barricadeAiNext[team] || _barricadeAt == null) return;
            foreach (var f in fronts)
            {
                if (f.Kind != FrontKind.Breach) continue;
                if (TryBarricade(team, f.Point)) return;
            }
            if (failing && !main.Gate.Broken) TryBarricade(team, main.Gate.Center + inDir * (DefenseRules.BreachInset + 2f));
        }

        private bool TryBarricade(int team, float2 at)
        {
            foreach (var b in Barricades)
                if (!b.Gone && b.Team == team && math.distance(b.Center, at) < 7f) return false; // one is there (or going up)
            // the nearest foot regiment free for it: not fighting, not out on a sally, not on the walls
            Regiment best = null;
            float bd = BuilderReach;
            foreach (var r in Regiments)
            {
                if (!IsGround(r, team) || r.Type == UnitType.Cavalry || r.Alive < 20 || r.Engaged || r.Routing || r.Climbed || r.BuildBarricade >= 0) continue;
                if (_defRole[team].TryGetValue(r.Id, out var role) && role == DefRole.Sortie) continue;
                float d = math.distance(r.Centroid, at);
                if (d < bd) { bd = d; best = r; }
            }
            if (best == null || !Cmd(best, at)) return false;
            // the exact cell: the breach's rubble or the street, trying a little around it
            for (int k = 0; k < 9; k++)
            {
                var p = at + new float2(k % 3 - 1, k / 3 - 1) * 1.5f;
                if (OrderBarricade(best, p, out _) != null)
                {
                    _barricadeAiNext[team] = Time + BarricadeAiEvery;
                    return true;
                }
            }
            _barricadeAiNext[team] = Time + 2f; // nowhere to put it here: look again soon
            return false;
        }

        /// <summary>The townsfolk to arms: the shelter nearest the fighting, one at a time.</summary>
        private void MilitiaAi(int team, DefensePlan plan, Front main)
        {
            if (Time < _militiaAiNext[team] || Shelters.Count == 0 || CivilianTeam != team) return;
            _militiaAiNext[team] = Time + 2f;
            int start = 0, standing = 0;
            bool inside = false;
            float2 trouble = main.Gate.Center;
            foreach (var r in Regiments)
            {
                if (r.Team != team)
                {
                    if (r.Alive > 0 && !r.Routing && !UnitStats.IsEngine(r.Type) && !Hidden(team, r) && TownSide != null && TownSide[CellOf(r.Centroid)])
                    {
                        inside = true;
                        trouble = r.Centroid;
                    }
                    continue;
                }
                if (UnitStats.IsEngine(r.Type) || r.Type == UnitType.Militia) continue;
                start += r.Initial;
                if (!r.Routing) standing += r.Alive;
            }
            if (!inside && (start == 0 || standing > start * MilitiaAt)) return;
            Shelter pick = null;
            float bd = float.MaxValue;
            foreach (var s in Shelters)
            {
                if (MilitiaAvailable(s) == 0) continue;
                float d = math.distance(s.Center, trouble);
                if (d < bd) { bd = d; pick = s; }
            }
            if (pick == null) return;
            if (ArmShelter(pick, out _) == null) return;
            _militiaAiNext[team] = Time + MilitiaAiEvery;
            Raise(AlertKind.Rally, team, pick.Center, -1, $"{pick.Name}: halk silahlandı", 0f);
        }
    }
}
