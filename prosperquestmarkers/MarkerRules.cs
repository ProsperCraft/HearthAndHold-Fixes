using HearthAndHold.Core.Settlements;

namespace ProsperQuestMarkers;

public enum MarkerState { None, Active, Ready }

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
            if (mine.Kind is not (QuestKind.Escort or QuestKind.Mystery))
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
        return state;
    }
}
