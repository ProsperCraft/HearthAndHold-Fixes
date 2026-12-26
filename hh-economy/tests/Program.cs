using System.Runtime.Loader;
using System.Text.Json;
using HarmonyLib;
using HearthAndHold.Building;
using HearthAndHold.Core.Building;
using HearthAndHold.Core.Persistence;
using HearthAndHold.Core.Settlements;
using HearthAndHold.Core.Time;
using HearthAndHold.Core.Villages;
using ProsperCraft.HHEconomy;

var game = Environment.GetEnvironmentVariable("VINTAGE_STORY")!;
AssemblyLoadContext.Default.Resolving += (ctx, name) => {
    foreach (var folder in new[] {game, game + "/Mods", game + "/Lib"}) {
        var path = Path.Combine(folder, name.Name + ".dll");
        if (File.Exists(path)) return ctx.LoadFromAssemblyPath(path);
    }
    return null;
};
Run();

static void Run()
{
    int count = 0;
    void Check(bool ok, string label)
    {
        if (!ok) throw new Exception(label);
        count++;
    }
    var h = new Harmony("hheconomy.test");
    var rules = new Balance();
    Economy.Install(h, rules);
    var cultures = CultureLibrary.LoadDirectory(Path.Combine(Environment.GetEnvironmentVariable("HH_DIR")!,
        "assets/hearthandhold/config/cultures"));
    SettlementModel Model() => new(new SettlementParams(), new SimCalendar(360), cultures, 42);
    var model = Model();
    var s = new Settlement { Id = 1, Name = "Test", CultureId = "plainsfarmers",
        Residents = Enumerable.Range(1, 15).ToList(), Rationing = 2 };
    var farmer = new Villager { Id = 1, SettlementId = 1, Job = Job.Farmer, BirthDay = -2500 };
    var state = new QuestState();
    s.Goods["gears"] = 40;
    var offer = QuestBoard.Offer(s, farmer, 15, [], state, "test", 100);
    Check(offer is { Kind: QuestKind.Food, RewardGears: 8, Needed: 24 }, $"offer {offer}");
    var quest = QuestBoard.Accept(state, offer!, s, farmer, "test", 100, 0, 0);
    s.Goods["gears"] = 14;
    Check(QuestBoard.Complete(quest,s,100) == 2 && quest.RewardGears == 2, "hand-in budget");
    Check(s.Good("gears") == 12 && Math.Abs(s.Grain - 4.8) < .001, "food and reserve");
    Check(QuestBoard.Complete(quest,s,100)==0 && s.Grain < 4.81, "duplicate completion");
    var other = new Settlement { Id = 2, CultureId = "plainsfarmers", Name = "Recipient" };
    other.Goods["gears"] = 13;
    Check(QuestBoard.Complete(new Quest { Kind = QuestKind.Letter, RewardGears = 50 },s,101,other)==1
        && other.Good("gears")==12, "destination pays for letter");
    Check(QuestBoard.Complete(new Quest { Kind = QuestKind.Timber, Needed=10, RewardGears=40 },s,101)==0
        && s.Good("timber")==20, "legacy quest at reserve");
    CaravanNet.Arrive(model,new Caravan { Goods = { ["timber"] = 6 } },s,other,new Road(),102);
    Check(s.Good("gears")==24 && other.Good("timber")==6,"native caravan revenue");
    s.Goods["gears"]=0;
    for(int i=0;i<10;i++) Economy.Daily(s,5);
    Check(s.Good("gears")>12 && s.Grain>50,"recovery");
    for(int i=0;i<300;i++) Economy.Daily(s,5);
    Check(s.Good("gears")==162,"savings limit");
    s.LandCapacityFields=4; s.Rationing=0;
    Economy.Daily(s,5);
    Check(s.Fields>0 && s.Good("timber")>20,"growth");
    s.Status=SettlementStatus.Dead; s.Goods["gears"]=0;
    Economy.Daily(s,5);
    Check(s.Good("gears")==0,"dead settlement");
    int[] original=[5, 35, 80]; float[] nutrients=[2, 60, 90];
    Check(Farms.Improve(original,nutrients,50) && original.SequenceEqual([50,50,80])
        && nutrients.SequenceEqual(new float[]{50,60,90}),"fertility");
    Check(!Farms.Improve(original,nutrients,50),"idempotent");
    Check(Farms.Weed("game:tallgrass-short-free") && Farms.Weed("game:flower-horsetail-free")
        && !Farms.Weed("game:crop-rye-1") && !Farms.Weed("game:chest-oak"),"weed scope");
    try { new Balance{ MaxQuestShare=double.NaN }.Validate(); throw new Exception("invalid configuration"); }
    catch(ArgumentException) { count++; }
    if (Environment.GetEnvironmentVariable("HH_TEST_SNAPSHOT") is string file)
    {
        var json = File.ReadAllText(file);
        var snapshot = JsonSerializer.Deserialize<SettlementState>(json, SaveCodec.JsonOptions)!;
        var town = snapshot.Settlements.Single();
        var simulation = Model();
        simulation.LoadState(snapshot);
        var placer = new StructurePlacer(null!,null!,null!);
        var farms = JsonDocument.Parse(json).RootElement.GetProperty("Buildings")
            .Deserialize<List<PlacedBuilding>>(SaveCodec.JsonOptions)!;
        foreach(var b in farms)
        {
            var plan = placer.PlanOf(b).Item1;
            Console.WriteLine($"Farm {b.Id} with {plan.Blocks.Count(c => c.Role==BlockRole.Crop)} planned crops");
            Check(plan.Blocks.Any(c => c.Role == BlockRole.FenceGate),"farm gate");
        }
        long day = snapshot.LastDay;
        for (int i = 1; i <= 14; i++)
        {
            simulation.StepDay(day+i,null);
            Console.WriteLine($"Day {day+i} balance {town.Good("gears"):F2}, food {town.FoodStores:F1}, rationing {town.Rationing}");
        }
        Check(town.Good("gears") > 0 && simulation.Quarantined.Count == 0, "simulation");
    }
    h.UnpatchAll(h.Id);
    Console.WriteLine($"PASS {count} checks");
}
