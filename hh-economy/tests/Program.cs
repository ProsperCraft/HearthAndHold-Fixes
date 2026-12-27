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
    Check(Farms.Tended("farm") && Farms.Tended("cottage") && Farms.Tended("pen") && !Farms.Tended("hold") && !Farms.Tended("furnish"),"tended buildings");
    Check(Planting.Lives(-3,9,-12,27) && !Planting.Lives(-3,9,-1,32) && Planting.Lives(22,25,-1,32) && !Planting.Lives(22,29,-12,27) && !Planting.Lives(-20,-2,-40,27),"crops that live");
    foreach (var (w,l) in new[]{(7,7),(9,10),(7,18),(15,14),(25,20)})
    {
        int canal = w is 9 or 25 ? 5 : 4, gate = canal + 1;
        var spec = new FieldSpec(w,l,gate,canal,2,42);
        Check(FieldSpec.Read(spec.ToString()) == spec,"size is stored");
        var p = Fields.Make(7,spec);
        var water = p.Blocks.Where(c=>c.Role==BlockRole.Water).ToList();
        Check(p.Blocks.Count(c=>c.Role==BlockRole.Crop)==spec.Crops && p.Blocks.Where(c=>c.Role==BlockRole.Farmland).All(c=>water.Any(q=>q.Z==c.Z && Math.Abs(q.X-c.X)<=4)),$"water reaches {w}x{l}");
        int edge = 2*(w+2)+2*l;
        Check(p.Blocks.Count(c=>c.Role==BlockRole.Fence)==edge-1+5 && p.Blocks.Count(c=>c.Role==BlockRole.FenceGate)==1
            && p.Blocks.All(c=>c.Y<2 || c.Role==BlockRole.Air || c.Z==l+1 && Math.Abs(c.X-gate)<=1),"one high fence");
        Check(p.Get(gate,2,l+1)?.Role==BlockRole.Air && p.Get(gate,3,l+1)?.Role==BlockRole.Fence && p.Get(gate-1,2,l+1)?.Role==BlockRole.Fence
            && p.Get(gate+1,2,l+1)?.Role==BlockRole.Fence && p.Get(gate-1,3,l+1)?.Role==BlockRole.Fence && p.Get(gate+1,3,l+1)?.Role==BlockRole.Fence,"arch over the gate");
        for (int x=-2; x<=w+3; x++) for (int z=-2; z<=l+3; z++)
            if (x<=0 || x>w || z<=0 || z>l) Check(p.Get(x,0,z)?.Role==BlockRole.Path && (x>=0 && x<=w+1 && z>=0 && z<=l+1 || p.Get(x,1,z)==null),"two wide path");
    }
    Check(FieldSpec.Read("smith")==null && FieldSpec.Read("")==null && FieldSpec.Read("field:7,7,9,4,2,42")==null && FieldSpec.Read("field:x")==null,"other trades");
    for (int turn = 0; turn < 4; turn++)
    for (ulong seed = 1; seed <= 12; seed++)
    {
        var small = new PlacedBuilding { Id=3, Kind="farm", X=1000, Y=110, Z=2000, Facing=(Facing)turn, Seed=seed, StyleV2=new StyleProfile() };
        var shape = Fields.Shape.Of(small, small.Plan())!;
        var options = Fields.Outlines(shape,2.5,shape.Crops).ToList();
        Check(options[0].Ratio is >= 2.2 and <= 2.8,"preferred size");
        foreach (var (area,ratio) in options.Take(40).Concat(options.TakeLast(5)))
        {
            var big = Fields.Lay(small,shape,area,2,shape.Crops);
            var laid = big?.Plan().Blocks.ToList();
            Check(laid != null && laid.Where(c=>c.Role==BlockRole.Farmland).All(c=>laid.Any(q=>q.Role==BlockRole.Water && Math.Max(Math.Abs(q.X-c.X),Math.Abs(q.Z-c.Z))<=4)),"laid farm is watered");
            Check(big != null && big.Id==3 && Math.Abs((double)big.Plan().Blocks.Count(c=>c.Role==BlockRole.Crop)/shape.Crops-ratio)<.01,$"lay {turn} {seed} {area} {shape.Fence} {ratio}");
        }
        Check(Fields.Lay(small,shape,shape.Fence,2,shape.Crops) != null,"same size with path");
    }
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
            foreach (var g in plan.Blocks.Where(c => c.Role == BlockRole.FenceGate))
                Console.WriteLine($"  gate of {b.Kind} {b.Id} at {b.X+g.X},{b.Y+g.Y},{b.Z+g.Z}, tended {Farms.Tended(b.Kind)}");
            Check(b.Kind != "farm" || plan.Blocks.Any(c => c.Role == BlockRole.FenceGate),"farm gate");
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
