using HearthAndHold.Building;
using HearthAndHold.Core.Building;
using HearthAndHold.Core.Villages;

namespace ProsperCraft.HHCryptEntrance;

/// <summary>What is wrong with a crypt that already stands, worked out from its own seed. Knows nothing about the world.</summary>
public static class CryptRepair
{
    /// <summary>The crypt as it should be. New holds the cells of the missing stairway, Shift how far the origin moves.</summary>
    public sealed record Opening(BuildPlan Plan, (int X, int Z) Shift, List<PlanBlock> New);

    /// <summary>Sealed by the bug: the default nobody set. A crypt that is meant to be buried holds 1, an open one 0.</summary>
    public static bool WronglySealed(PlacedBuilding part) => part.Kind == DungeonGenerator.Crypt && part.Beds == CryptEntranceSystem.UnsetBeds && part.Beds > 1;

    /// <summary>
    /// The sealed and the open crypt of one seed share every room. They differ only at the top of the stairs, but turning a plan
    /// also moves its corner, so both are lined up by their entrance.
    /// </summary>
    public static Opening Open(PlacedBuilding part)
    {
        var copy = part.PlanCopy();
        copy.Beds = 0;
        BuildPlan sealedPlan = part.Plan(), open = copy.Plan();
        Marker a = sealedPlan.MarkersOf(MarkerKind.Entrance).First(), b = open.MarkersOf(MarkerKind.Entrance).First();
        (int X, int Z) shift = (a.X - b.X, a.Z - b.Z);
        var changed = open.Blocks.Where(c => sealedPlan.Get(c.X + shift.X, c.Y, c.Z + shift.Z) is not { } old || old.Role != c.Role).ToList();
        return new(open, shift, changed);
    }

    /// <summary>
    /// Every spot through which water could run into the new stairway: the open cells above ground, and whatever touches the
    /// stairway without a wall between. Below ground the crypt brings its own walls, so the sea beside it does no harm.
    /// </summary>
    public static IEnumerable<(int X, int Y, int Z)> OpenSides(Opening opening)
    {
        HashSet<(int, int, int)> sides = [];
        foreach (var c in opening.New.Where(c => c.Role == BlockRole.Air))
        {
            if (c.Y > 0) sides.Add((c.X, c.Y, c.Z));
            foreach (var (dx, dy, dz) in new[] { (1, 0, 0), (-1, 0, 0), (0, 0, 1), (0, 0, -1), (0, 1, 0) })
                if (opening.Plan.Get(c.X + dx, c.Y + dy, c.Z + dz) == null) sides.Add((c.X + dx, c.Y + dy, c.Z + dz));
        }
        return sides;
    }

    /// <summary>Reef that was generated after the crypt was planned. Hearth &amp; Hold takes it for something built and leaves it standing.</summary>
    public static bool IsReef(string? domain, string? path) => domain == "game" && path != null
        && (path.StartsWith("reefblock-", StringComparison.Ordinal) || path.StartsWith("reefstructure-", StringComparison.Ordinal) || path.StartsWith("coral-", StringComparison.Ordinal));

    /// <summary>The masonry a crypt is built from.</summary>
    public static bool IsMasonry(string? path) => path != null && (path.Contains("stonebrick", StringComparison.Ordinal) || path.Contains("cobble", StringComparison.Ordinal));
}
