using System.Runtime.Loader;
using HarmonyLib;
using HearthAndHold.Core.Settlements;
using ProsperCraft.HHParty;
using ProtoBuf;
var game = Environment.GetEnvironmentVariable("VINTAGE_STORY")!;
AssemblyLoadContext.Default.Resolving += (ctx, name) =>
{
    foreach (var folder in new[] { game, game + "/Mods", game + "/Lib" })
    {
        var file = Path.Combine(folder, name.Name + ".dll");
        if (File.Exists(file)) return ctx.LoadFromAssemblyPath(file);
    }
    return null;
};
Run();

static void Run()
{
    int checks = 0;
    void Check(bool ok, string why)
    {
        if (!ok) throw new Exception(why);
        checks++;
    }
    var h = new Harmony("party.tests");
    PartySystem.Install(h);
    var r = new Roster();
    bool Join(string a, string b) => r.Invite(a, b, 10) == null && r.Accept(b, 11, _ => true) == null;
    Check(!Join("a", "a"), "self");
    Check(r.Invite("a", "b", 0) == null && r.Invite("x", "b", 1) != null, "invite overwrite");
    Check(r.Accept("b", 60000, _ => true) != null, "timeout");
    Check(Join("a", "frog") && Join("a", "b") && !Join("b", "c"), "leader only");
    Check(r.Together("frog", "b") && !r.Together("none", "x"), "membership");
    Check(!Join("x", "b"), "multi membership");
    r.Invite("a", "next", 0);
    r.Leave("a", id => id == "frog");
    Check(r.Get("b")?.Leader == "b" && r.Accept("next", 1, _ => true) != null, "promote human and cancel");
    r.Leave("b", id => id == "frog");
    Check(r.Get("frog") == null, "disband");
    for (int i = 1; i <= 7; i++) Check(Join("a", "member" + i), "capacity");
    Check(!Join("a", "ninth"), "over capacity");
    for (int n = 1; n <= 8; n++)
        for (int reward = 0; reward <= 100; reward++)
        {
            var shares = Enumerable.Range(0, n).Select(i => Roster.Share(reward, n, i)).ToArray();
            Check(shares.Sum() == reward && shares.Max() - shares.Min() <= 1 && shares.Min() >= 0, "payment conservation");
        }
    foreach (var (ev, kind) in new[]{("PredatorKilled",QuestKind.Predators),("MonsterKilled",QuestKind.Clearing),
        ("RaiderKilled",QuestKind.Defend),("PatrolStep",QuestKind.Patrol),("RumourStep",QuestKind.Rumour)})
    {
        Quest Make(string player) => new()
        {
            PlayerUid = player,
            Kind = kind,
            Status = QuestStatus.Active,
            Needed = 1,
            X = 25,
            Z = 25,
            Radius = 10,
            Points = [25, 25]
        };
        var q = Make("ally");
        var stranger = Make("other");
        var state = new QuestState { Quests = [q, stranger] };
        Check(PartySystem.Apply(ev, state, "ally", 80, 80).Count == 0, "radius " + ev);
        Check(PartySystem.Apply(ev, state, "ally", 25, 25).Single() == q && q.Status == QuestStatus.Ready, "objective " + ev);
        Check(PartySystem.Apply(ev, state, "ally", 25, 25).Count == 0 && stranger.Done == 0, "isolation " + ev);
    }
    Check(QuestBoard.Worth(QuestKind.Food, "grain-rye") == 1 && QuestBoard.Worth(QuestKind.Timber, "grain-rye") == 0, "delivery");
    var copy = Serializer.DeepClone(new Snapshot { Rows = ["Member   15/20 hp   19 m"], Active = [236], Ready = [271] });
    Check(copy.Rows[0].StartsWith("Member") && copy.Active.Single() == 236 && copy.Ready.Single() == 271, "wire");
    h.UnpatchAll(h.Id);
    Console.WriteLine($"PASS {checks} roster, reward, HH progress and packet checks");
}
