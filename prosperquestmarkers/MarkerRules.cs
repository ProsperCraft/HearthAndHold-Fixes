using HearthAndHold.Core.Settlements;

namespace ProsperQuestMarkers;

/// <summary>In order of importance: the highest one wins, and is drawn on top.</summary>
public enum MarkerState { None, Available, Active, Ready }

public static class MarkerRules
{
    /// <summary>Whether a marker's middle is on the visible part of the map.</summary>
    public static bool OnMap(double x, double y, double width, double height) => x >= 0 && y >= 0 && x <= width && y <= height;

    public static MarkerState ForVillager(IEnumerable<Quest> quests, string playerUid,
        int villagerId, int settlementId, IReadOnlyDictionary<QuestKind, double> held)
    {
        if (string.IsNullOrEmpty(playerUid) || villagerId <= 0 || settlementId <= 0) return MarkerState.None;
        // Match DialogueEngine.Mine: only its FIRST unfinished quest from this giver
        // is actionable, even when another quest from that giver is also ready.
        var mine = quests.FirstOrDefault(q => q.PlayerUid == playerUid && q.GiverId == villagerId
            && q.Status is QuestStatus.Active or QuestStatus.Ready);
        var state = MarkerState.None;
        if (mine != null)
        {
            state = MarkerState.Active;
            // An investigation is ready once everyone who saw something has been heard. Then its giver wants a name.
            if (mine.Kind == QuestKind.Mystery) state = mine.Status == QuestStatus.Ready ? MarkerState.Ready : state;
            else if (mine.Kind != QuestKind.Escort)
            {
                bool ready = mine.IsDelivery
                    ? held.TryGetValue(mine.Kind, out var amount) && amount >= mine.Needed
                    : mine.Status == QuestStatus.Ready;
                if (ready) state = MarkerState.Ready;
            }
        }
        // HH permits an active letter to be delivered to any resident of its
        // destination town; that dialogue option is independent of Mine().
        if (quests.Any(q => q.PlayerUid == playerUid && q.Kind == QuestKind.Letter
            && q.Status == QuestStatus.Active && q.TargetSettlementId == settlementId))
            state = MarkerState.Ready;
        if (quests.Any(q => q.PlayerUid == playerUid && q.SettlementId == settlementId && ToQuestion(q).Contains(villagerId)))
            state = MarkerState.Ready;
        return state;
    }

    /// <summary>Who to question next in an investigation. The giver names the first witness and each witness names the next one,
    /// so only people the player has already been sent to are marked. The culprit and later witnesses stay secret.</summary>
    public static IEnumerable<int> ToQuestion(Quest q)
    {
        if (q.Kind != QuestKind.Mystery || q.Status != QuestStatus.Active || q.Witnesses == null) yield break;
        for (int i = 0; i < q.Witnesses.Count; i++)
            if ((i == 0 || q.Heard?.Contains(q.Witnesses[i - 1]) == true) && q.Heard?.Contains(q.Witnesses[i]) != true) yield return q.Witnesses[i];
    }

    /// <summary>"!" for a quest not taken yet, "?" for one already taken.</summary>
    public static string Sign(MarkerState state) => state == MarkerState.Available ? "!" : "?";

    /// <summary>Yellow when there is something to do here now, silver while the quest is still open.</summary>
    public static bool Yellow(MarkerState state) => state != MarkerState.Active;
}
