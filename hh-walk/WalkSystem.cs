using HarmonyLib;
using HearthAndHold.Villages;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Server;

namespace ProsperCraft.HHWalk;

public sealed class WalkSystem : ModSystem
{
    Harmony? patch;
    public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;
    public override void StartServerSide(ICoreServerAPI api)
    {
        if (api.ModLoader.GetMod("hearthandhold")?.Info.Version is not ("0.11.2" or "0.11.3")) return;
        patch = new Harmony("prospercraft.hhwalk");
        Install(patch);
        api.Logger.Notification("[HHWalk] Adult routine animation correction enabled.");
    }

    public static void Install(Harmony patch) =>
        patch.Patch(typeof(AiTaskHHRoutine).GetConstructors().Single(),
            prefix: new HarmonyMethod(typeof(WalkSystem), nameof(BeforeTask)));

    // Supply the real clip before the base AI task builds its animation metadata.
    static void BeforeTask(EntityAgent __0, ref JsonObject __1)
    {
        if (__0?.Code?.Domain == "hearthandhold")
            __1 = Correct(__0.Code.Path, __1);
    }

    public static JsonObject Correct(string path, JsonObject task)
    {
        if (!path.StartsWith("villagerrace-", StringComparison.Ordinal)
            || task["animation"].AsString() != "idle1") return task;
        var copy = task.Clone();
        copy.Token!["animation"] = "walk";
        return copy;
    }

    public override void Dispose() => patch?.UnpatchAll(patch.Id);
}
