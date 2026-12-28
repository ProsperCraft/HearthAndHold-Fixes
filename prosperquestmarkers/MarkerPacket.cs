using ProtoBuf;

namespace ProsperQuestMarkers;

[ProtoContract]
public sealed class MarkerPacket
{
    public const int MaxMarkers = 64;
    [ProtoMember(1)] public long[] EntityIds { get; set; } = Array.Empty<long>();
    [ProtoMember(2)] public int[] States { get; set; } = Array.Empty<int>();

    public Dictionary<long, MarkerState> ValidMarkers()
    {
        var result = new Dictionary<long, MarkerState>();
        if (EntityIds == null || States == null || EntityIds.Length != States.Length
            || EntityIds.Length > MaxMarkers) return result;
        for (int i = 0; i < EntityIds.Length; i++)
        {
            if (EntityIds[i] <= 0 || States[i] is < (int)MarkerState.Available or > (int)MarkerState.Ready) continue;
            var state = (MarkerState)States[i];
            if (!result.TryGetValue(EntityIds[i], out var previous) || state > previous)
                result[EntityIds[i]] = state;
        }
        return result;
    }
}
