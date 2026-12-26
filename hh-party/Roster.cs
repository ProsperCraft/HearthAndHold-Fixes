namespace ProsperCraft.HHParty;

// All membership changes run on the server thread. The first human is the leader.
public sealed class Roster
{
    public const int Limit = 8;
    public sealed class Team
    {
        internal readonly List<string> ids = new();
        public IReadOnlyList<string> Members => ids;
        public string Leader => ids[0];
    }
    readonly Dictionary<string, Team> teams = new();
    readonly Dictionary<string, (string leader, long expiry)> invites = new();
    public Team? Get(string id) => teams.GetValueOrDefault(id);
    public bool Together(string a, string b) => Get(a) is { } t && t == Get(b);
    public void Clear() { teams.Clear(); invites.Clear(); }
    public void Decline(string id) => invites.Remove(id);
    public string? Invite(string leader, string member, long now)
    {
        if (leader == member || Get(member) != null) return "That player is already grouped or is you.";
        if (Get(leader) is { } t && (t.Leader != leader || t.Members.Count >= Limit))
            return "Only the leader can invite, up to eight members.";
        if (invites.TryGetValue(member, out var old) && old.expiry > now)
            return "That player already has a pending invitation.";
        invites[member] = (leader, now + 60000);
        return null;
    }
    public string? Accept(string member, long now, Func<string, bool> online)
    {
        if (!invites.Remove(member, out var invite) || now >= invite.expiry ||
            !online(invite.leader) || Get(member) != null) return "No valid invitation.";
        var t = Get(invite.leader);
        if (t == null)
        {
            t = new Team();
            teams[invite.leader] = t;
            t.ids.Add(invite.leader);
        }
        if (t.Leader != invite.leader || t.ids.Count >= Limit) return "The invitation is no longer valid.";
        teams[member] = t;
        t.ids.Add(member);
        CancelSent(member);
        return null;
    }
    void CancelSent(string leader)
    {
        foreach (var id in invites.Where(x => x.Value.leader == leader).Select(x => x.Key).ToArray()) invites.Remove(id);
    }
    public void Leave(string id, Func<string, bool> bot)
    {
        Decline(id);
        CancelSent(id);
        if (!teams.Remove(id, out var t)) return;
        t.ids.Remove(id);
        int first = t.ids.FindIndex(m => !bot(m));
        if (first < 0 || t.ids.Count < 2)
        {
            foreach (var remaining in t.ids) { teams.Remove(remaining); CancelSent(remaining); }
            t.ids.Clear();
        }
        else if (first > 0) (t.ids[0], t.ids[first]) = (t.ids[first], t.ids[0]);
    }
    public static int Share(int total, int count, int index) => total / count + (index < total % count ? 1 : 0);
}
