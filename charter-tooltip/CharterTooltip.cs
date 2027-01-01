using System;
using System.Text;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace ProsperCraft;

public sealed class CharterTooltip : ModSystem
{
    private Harmony patch;

    public override void StartClientSide(ICoreClientAPI api)
    {
        if (api.ModLoader.GetMod("hearthandhold")?.Info.Version is not ("0.11.2" or "0.11.3")) return;
        var type = api.ClassRegistry.GetItemClass("HHTownCharter");
        if (type?.FullName == "HearthAndHold.Items.ItemTownCharter")
            Attach(type);
    }

    internal void Attach(Type type)
    {
        var method = AccessTools.DeclaredMethod(type, nameof(Item.GetHeldItemInfo),
            new[] { typeof(ItemSlot), typeof(StringBuilder), typeof(IWorldAccessor), typeof(bool) });
        if (method == null || patch != null) return;
        patch = new Harmony("prospercraft.chartertooltip");
        patch.Patch(method, postfix: new HarmonyMethod(typeof(CharterTooltip), nameof(AfterTooltip)));
    }

    private static void AfterTooltip(Item __instance, StringBuilder __1)
    {
        if (__instance.Code?.Domain != "hearthandhold" || __instance.Code.Path != "towncharter") return;
        var spacing = __instance.Attributes?["spacing"].AsInt(200) ?? 200;
        var formatted = Lang.Get("hearthandhold:itemdesc-towncharter", spacing);
        RemoveDuplicate(__1, __instance.GetItemDescText(), formatted);
    }

    internal static void RemoveDuplicate(StringBuilder text, string standard, string formatted)
    {
        if (string.IsNullOrWhiteSpace(standard) || string.IsNullOrWhiteSpace(formatted)) return;
        string original = text.ToString();
        int last = original.LastIndexOf(formatted, StringComparison.Ordinal);
        if (last < standard.Length) return;
        int first = original.LastIndexOf(standard, last - 1, StringComparison.Ordinal);
        if (first < 0 || (first > 0 && original[first - 1] != '\n')) return;
        // Remove only the earlier vanilla line. Keep the mod attribution and formatted text.
        text.Remove(first, standard.Length);
    }

    public override void Dispose()
    {
        patch?.UnpatchAll(patch.Id);
        patch = null;
        base.Dispose();
    }
}
