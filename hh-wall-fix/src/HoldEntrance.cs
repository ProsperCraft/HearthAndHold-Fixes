using System.Reflection;
using HarmonyLib;
using HearthAndHold.Core.Building;

namespace ProsperCraft.HHWallFix;

/// <summary>
/// The stairs of an underground hold need three open cells above every step. Hearth &amp; Hold's gatehouse back wall fills the
/// third one above the second step, so nobody can walk in or out upright. Only those three blocks are left out.
/// </summary>
public static class HoldEntrance
{
    public const string Kind = HoldGenerator.Hold;
    const int Step = -2, Brick = Step + 3;

    public static MethodInfo? Target() => AccessTools.Method(typeof(HoldGenerator), nameof(HoldGenerator.Generate));

    public static void Postfix(BuildPlan __result)
    {
        foreach (var c in Cells(__result)) __result.Remove(c.X, c.Y, c.Z);
    }

    /// <summary>The wall blocks that hang too low, as Hearth &amp; Hold planned them, whether or not the plan is already corrected. Works for turned plans too.</summary>
    public static List<PlanBlock> Cells(BuildPlan plan) =>
        [.. plan.Blocks.Where(s => s.Role == BlockRole.DungeonStairs && s.Y == Step).Select(s => plan.Get(s.X, Brick, s.Z))
            .OfType<PlanBlock>().Where(c => c.Role is BlockRole.Wall or BlockRole.Air).Select(c => c with { Role = BlockRole.Wall })];
}
