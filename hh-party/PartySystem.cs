using HarmonyLib;
using HearthAndHold.Core.Settlements;
using HearthAndHold.Villages;
using Vintagestory.API.Common;
using Vintagestory.API.Client;
using Vintagestory.API.Server;
using Vintagestory.API.Config;

namespace ProsperCraft.HHParty;

public sealed partial class PartySystem : ModSystem
{
    const string Channel = "prosperhhparty";
    public const string Help = "/party invite NAME, accept, decline, list, quests, give NAME COUNT, kick NAME, leave. Toggle the display with .partyhud";
    readonly Roster roster = new();
    readonly Dictionary<string, string> bots = new();
    readonly Dictionary<string, long> nextInvite = new();
    static PartySystem? current;
    ICoreServerAPI api = null!;
    Harmony? hooks;
    long timer;
    public override void Start(ICoreAPI api) => api.Network.RegisterChannel(Channel).RegisterMessageType<Snapshot>();

    public override void StartServerSide(ICoreServerAPI server)
    {
        if (server.ModLoader.GetMod("hearthandhold")?.Info.Version != "0.11.2")
        {
            server.Logger.Warning("[HHParty] Requires Hearth & Hold 0.11.2. Disabled.");
            return;
        }
        api = server;
        hooks = new Harmony("prospercraft.hhparty");
        try
        {
            Install(hooks);
            current = this;
            var chat = api.ChatCommands;
            chat.Create("party").WithDescription(Help).RequiresPrivilege(Privilege.chat).RequiresPlayer()
                .WithArgs(chat.Parsers.OptionalAll("action")).HandleWith(args =>
                    Command((IServerPlayer)args.Caller.Player, args[0]?.ToString() ?? ""));
            api.Event.PlayerDisconnect += Leave;
            api.Event.SaveGameLoaded += LoadCompanions;
            timer = api.Event.RegisterGameTickListener(Tick, 1000);
            api.Logger.Notification("[HHParty] Party commands and cooperative quests enabled.");
        }
        catch { Dispose(); throw; }
    }

    sealed class Bot { public string? PlayerUid { get; set; } public string? OwnerName { get; set; } }
    sealed class BotConfig { public List<Bot>? Companions { get; set; } }
    void LoadCompanions()
    {
        if (!api.ModLoader.IsModEnabled("prospersara")) return;
        try
        {
            foreach (var b in api.LoadModConfig<BotConfig>("ProsperSara.json")?.Companions ?? [])
                if (!string.IsNullOrWhiteSpace(b.PlayerUid) && !string.IsNullOrWhiteSpace(b.OwnerName))
                    bots[b.PlayerUid] = b.OwnerName;
        }
        catch { api.Logger.Warning("[HHParty] Could not load companion ownership. Automatic acceptance disabled."); }
    }

