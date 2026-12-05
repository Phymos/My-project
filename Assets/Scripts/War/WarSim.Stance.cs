using System.Collections.Generic;
using Unity.Mathematics;

namespace HordeSimulator.War
{
    /// <summary>
    /// Where a regiment set out at the start of the battle stands (2026-12-05, Yavuz: "some start as long thin
    /// lines, some as squares; never inside houses"). The spot the AI picked is a point; the block of men behind
    /// it may not fit there (a house behind it, a narrow street across it), and squeezing it in gave a line one or
    /// two deep and a hundred long. Instead: the nearest spot (within StanceReach) and the nearest turn of the
    /// facing (up to 90 degrees) where the regiment's own block fits on open ground clear of the regiments already
    /// set out; failing that, a narrower, deeper block; failing that, the best part-fit. Deterministic.
    /// </summary>
    public partial class WarSim
    {
        /// <summary>How far (cells) from the spot asked for a regiment may be set out.</summary>
        private const int StanceReach = 10;

        /// <summary>Per regiment: the spot the AI asked for and the one it was set out at (the AI then leaves it there).</summary>
        private readonly Dictionary<int, (float2 asked, float2 got)> _stance = new Dictionary<int, (float2, float2)>();

        /// <summary>Cells taken by the regiments set out so far in this deployment.</summary>
        private HashSet<int> _taken;

        /// <summary>Chooses the regiment's spot, facing and files at the start; sets Anchor, Facing, TargetFacing, Files.</summary>
        private void ChooseStance(Regiment r)
        {
            _taken ??= new HashSet<int>();
            var st = UnitStats.For(r.Type);
            int men = math.max(1, r.Alive);
            var asked = r.Anchor;
            var askedFace = math.normalizesafe(r.TargetFacing, new float2(0f, 1f));
            BuildFormField(r); // steps from the spot asked: the place must be reachable from it, and near by the streets
            float bestScore = float.MinValue;
            float2 bestAt = asked, bestFace = askedFace;
            int bestFiles = r.Files;
            // the block as asked, then narrower and deeper; near first, then farther; whole first, then the best part
            int[] tries = { r.Files, math.max(4, r.Files * 3 / 4), math.max(4, r.Files / 2) };
            for (int pass = 0; pass < 3 && bestScore == float.MinValue; pass++)
            {
                int reach = pass == 1 ? StanceReach * 2 : StanceReach;
                bool whole = pass < 2;
                for (int t = 0; t < tries.Length; t++)
                {
                    int files = math.min(tries[t], men);
                    int ranks = (men + files - 1) / files;
                    for (int turn = 0; turn <= 4; turn++)
                    {
                        // 0, +45, -45, +90, -90 degrees
                        float a = (turn + 1) / 2 * math.PI / 4f * (turn % 2 == 1 ? 1f : -1f);
                        float2 face = Rotate(askedFace, a);
                        for (int dz = -reach; dz <= reach; dz++)
                        for (int dx = -reach; dx <= reach; dx++)
                        {
                            if (dx * dx + dz * dz > reach * reach) continue;
                            var at = asked + new float2(dx, dz);
                            if (!Walkable(at) || _taken.Contains(CellOf(at))) continue;
                            int steps = PathSteps(r, at);
                            if (steps > reach * 2) continue; // round a block of houses is not "near"
                            // the nearest spot, the least turn and the block as asked first
                            float score = -steps * 0.04f - (turn + 1) / 2 * 0.06f - t * 0.25f;
                            if (whole)
                            {
                                if (score <= bestScore) continue;
                                if (BlockFits(at, face, files, ranks, st.Spacing, men, true) < 0.98f) continue;
                            }
                            else
                            {
                                if (score + 3f <= bestScore) continue;
                                score += 3f * BlockFits(at, face, files, ranks, st.Spacing, men, false);
                                if (score <= bestScore) continue;
                            }
                            bestScore = score;
                            bestAt = at;
                            bestFace = face;
                            bestFiles = files;
                        }
                    }
                    if (whole && bestScore > float.MinValue) break; // the widest block that fits
                }
            }
            if (bestScore > float.MinValue)
            {
                r.Anchor = bestAt;
                r.Facing = r.TargetFacing = bestFace;
                r.Files = bestFiles;
            }
            _stance[r.Id] = (asked, r.Anchor);
            // its cells are taken for the next one (with a cell to spare around it)
            int ranksNow = (men + r.Files - 1) / r.Files;
            var right = new float2(r.Facing.y, -r.Facing.x);
            for (int k = -1; k <= ranksNow + 1; k++)
            for (int f = -1; f <= r.Files; f++)
            {
                float x = (f - (r.Files - 1) * 0.5f) * st.Spacing;
                var p = r.Anchor + right * x - r.Facing * (k * st.Spacing + 0.25f);
                _taken.Add(CellOf(p));
            }
        }

        /// <summary>Share of a block's places (files x ranks behind `at`, facing `face`) on open, untaken ground.</summary>
        private float BlockFits(float2 at, float2 face, int files, int ranks, float spacing, int men, bool strict)
        {
            var right = new float2(face.y, -face.x);
            int ok = 0, bad = 0, allowBad = strict ? men / 50 : int.MaxValue; // a man or two in fifty may stand a little off
            for (int k = 0; k < ranks; k++)
            {
                int inRank = math.min(files, men - k * files);
                for (int f = 0; f < inRank; f++)
                {
                    float x = (f - (inRank - 1) * 0.5f) * spacing;
                    var p = at + right * x - face * (k * spacing + 0.25f);
                    if (Walkable(p) && (_taken == null || !_taken.Contains(CellOf(p)))) ok++;
                    else if (++bad > allowBad) return 0f;
                }
            }
            return ok / (float)math.max(1, men);
        }

        private static float2 Rotate(float2 v, float a)
        {
            math.sincos(a, out float s, out float c);
            return new float2(v.x * c - v.y * s, v.x * s + v.y * c);
        }

        /// <summary>The AI asked for `at` and the regiment was set out near it (ChooseStance): it is there.</summary>
        private bool SetOutFor(Regiment r, float2 at) =>
            _stance.TryGetValue(r.Id, out var v) && math.distance(v.asked, at) < 4f && math.distance(r.Destination, v.got) < 1f;
    }
}
