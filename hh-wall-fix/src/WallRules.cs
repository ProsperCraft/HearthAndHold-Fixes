using HearthAndHold.Core.Building;

namespace ProsperCraft.HHWallFix;

public static class WallRules
{
    /// <summary>One loose brick lying on the ground. The game lists it as a block, but it cannot make a wall.</summary>
    public const string LooseBrick = "peatbrick";
    /// <summary>Hearth &amp; Hold's own second choice for this wall.</summary>
    public const string Instead = "cob-none";

    public static string[] Fix(string[] patterns)
    {
        if (!patterns.Contains(LooseBrick)) return patterns;
        var rest = patterns.Where(p => p != LooseBrick).ToArray();
        return rest.Length > 0 ? rest : [Instead];
    }

    /// <summary>What Hearth &amp; Hold builds this part of the house from, or null if it is not a wall. Same choice as BlockPalette.Patterns.</summary>
    public static string? Material(BlockRole role, StyleProfile s) => role switch
    {
        BlockRole.Wall or BlockRole.RoofDeck => s.WallMaterial,
        BlockRole.Gable => s.GableMaterial.Length > 0 ? s.GableMaterial : s.WallMaterial,
        BlockRole.Plinth => s.AccentMaterial.Length > 0 ? s.AccentMaterial : s.WallMaterial,
        BlockRole.Chimney => s.ChimneyMaterial,
        _ => null
    };

    public static bool Affected(StyleProfile s) =>
        s.WallMaterial == LooseBrick || s.GableMaterial == LooseBrick || s.AccentMaterial == LooseBrick || s.ChimneyMaterial == LooseBrick;
}