    IServerPlayer? Online(string uid) => api.World.PlayerByUid(uid) is IServerPlayer p &&
        p.ConnectionState == EnumClientState.Playing && p.Entity != null ? p : null;
    bool BotId(string id) => bots.ContainsKey(id);
    static bool Near(IServerPlayer a, IServerPlayer b, double range) =>
        a.Entity is { Alive: true } && b.Entity is { Alive: true } &&
        a.Entity.Pos.Dimension == b.Entity.Pos.Dimension &&
        a.Entity.Pos.SquareDistanceTo(b.Entity.Pos) <= range * range;
    IEnumerable<IServerPlayer> Others(IServerPlayer p) =>
        (roster.Get(p.PlayerUID)?.Members ?? []).Where(id => id != p.PlayerUID).Select(Online).OfType<IServerPlayer>();
    void Tell(IServerPlayer p, string msg)
    {
        if (!BotId(p.PlayerUID)) p.SendMessage(GlobalConstants.GeneralChatGroup, "[Party] " + msg, EnumChatType.Notification);
    }
    void Leave(IServerPlayer p)
    {
        // A departing owner takes their companions out of the session too.
        foreach (var bot in Others(p).Where(m => bots.TryGetValue(m.PlayerUID, out var owner)
            && owner.Equals(p.PlayerName, StringComparison.OrdinalIgnoreCase)).ToArray())
            roster.Leave(bot.PlayerUID, BotId);
        var others = Others(p).ToArray();
        roster.Leave(p.PlayerUID, BotId);
        nextInvite.Remove(p.PlayerUID);
        foreach (var m in others) Tell(m, p.PlayerName + " left. " + (roster.Get(m.PlayerUID) == null ? "Party dissolved." : "Use /party list for the new roster."));
    }
    static List<Quest> Quests() => DialogueServer.Current?.QuestsForTower.Quests ?? [];
    static bool Open(Quest q) => q.Status is QuestStatus.Active or QuestStatus.Ready;
    TextCommandResult Command(IServerPlayer p, string raw)
    {
        var words = raw.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string action = words.FirstOrDefault()?.ToLowerInvariant() ?? "help";
        var id = p.PlayerUID;
        var now = api.World.ElapsedMilliseconds;
        var t = roster.Get(id);
        var target = words.Length < 2 ? null : api.World.AllOnlinePlayers.OfType<IServerPlayer>().FirstOrDefault(m =>
            m.PlayerName.Equals(words[1], StringComparison.OrdinalIgnoreCase) && Online(m.PlayerUID) != null);
        TextCommandResult Err(string msg) => TextCommandResult.Error(msg);
        TextCommandResult Ok(string msg) => TextCommandResult.Success(msg);
        switch (action)
        {
            case "invite":
                if (target == null) return Err("Use /party invite NAME with an online player.");
                if (nextInvite.GetValueOrDefault(id) > now) return Err("Please wait before inviting again.");
                bool companion = bots.TryGetValue(target.PlayerUID, out var owner);
                if (companion && !p.PlayerName.Equals(owner, StringComparison.OrdinalIgnoreCase))
                    return Err("Only this companion's configured owner can invite them.");
                if (roster.Invite(id, target.PlayerUID, now) is string error) return Err(error);
                nextInvite[id] = now + 2000;
                if (companion) return Join(target);
                Tell(target, p.PlayerName + " invited you. Nearby quest rewards are split. /party accept or /party decline within 60 seconds.");
                return Ok("Invited " + target.PlayerName + ".");
            case "accept": return Join(p);
            case "decline": roster.Decline(id); return Ok("Invitation dismissed.");
            case "leave": Leave(p); return Ok("Left the party.");
            case "kick":
                if (t == null || t.Leader != id || target == null || target == p || !roster.Together(id, target.PlayerUID))
                    return Err("Only a leader can remove another party member. Use /party kick NAME.");
                Leave(target); Tell(target, "You were removed from the party."); return Ok("Member removed.");
            case "list":
                if (t == null) return Err("You are not grouped. Use /party invite NAME.");
                return Ok("Leader first — " + string.Join(", ", t.Members.Select(uid => Online(uid)?.PlayerName ?? "offline")));
            case "quests":
                if (t == null) return Err("Join a party first.");
                var lines = Quests().Where(q => Open(q) && t.Members.Contains(q.PlayerUid))
                    .Select(q => $"{Online(q.PlayerUid)?.PlayerName} • {q.Kind} {q.Status} {(q.IsDelivery ? "needs " + q.Needed : q.Done + "/" + q.Needed)}");
                return Ok(string.Join("\n", lines.DefaultIfEmpty("No active party quests.")));
            case "give":
                if (target == null || target == p || !roster.Together(id, target.PlayerUID) || !Near(p, target, 8)
                    || words.Length != 3 || !int.TryParse(words[2], out var n) || n < 1)
                    return Err("Hold supplies and use /party give NAME COUNT within 8 blocks of the quest owner.");
                var slot = p.InventoryManager.ActiveHotbarSlot;
                if (slot.Empty || slot is ItemSlotCreative || n > slot.StackSize || p.WorldData.CurrentGameMode != EnumGameMode.Survival)
                    return Err("Hold the requested quantity in your survival hotbar.");
                var code = slot.Itemstack.Collectible.Code.Path;
                if (!Quests().Any(q => q.PlayerUid == target.PlayerUID && Open(q) && q.IsDelivery && QuestBoard.Worth(q.Kind, code) > 0))
                    return Err("That item does not match any of their active deliveries.");
                int sent = 0;
                foreach (string key in new[] { "hotbar", "backpack" })
                {
                    var inv = target.InventoryManager.GetOwnInventory(key);
                    if (inv == null) continue;
                    foreach (ItemSlot dest in inv)
                    {
                        if (sent >= n || slot.Empty) break;
                        if (dest is not ItemSlotCreative) sent += slot.TryPutInto(api.World, dest, n - sent);
                    }
                }
                if (sent == 0) return Err("No space for these supplies.");
                Tell(target, $"{p.PlayerName} contributed {sent} {code}.");
                return Ok($"Transferred {sent} of {n} to {target.PlayerName}.");
            default: return Ok(Help);
        }

        TextCommandResult Join(IServerPlayer member)
        {
            if (roster.Accept(member.PlayerUID, now, uid => Online(uid) != null) is string why) return Err(why);
            foreach (var m in Others(member)) Tell(m, member.PlayerName + " joined the party.");
            return Ok(member.PlayerName + " joined. Use /party quests to see shared goals.");
        }
    }

    public override void Dispose()
    {
        if (current == this) current = null;
        if (api != null)
        {
            api.Event.PlayerDisconnect -= Leave;
            api.Event.SaveGameLoaded -= LoadCompanions;
            if (timer != 0) api.Event.UnregisterGameTickListener(timer);
        }
        hooks?.UnpatchAll(hooks.Id);
        roster.Clear();
        StopDisplay();
    }
}
