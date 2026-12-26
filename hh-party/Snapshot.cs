using ProtoBuf;
using HearthAndHold.Core.Settlements;
using HearthAndHold.Villages;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace ProsperCraft.HHParty;

[ProtoContract]
public sealed class Snapshot
{
    [ProtoMember(1)] public string[] Rows { get; set; } = [];
    [ProtoMember(2)] public long[] Active { get; set; } = [];
    [ProtoMember(3)] public long[] Ready { get; set; } = [];
}

public sealed partial class PartySystem
{
    long nextLog;
    void Tick(float dt)
    {
        foreach (var p in api.World.AllOnlinePlayers.OfType<IServerPlayer>())
        {
            if (roster.Get(p.PlayerUID) == null || BotId(p.PlayerUID) || Online(p.PlayerUID) == null) continue;
            try
            {
                var members = Others(p).ToArray();
                var quests = Quests().Where(q => Open(q) && members.Any(m => m.PlayerUID == q.PlayerUid)).ToArray();
                var active = new List<long>();
                var ready = new List<long>();
                var held = new Dictionary<(string, QuestKind), double>();
                if (quests.Length > 0)
                    foreach (var e in api.World.GetEntitiesAround(p.Entity.Pos.XYZ, 48, 48, e => e is HHVillager && e.Alive))
                    {
                        if (e is not HHVillager npc || npc.Bandit || npc.Raider || npc.WatchedAttributes.GetInt("hhRoad") > 0 ||
                            e.Pos.Dimension != p.Entity.Pos.Dimension || active.Count + ready.Count >= 64) continue;
                        bool match = false, turnIn = false;
                        foreach (var q in quests)
                        {
                            if (q.Kind == QuestKind.Letter && q.TargetSettlementId == npc.SettlementId) { turnIn = true; break; }
                            if (q.GiverId != npc.VillagerId) continue;
                            match = true;
                            if (q.Kind is QuestKind.Escort or QuestKind.Mystery) continue;
                            if (q.IsDelivery)
                            {
                                var key = (q.PlayerUid, q.Kind);
                                if (!held.TryGetValue(key, out double value))
                                {
                                    value = Held(members.First(m => m.PlayerUID == q.PlayerUid), q.Kind);
                                    held[key] = value;
                                }
                                turnIn |= value >= q.Needed;
                            }
                            else turnIn |= q.Status == QuestStatus.Ready;
                        }
                        if (turnIn) ready.Add(e.EntityId);
                        else if (match) active.Add(e.EntityId);
                    }
                var packet = new Snapshot { Rows = members.Select(m => Row(p, m)).ToArray(), Active = active.ToArray(), Ready = ready.ToArray() };
                api.Network.GetChannel(Channel).SendPacket(packet, p);
            }
            catch (Exception ex)
            {
                if (api.World.ElapsedMilliseconds >= nextLog)
                {
                    nextLog = api.World.ElapsedMilliseconds + 60000;
                    api.Logger.Warning("[HHParty] HUD update skipped {0}", ex.Message);
                }
            }
        }
    }

    static string Row(IServerPlayer viewer, IServerPlayer m)
    {
        var attr = m.Entity.WatchedAttributes.GetTreeAttribute("health");
        string hp = !m.Entity.Alive ? "down" : attr == null ? "?" :
            $"{attr.GetFloat("currenthealth"):0}/{attr.GetFloat("maxhealth"):0} hp";
        var here = viewer.Entity.Pos;
        var there = m.Entity.Pos;
        string range = here.Dimension == there.Dimension ? $"{Math.Sqrt(here.SquareDistanceTo(there)):0} m" : "away";
        return $"{m.PlayerName}   {hp}   {range}";
    }
    static double Held(IServerPlayer m, QuestKind k)
    {
        double total = 0;
        m.Entity.WalkInventory(slot =>
        {
            if (slot is not ItemSlotCreative && slot.Inventory is InventoryBasePlayer && slot.Itemstack?.Collectible?.Code is { } code)
                total += QuestBoard.Worth(k, code.Path) * slot.StackSize;
            return true;
        });
        return total;
    }
}
