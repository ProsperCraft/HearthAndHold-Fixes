namespace ProsperCraft.HHWindowFix;

public static class WindowRules
{
    /// <summary>
    /// Hearth &amp; Hold gives a window the axis its wall runs along (North = a wall running north-south) and maps
    /// North/South to the "-ns" pane. In the base game the "-ns" pane is the one placed in a wall running
    /// east-west (BlockGlassPane picks "ns" when the west and east neighbours are solid; its shape is rotated 90
    /// degrees so the glass spans east-west). Swapping the axis suffix puts the pane in line with its wall.
    /// </summary>
    public static string Swap(string pattern)
    {
        if (pattern.EndsWith("-ns", StringComparison.Ordinal)) return pattern[..^3] + "-ew";
        if (pattern.EndsWith("-ew", StringComparison.Ordinal)) return pattern[..^3] + "-ns";
        return pattern;
    }

    public static bool IsPane(string pattern) => pattern.StartsWith("glasspane-", StringComparison.Ordinal);
}

public static class PaneRepair
{
    /// <summary>
    /// The pane axis a window should have, from what is beside it: the wall continues on both sides along the
    /// wall's axis (a solid block or another pane), while at most one side across it is blocked (furniture).
    /// Returns "ns" for a wall running east-west, "ew" for one running north-south, or null when unclear.
    /// This matches the base game's own rule for placing a pane (BlockGlassPane.OrientForPlacement).
    /// </summary>
    public static string? WantedAxis(int westEastWallLike, int northSouthWallLike)
    {
        if (westEastWallLike == 2 && northSouthWallLike <= 1) return "ns";
        if (northSouthWallLike == 2 && westEastWallLike <= 1) return "ew";
        return null;
    }

    /// <summary>The horizontal box scanned around a building's anchor, in blocks.</summary>
    public const int Radius = 20, Below = 6, Above = 24;
}
