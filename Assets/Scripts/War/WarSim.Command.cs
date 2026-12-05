using System.Collections.Generic;
using Unity.Mathematics;

namespace HordeSimulator.War
{
    /// <summary>
    /// The AI commands at a man's pace (2026-12-05, Yavuz: "while I pick two or three regiments and make a plan, it
    /// has given every one of its regiments an order"). Each order the AI gives costs a command; a command comes
    /// back every CommandEvery seconds, at most CommandBurst saved up. Orders given in one thinking round to the same
    /// place (within CommandArea cells) or against the same enemy regiment are one command: several regiments picked
    /// and sent together, as the player does. An order it cannot give now it gives in a later round (it thinks again
    /// every round). Free: setting out before the battle (ArrangeDefense) and sounding the retreat; the steps of a
    /// sally once it has begun. The player's orders are never limited. Deterministic (battle time only).
    /// </summary>
    public partial class WarSim
    {
        /// <summary>Seconds per command, and the most saved up.</summary>
        public float CommandEvery = 2.5f;
        public int CommandBurst = 3;
        /// <summary>Orders to places this near each other (cells) in one round are one command.</summary>
        private const float CommandArea = 12f;
        /// <summary>Off: the AI orders as fast as it thinks (tests of its tactics).</summary>
        public bool CommandLimit = true;

        private readonly float[] _cmdTokens = { 3f, 3f };
        private readonly float[] _cmdAt = new float[2];
        private readonly HashSet<long>[] _cmdKeys = { new HashSet<long>(), new HashSet<long>() };
        private bool _cmdFree;
        private bool _aiThinking; // only the AI's own orders are counted (the player's never)

        /// <summary>Commands this side's AI has now (for the screen).</summary>
        public float CommandsLeft(int team) => _cmdTokens[team];

        /// <summary>A new thinking round: commands come back with the time gone by; the round's groups start empty.</summary>
        private void BeginCommands(int team)
        {
            _cmdTokens[team] = math.min(CommandBurst, _cmdTokens[team] + (Time - _cmdAt[team]) / math.max(0.01f, CommandEvery));
            _cmdAt[team] = Time;
            _cmdKeys[team].Clear();
        }

        /// <summary>
        /// The AI may send r to `at` now (a command, or one already given this round to that place). A `minor` order
        /// (shuffling a regiment to a better spot) is given only with a command to spare: one is always kept for
        /// meeting the enemy.
        /// </summary>
        private bool Cmd(Regiment r, float2 at, bool minor = false) => CmdKey(r.Team, AreaKey(at), minor);

        /// <summary>For an order that may fail (no spot for it): may it be given (CmdCan), and the command paid once it was (CmdUse).</summary>
        private bool CmdCan(Regiment r, float2 at) => CmdKey(r.Team, AreaKey(at), false, false);
        private void CmdUse(Regiment r, float2 at) => CmdKey(r.Team, AreaKey(at), false, true);
        private bool CmdCanOn(Regiment r, int target) => CmdKey(r.Team, (2L << 40) | (uint)target, false, false);
        private void CmdUseOn(Regiment r, int target) => CmdKey(r.Team, (2L << 40) | (uint)target, false, true);

        private static long AreaKey(float2 at) =>
            (1L << 40) | ((long)math.floor(at.x / CommandArea) << 20) | (long)math.floor(at.y / CommandArea);

        /// <summary>The AI may set r on enemy regiment `target` now.</summary>
        private bool CmdOn(Regiment r, int target) => CmdKey(r.Team, (2L << 40) | (uint)target);

        private bool CmdKey(int team, long key, bool minor = false, bool spend = true)
        {
            if (!CommandLimit || _cmdFree || !_aiThinking) return true;
            if (_cmdKeys[team].Contains(key)) return true;
            if (_cmdTokens[team] < (minor ? 2f : 1f)) return false;
            if (!spend) return true;
            _cmdTokens[team] -= 1f;
            _cmdKeys[team].Add(key);
            return true;
        }
    }
}
