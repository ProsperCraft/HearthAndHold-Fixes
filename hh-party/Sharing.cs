using System.Reflection;
using HarmonyLib;
using HearthAndHold;
using HearthAndHold.Core.Settlements;
using HearthAndHold.Settlements;
using HearthAndHold.Villages;
using Vintagestory.API.Server;

namespace ProsperCraft.HHParty;

public sealed partial class PartySystem
{
    const int Radius = 64;
    [ThreadStatic] static bool relaying;
    static MethodInfo journal = null!, pay = null!;
    public static void Install(Harmony h)
    {
        HarmonyMethod Hook(string name) => new(typeof(PartySystem), name);
        journal = AccessTools.Method(typeof(DialogueServer), "Journal") ?? throw new MissingMethodException("Journal");
        pay = AccessTools.Method(typeof(DialogueServer), "GiveMoney") ?? throw new MissingMethodException("GiveMoney");
        foreach (string name in new[] { "PredatorKilled", "MonsterKilled", "RaiderKilled", "PatrolStep", "RumourStep" })
            h.Patch(AccessTools.Method(typeof(QuestBoard), name), postfix: Hook(nameof(Progress)));
        h.Patch(AccessTools.Method(typeof(DialogueServer), "QuestDone"), prefix: Hook(nameof(Split)), postfix: Hook(nameof(Reward)));
    }

    // Run the native location and eligibility tests with the actual event coordinates.
    public static List<Quest> Apply(string method, QuestState state, string id, double x, double z) => method switch
    {
        "PredatorKilled" => QuestBoard.PredatorKilled(state, id, x, z),
        "MonsterKilled" => QuestBoard.MonsterKilled(state, id, x, z),
        "RaiderKilled" => QuestBoard.RaiderKilled(state, id, x, z),
        "PatrolStep" => QuestBoard.PatrolStep(state, id, x, z),
        "RumourStep" => QuestBoard.RumourStep(state, id, x, z),
        _ => []
    };
    static void Progress(MethodBase __originalMethod, QuestState state, string playerUid, double x, double z)
    {
        var self = current;
        if (relaying || self == null || self.roster.Get(playerUid) == null || self.Online(playerUid) is not { } actor
            || DialogueServer.Current is not { } dialogue || !ReferenceEquals(state, dialogue.QuestsForTower)) return;
        try
        {
            relaying = true;
            foreach (var m in self.Others(actor).Where(m => Near(actor, m, Radius)))
            {
                foreach (var q in Apply(__originalMethod.Name, state, m.PlayerUID, x, z))
                {
                    self.Tell(m, $"{actor.PlayerName} helped with {q.Kind} ({q.Done}/{q.Needed}).");
                    journal.Invoke(dialogue, [q, null, m, 0]);
                }
            }
        }
        catch (Exception e) { self.api.Logger.Warning("[HHParty] Shared objective update failed {0}", e.Message); }
        finally { relaying = false; }
    }

    sealed record Payment(IServerPlayer[] Others, int Total);
    // The purse has already been debited exactly once by QuestBoard.Complete.
    static void Split(IServerPlayer player, Quest q, ref int paid, out Payment? __state)
    {
        __state = null;
        var self = current;
        if (self == null || q.PlayerUid != player.PlayerUID || q.Status != QuestStatus.Completed ||
            q.ForCrime || self.roster.Get(player.PlayerUID) == null || paid < 0) return;
        var nearby = self.Others(player).Where(m => Near(player, m, Radius)).ToArray();
        if (nearby.Length == 0) return;
        __state = new(nearby, paid);
        paid = Roster.Share(paid, nearby.Length + 1, 0);
    }
    static void Reward(DialogueServer __instance, IServerPlayer player, Quest q, Payment? __state)
    {
        var self = current;
        if (self == null || __state == null) return;
        var mod = self.api.ModLoader.GetModSystem<HearthAndHoldMod>();
        var settlements = mod.Systems.OfType<SettlementSystem>().Single();
        int count = __state.Others.Length + 1;
        for (int index = 0; index < count; index++)
        {
            var m = index == 0 ? player : __state.Others[index - 1];
            int share = Roster.Share(__state.Total, count, index);
            if (index != 0)
            {
                Settlement? mint;
                (int coins, string? metal, int gears) amount = (0, null, share);
                lock (settlements.Lock)
                {
                    var model = settlements.Model!;
                    mint = model.GetSettlement(q.Kind == QuestKind.Letter ? q.TargetSettlementId : q.SettlementId);
                    foreach (int id in new[] { q.SettlementId, mint?.Id ?? q.SettlementId }.Distinct())
                        if (model.GetSettlement(id) is { } town)
                            town.Standing[m.PlayerUID] = Math.Min(100, town.Standing.GetValueOrDefault(m.PlayerUID) + q.RewardStanding);
                    if (mint != null && mod.Context?.IsOn("Trade") == true && share > 0)
                        amount = Coinage.SplitReward(mint, model, share);
                }
                if (share > 0) pay.Invoke(__instance, [m, amount.gears, mint, amount.coins, amount.metal]);
            }
            self.Tell(m, $"{q.Kind} complete • your share {share} of {__state.Total} gears • standing +{q.RewardStanding:0.#} (up to 100).");
        }
    }
}
