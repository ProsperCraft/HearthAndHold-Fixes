using HearthAndHold.Core.Settlements;
using HearthAndHold.Villages;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace ProsperQuestMarkers;

public sealed class ClientOptions { public bool Enabled { get; set; } = true; }

public sealed class QuestMarkersSystem : ModSystem
{
    public const string Channel = "prospercraft-hh-questmarkers";
    /// <summary>Overhead markers; the client filters these itself.</summary>
    public const double Range = 48;
    /// <summary>Map markers: as far as the server shows entities to a client, and about what the minimap covers.</summary>
    public const double MapRange = 128;
    ICoreServerAPI? server;
    ICoreClientAPI? client;
    QuestMarkerRenderer? renderer;
    long tick;
    int turn;
    long errorLoggedAt = -60000;
    QuestOffers? offers;
    public QuestOffers? Offers => offers;
    readonly Dictionary<string, (string signature, long sent)> sent = new();

    public override void Start(ICoreAPI api)
    {
        api.Network.RegisterChannel(Channel).RegisterMessageType<MarkerPacket>();
    }

    public override void StartServerSide(ICoreServerAPI api)
    {
        server = api;
        if (api.ModLoader.GetMod("hearthandhold")?.Info.Version is not ("0.11.2" or "0.11.3"))
        {
            api.Logger.Warning("[QuestMarkers] Expected Hearth & Hold 0.11.2 or 0.11.3; markers disabled until compatibility is checked.");
            return;
        }
        offers = new QuestOffers(api);
        api.Event.PlayerDisconnect += Disconnected;
        tick = api.Event.RegisterGameTickListener(Update, 1000);
        api.Logger.Notification("[QuestMarkers] Personal markers for available, active and finished quests enabled (48 blocks overhead, 128 on the map).");
    }

    void Disconnected(IServerPlayer player) { sent.Remove(player.PlayerUID); offers?.Forget(player.PlayerUID); }

    void Update(float dt)
    {
        if (server == null) return;
        // All reads and packet generation run on the server's main tick thread.
        var quests = DialogueServer.Current?.QuestsForTower.Quests ?? new List<Quest>();
        offers?.Begin();
        // Someone else goes first every second, so a busy village does not use up the time for everyone after it.
        var players = server.World.AllOnlinePlayers.OfType<IServerPlayer>().ToArray();
        if (players.Length > 0) turn = (turn + 1) % players.Length;
        foreach (var player in players.Skip(turn).Concat(players.Take(turn)))
        {
            try { SendFor(player, quests); }
            catch (Exception e)
            {
                if (server.World.ElapsedMilliseconds - errorLoggedAt < 60000) continue;
                errorLoggedAt = server.World.ElapsedMilliseconds;
                server.Logger.Warning("[QuestMarkers] Marker update skipped: {0}", e.Message);
            }
        }
    }

    void SendFor(IServerPlayer player, List<Quest> quests)
    {
        if (server == null || player.Entity == null) return;
        var owned = quests.Where(q => q.PlayerUid == player.PlayerUID
            && q.Status is QuestStatus.Active or QuestStatus.Ready).ToArray();
        var held = new Dictionary<QuestKind, double>();
        var kinds = owned.Where(q => q.IsDelivery).Select(q => q.Kind).Distinct().ToArray();
        foreach (var kind in kinds) held[kind] = 0;
        if (kinds.Length > 0)
            player.Entity.WalkInventory(slot =>
            {
                // Same eligible slots and Worth calculation as HH's delivery dialogue.
                if (slot is ItemSlotCreative || slot.Inventory is not InventoryBasePlayer
                    || slot.Itemstack?.Collectible?.Code == null) return true;
                foreach (var kind in kinds)
                    held[kind] += QuestBoard.Worth(kind, slot.Itemstack.Collectible.Code.Path) * slot.StackSize;
                return true;
            });
        var markers = new List<(long id, MarkerState state)>();
        // Travelling NPCs use HH's road dialogue, which has no normal quest hand-in.
        var villagers = server.World.GetEntitiesAround(player.Entity.Pos.XYZ, (float)MapRange, (float)MapRange,
                e => e is HHVillager && e.Alive && e.Pos.Dimension == player.Entity.Pos.Dimension).Cast<HHVillager>()
            .Where(npc => !npc.Bandit && !npc.Raider && npc.WatchedAttributes.GetInt("hhRoad") <= 0
                && npc.Pos.SquareDistanceTo(player.Entity.Pos) <= MapRange * MapRange).ToList();
        offers?.Refresh(player, villagers);
        foreach (var npc in villagers)
        {
            var state = MarkerRules.ForVillager(owned, player.PlayerUID, npc.VillagerId, npc.SettlementId, held);
            if (state == MarkerState.None && offers != null) state = offers.For(player.PlayerUID, npc.VillagerId);
            if (state != MarkerState.None) markers.Add((npc.EntityId, state));
        }
        markers = markers.OrderByDescending(m => m.state).ThenBy(m => m.id).Take(MarkerPacket.MaxMarkers).ToList();
        var signature = string.Join(";", markers.Select(m => $"{m.id}:{(int)m.state}"));
        long now = server.World.ElapsedMilliseconds;
        if (sent.TryGetValue(player.PlayerUID, out var last) && last.signature == signature && now - last.sent < 5000) return;
        // No request endpoint; each player receives only their own quest markers.
        server.Network.GetChannel(Channel).SendPacket(new MarkerPacket {
            EntityIds = markers.Select(m => m.id).ToArray(), States = markers.Select(m => (int)m.state).ToArray()
        }, player);
        sent[player.PlayerUID] = (signature, now);
    }

    public override void StartClientSide(ICoreClientAPI api)
    {
        client = api;
        ClientOptions options;
        try { options = api.LoadModConfig<ClientOptions>("prosperquestmarkers-client.json") ?? new(); }
        catch { options = new(); }
        renderer = new QuestMarkerRenderer(api, options);
        api.ModLoader.GetModSystem<WorldMapManager>()?.RegisterMapLayer<QuestMarkerMapLayer>(QuestMarkerMapLayer.Code, 1.0);
        api.Network.GetChannel(Channel).SetMessageHandler<MarkerPacket>(packet => renderer?.Accept(packet));
        api.Event.RegisterRenderer(renderer, EnumRenderStage.Ortho, "prosperquestmarkers");
        api.Event.LeaveWorld += Clear;
        api.ChatCommands.Create("hhmarkers").WithDescription("Show or hide your Hearth & Hold quest markers")
            .WithArgs(api.ChatCommands.Parsers.OptionalWord("mode"))
            .HandleWith(args => {
                var mode = (string?)args[0];
                if (mode == "on" || mode == "off") {
                    options.Enabled = mode == "on";
                    api.StoreModConfig(options, "prosperquestmarkers-client.json");
                } else if (!string.IsNullOrEmpty(mode)) return TextCommandResult.Error("Use .hhmarkers on or .hhmarkers off.");
                return TextCommandResult.Success("Quest markers are " + (options.Enabled ? "on." : "off."));
            });
    }

    public IReadOnlyDictionary<long, MarkerState>? CurrentMarkers => renderer?.Current;

    void Clear() => renderer?.Clear();

    public override void Dispose()
    {
        if (server != null) {
            if (tick != 0) server.Event.UnregisterGameTickListener(tick);
            server.Event.PlayerDisconnect -= Disconnected;
        }
        if (client != null && renderer != null) {
            client.Event.LeaveWorld -= Clear;
            client.Event.UnregisterRenderer(renderer, EnumRenderStage.Ortho);
        }
        renderer?.Dispose();
        sent.Clear();
    }
}
