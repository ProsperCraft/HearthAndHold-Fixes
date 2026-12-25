using HarmonyLib;
using HearthAndHold;
using HearthAndHold.Core.Dialogue;
using HearthAndHold.Core.Settlements;
using HearthAndHold.Core.Text;
using HearthAndHold.Villages;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace ProsperCraft.HHRumourHints;

/// <summary>Replaces the stock rumour clue a villager gives with one built from the real place.</summary>
public sealed class RumourHintsSystem : ModSystem
{
    public const string HarmonyId = "prospercraft.hhrumourhints";
    static ICoreServerAPI? sapi;
    static bool reported;
    Harmony? harmony;

    public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;

    public static System.Reflection.MethodInfo? FindChoose() =>
        AccessTools.Method(typeof(DialogueEngine), nameof(DialogueEngine.Choose), new[] { typeof(DialogueSession), typeof(string), typeof(DialogueFacts) });

    public override void StartServerSide(ICoreServerAPI api)
    {
        var target = FindChoose();
        if (target == null)
        {
            api.Logger.Error("[HHRumourHints] Hearth & Hold changed its dialogue; rumour hints are disabled.");
            return;
        }
        sapi = api;
        reported = false;
        harmony = new Harmony(HarmonyId);
        harmony.Patch(target, postfix: new HarmonyMethod(typeof(RumourHintsSystem), nameof(ChoosePostfix)));
        api.Logger.Notification("[HHRumourHints] Active: villagers give true hints about rumoured places.");
    }

    public override void Dispose()
    {
        harmony?.UnpatchAll(HarmonyId);
        harmony = null;
        sapi = null;
    }

    public static void ChoosePostfix(DialogueReply __result, DialogueSession session, DialogueFacts f, SettlementModel ____model, ILocalizer ____loc)
    {
        // Set only when this answer was a rumour clue that narrowed the quest's circle.
        if (__result?.RumourNarrowed is not { Points.Count: 2, Heard: not null } quest) return;
        try
        {
            int line = __result.Lines.LastIndexOf(StockLine(quest, f, ____loc));
            if (line < 0) { Report("the stock clue was not found"); return; }
            __result.Lines[line] = HintRules.Hint(Gather(quest, session, f, ____model), quest.Heard.Count,
                (key, args) => ____loc.Get("hhrumourhints:" + key, args));
        }
        catch (Exception ex) { Report(ex.ToString()); }
    }

    /// <summary>The exact line Hearth &amp; Hold has just added, built the same way it does.</summary>
    static string StockLine(Quest q, DialogueFacts f, ILocalizer loc) =>
        loc.Get("dlg-rumour-clue-" + q.Heard!.Count % 3,
            loc.Get("dir-" + DialogueEngine.Direction(q.X - f.X, q.Z - f.Z)), MarkRadius(q));

    /// <summary>Same number as the map mark's label. The real place is at most 80% of the radius from the mark.</summary>
    static int MarkRadius(Quest q) => (int)Math.Round(q.Radius / 10.0) * 10;

    static PlaceFacts Gather(Quest q, DialogueSession session, DialogueFacts f, SettlementModel model)
    {
        int x = q.Points![0], z = q.Points[1];
        int home = model.GetVillager(session.VillagerId)?.SettlementId ?? 0;
        var facts = new PlaceFacts(f.X, f.Z, x, z, MarkRadius(q), Crypt: q.TargetName == "crypt");

        var nearest = model.Settlements.Values.Where(s => !s.IsDead && s.BlockX != 0)
            .MinBy(s => (s.BlockX - x) * (s.BlockX - x) + (s.BlockZ - z) * (s.BlockZ - z));
        if (nearest != null && nearest.Id != home && !string.IsNullOrEmpty(nearest.Name))
            facts = facts with { VillageName = nearest.Name, VillageX = nearest.BlockX, VillageZ = nearest.BlockZ };

        // Looked up when needed: Hearth & Hold builds its systems before this mod starts.
        var layer = sapi?.ModLoader.GetModSystem<HearthAndHoldMod>()?.Systems.OfType<VillageSystem>().FirstOrDefault()?.Layer;
        if (layer == null) { Report("Hearth & Hold's places were not found"); return facts; }
        // The settlement lock is already held here, so never wait long for a second one.
        if (!Monitor.TryEnter(layer.Lock, 50)) return facts;
        try
        {
            var parts = layer.State.Sites.FirstOrDefault(s => s.X == x && s.Z == z && s.Placed && !s.Abandoned)?.Parts
                .Where(p => p.Kind.StartsWith("ruin-", StringComparison.Ordinal)).ToList();
            var village = layer.State.Villages.FirstOrDefault(v => v.SettlementId == home);
            if (parts is not { Count: > 0 }) return facts;
            return facts with
            {
                Parts = parts.Select(p => p.Kind).ToList(),
                HeightDifference = village == null || facts.Crypt ? null : (int)Math.Round(parts.Average(p => p.Y)) - village.CenterY,
            };
        }
        finally { Monitor.Exit(layer.Lock); }
    }

    static void Report(string why)
    {
        if (reported) return;
        reported = true;
        sapi?.Logger.Warning("[HHRumourHints] Some hints fall back to simpler lines: {0}", why);
    }
}
