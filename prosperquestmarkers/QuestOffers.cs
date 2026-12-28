using System.Reflection;
using HearthAndHold.Core.Dialogue;
using HearthAndHold.Core.Settlements;
using HearthAndHold.Settlements;
using HearthAndHold.Villages;
using Vintagestory.API.Server;

namespace ProsperQuestMarkers;

/// <summary>Which villagers would offer a player a quest right now. It puts Hearth and Hold's own question to its own quest board,
/// with the same facts a conversation uses, so a marker never promises work that is not there. Nothing is changed or accepted by asking.</summary>
public sealed class QuestOffers
{
    /// <summary>An answer is good for this long. Quests, threats and prices change by the day, not by the second.</summary>
    public const long KeepMs = 15000;
    /// <summary>The most time one pass over all players may take. The rest waits for the next second.</summary>
    public const double BudgetMs = 4;
    static readonly MethodInfo? Facts = typeof(DialogueServer).GetMethod("Facts", BindingFlags.Instance | BindingFlags.NonPublic);
    static readonly FieldInfo? Context = typeof(DialogueServer).GetField("_ctx", BindingFlags.Instance | BindingFlags.NonPublic);
    static readonly FieldInfo? Settlements = typeof(DialogueServer).GetField("_settlements", BindingFlags.Instance | BindingFlags.NonPublic);
    readonly ICoreServerAPI api;
    readonly Dictionary<(string player, int villager), (MarkerState offer, long at)> known = new();
    readonly System.Diagnostics.Stopwatch spent = new();
    bool broken;
    public int Asked { get; private set; }
    public double TotalMs { get; private set; }

    public QuestOffers(ICoreServerAPI api) => this.api = api;

    /// <summary>Call once per pass, before the players are looked at.</summary>
    public void Begin() => spent.Reset();

    public void Forget(string player)
    {
        foreach (var key in known.Keys.Where(k => k.player == player).ToArray()) known.Remove(key);
    }

    /// <summary>Asks the board again about the villagers whose answer is missing or old, for as long as the time allows.</summary>
    public void Refresh(IServerPlayer player, IEnumerable<HHVillager> villagers)
    {
        if (broken || DialogueServer.Current is not { } server) return;
        long now = api.World.ElapsedMilliseconds;
        var due = villagers.Where(v => v.VillagerId > 0)
            .Select(v => (v, at: known.TryGetValue((player.PlayerUID, v.VillagerId), out var k) ? k.at : long.MinValue))
            .Where(t => t.at == long.MinValue || now - t.at >= KeepMs).OrderBy(t => t.at).ToList();
        foreach (var (npc, _) in due)
        {
            if (spent.Elapsed.TotalMilliseconds >= BudgetMs) return;
            spent.Start();
            var before = spent.Elapsed;
            try { known[(player.PlayerUID, npc.VillagerId)] = (Ask(server, player, npc), now); Asked++; }
            catch (Exception e)
            {
                broken = true;
                known.Clear();
                api.Logger.Warning("[QuestMarkers] Markers for available quests are off until the next start, the others still work: {0}", e);
                return;
            }
            finally { spent.Stop(); TotalMs += (spent.Elapsed - before).TotalMilliseconds; }
        }
    }

    public MarkerState For(string player, int villager) => known.TryGetValue((player, villager), out var k) ? k.offer : MarkerState.None;

    MarkerState Ask(DialogueServer server, IServerPlayer player, HHVillager npc)
    {
        if (Facts == null || Context?.GetValue(server) is not HearthAndHold.Infrastructure.HHContext context) throw new MissingMemberException("DialogueServer.Facts");
        if (!context.IsOn("Quests")) return MarkerState.None;
        if (Settlements?.GetValue(server) is not SettlementSystem settlements) throw new MissingMemberException("DialogueServer._settlements");
        if (settlements.Model is not { } model) return MarkerState.None;
        lock (settlements.Lock)
        {
            var villager = model.GetVillager(npc.VillagerId);
            var town = villager == null ? null : model.GetSettlement(villager.SettlementId);
            if (villager is not { Alive: true } || town == null || town.IsDead) return MarkerState.None;
            var facts = (DialogueFacts)Facts.Invoke(server, new object?[] { villager, player, npc })!;
            return Offers(model, server.QuestsForTower, town, villager, player.PlayerUID, facts);
        }
    }

    /// <summary>The same call and the same conditions as "Is there anything I can help with?" in a conversation.</summary>
    public static MarkerState Offers(SettlementModel model, QuestState state, Settlement town, Villager villager, string player, DialogueFacts facts)
    {
        // Someone who already gave this player a quest talks about that one first.
        if (state.Quests.Any(q => q.PlayerUid == player && q.GiverId == villager.Id && q.Status is QuestStatus.Active or QuestStatus.Ready)) return MarkerState.None;
        // HH writes down the day it first met a player when it is asked this. Ask it on a copy, so a marker never starts that clock.
        var copy = new QuestState { FirstSeen = new Dictionary<string, long>(state.FirstSeen) };
        if (Law.QuarantineLeft(copy, town, model.CultureOf(town), player, facts.Day) > 0) return MarkerState.None;
        var places = facts.Places.Select(p => new QuestPlace(p.Kind, p.X, p.Z, p.Name)).ToList();
        return QuestBoard.Offer(town, villager, model.ResidentsOf(town).Count(), facts.Threats, state, player, facts.Day, places, model) != null ? MarkerState.Available : MarkerState.None;
    }
}
