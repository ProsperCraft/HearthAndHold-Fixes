using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using HearthAndHold.Core.Building;
using HearthAndHold.Core.Villages;
using HearthAndHold.Sites;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace ProsperCraft.HHCryptEntrance;

/// <summary>
/// Hearth &amp; Hold stores "this crypt is buried" as Beds &gt; 0 and sets Beds to 1 for the unlucky share. The others keep
/// PlacedBuilding's default of 2, so they count as buried too. This gives them 0 before their first plan is made.
/// </summary>
public sealed class CryptEntranceSystem : ModSystem
{
    public const string HarmonyId = "prospercraft.hhcryptentrance";
    /// <summary>What PlacedBuilding.Beds holds when nothing has set it.</summary>
    public static readonly int UnsetBeds = new PlacedBuilding().Beds;
    static readonly MethodInfo? MakePlan = AccessTools.Method(typeof(PlacedBuilding), nameof(PlacedBuilding.Plan), Type.EmptyTypes);
    Harmony? harmony;

    public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;

    public static MethodInfo? FindPlan() => AccessTools.Method(typeof(SiteSystem), nameof(SiteSystem.Plan), new[] { typeof(GeneratedSite) });

    public override void StartServerSide(ICoreServerAPI api)
    {
        try
        {
            harmony = new Harmony(HarmonyId);
            harmony.Patch(FindPlan() ?? throw new MissingMethodException("SiteSystem.Plan"),
                transpiler: new HarmonyMethod(typeof(CryptEntranceSystem), nameof(Transpile)));
            api.Logger.Notification("[HHCryptEntrance] Active: new crypts get their stairway to the surface.");
        }
        catch (Exception ex)
        {
            harmony?.UnpatchAll(HarmonyId);
            harmony = null;
            api.Logger.Error("[HHCryptEntrance] Hearth & Hold changed how it plans crypts; this fix is disabled. " + ex.Message);
        }
    }

    public override void Dispose()
    {
        harmony?.UnpatchAll(HarmonyId);
        harmony = null;
    }

    /// <summary>Only the site planner is changed, so crypts already in the save keep the plan they were built from.</summary>
    public static IEnumerable<CodeInstruction> Transpile(IEnumerable<CodeInstruction> code)
    {
        var list = code.ToList();
        int calls = 0;
        foreach (var c in list.Where(c => MakePlan != null && c.Calls(MakePlan)))
        {
            c.opcode = OpCodes.Call;
            c.operand = AccessTools.Method(typeof(CryptEntranceSystem), nameof(PlanNew));
            calls++;
        }
        if (calls == 0) throw new InvalidOperationException("no plan call found");
        return list;
    }

    public static BuildPlan PlanNew(PlacedBuilding part)
    {
        if (part.Kind == DungeonGenerator.Crypt && part.Beds == UnsetBeds && UnsetBeds > 1) part.Beds = 0;
        return part.Plan();
    }
}
