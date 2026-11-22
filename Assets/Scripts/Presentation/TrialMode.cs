namespace HordeSimulator.Presentation
{
    /// <summary>
    /// A self-contained trial mode (fire, war) owns the screen: the zombie game's views (castle, horde carpet,
    /// HUD, safe-zone colours) hide while one runs.
    /// </summary>
    public static class TrialMode
    {
        public static bool Active => FireTrial.Active || HordeSimulator.War.WarTrial.Active;
    }
}
