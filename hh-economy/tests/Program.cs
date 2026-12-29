using HearthAndHold.Villages;
using Vintagestory.API.Common;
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
    Block Thing(int id, string code, EnumBlockMaterial kind, bool full = true)
    {
        var b = new Block { BlockId = id, Code = new AssetLocation(code), BlockMaterial = kind };
        for (int i = 0; i < 6; i++) b.SideSolid[i] = full;
        return b;
    }
    foreach (var b in new[] { Thing(1,"game:soil-low-normal",EnumBlockMaterial.Soil), Thing(2,"game:sand-granite",EnumBlockMaterial.Sand), Thing(3,"game:gravel-granite",EnumBlockMaterial.Gravel),
        Thing(4,"game:rock-granite",EnumBlockMaterial.Stone), Thing(5,"game:looseboulders-granite-free",EnumBlockMaterial.Stone,false), Thing(6,"game:flower-catmint-free",EnumBlockMaterial.Plant,false) })
        Check(Farms.InTheWay(b),"dig out "+b.Code);
    foreach (var b in new[] { Thing(0,"game:air",EnumBlockMaterial.Air,false), Thing(7,"game:crop-flax-1",EnumBlockMaterial.Plant,false), Thing(8,"game:woodenfence-oak-ew-free",EnumBlockMaterial.Wood,false),
        Thing(9,"game:packeddirt",EnumBlockMaterial.Soil), Thing(10,"game:farmland-moist-medium",EnumBlockMaterial.Soil), Thing(11,"game:cobblestone-granite",EnumBlockMaterial.Stone),
        Thing(12,"game:log-grown-oak-ud",EnumBlockMaterial.Wood), Thing(13,"game:snowlayer-1",EnumBlockMaterial.Snow,false), Thing(14,"game:chest-east",EnumBlockMaterial.Wood,false), Thing(15,"game:cob-plain",EnumBlockMaterial.Soil) })
        Check(!Farms.InTheWay(b),"leave "+b.Code);
    // A room of 9 by 7 with a wall round it, an upper step along one side and a shut-off room behind the wall.
    Crowds.Cell Room(int x, int y, int z) => x is >= 0 and <= 8 && z is >= 0 and <= 6 && y == (z == 6 ? 11 : 10) || x >= 10 && y == 10 ? Crowds.Cell.Open : Crowds.Cell.Shut;
    var places = new Dictionary<int, Crowds.Place>();
    RoutineTarget Want(double x, double z, long version, string? anim = null) => new() { Pos = new(x, 10, z), Version = version, Activity = Activity.Work, Anim = anim, Snap = anim != null };
    var given = Enumerable.Range(1, 12).Select(id => Crowds.Assign(places, 1, id, Want(4.5, 3.5, 77), 100, Room)).ToList();
    Check(given[0].Version == 77 && given[0].Pos.X == 4.5 && given[0].Pos.Z == 3.5,"the first one gets the wanted place");
    Check(given.Skip(1).All(t => t.Pos.X is > 0 and < 9 && t.Pos.Z is > 0 and < 7 && t.Version != 77),"the others stay in the room");
    for (int i = 0; i < 12; i++) for (int j = 0; j < i; j++) Check(given[i].Pos.DistanceTo(given[j].Pos) >= .95,"everyone has a place of their own");
    Check(given.Take(6).All(t => given.Take(6).All(o => o == t || o.Pos.HorizontalSquareDistanceTo(t.Pos) >= 1.9 * 1.9)),"well apart while there is room");
    Check(Enumerable.Range(1, 12).All(id => Crowds.Assign(places, 1, id, Want(4.5, 3.5, 77), 100.5, Room).Version == given[id - 1].Version),"they keep their place");
    Check(Crowds.Assign(places, 2, 50, Want(4.5, 3.5, 77), 100.5, Room).Version == 77,"villages do not mix");
    Check(Crowds.Assign(places, 1, 60, Want(4.5, 3.5, 77), 110, Room).Version == 77,"places of people who left are free again");
    places.Clear();
    Crowds.Assign(places, 1, 1, Want(2.5, 2.5, 5, "sitchairtable"), 1, Room); var stand = Crowds.Assign(places, 1, 2, Want(2.5, 2.5, 5, "sitchairtable"), 1, Room);
    Check(stand.Anim == null && !stand.Snap,"no chair, so they stand");
    places.Clear();
    Crowds.Assign(places, 1, 1, Want(.5, .5, 9), 1, (_, _, _) => Crowds.Cell.Shut);
    Check(Crowds.Assign(places, 1, 2, Want(.5, .5, 9), 1, (_, _, _) => Crowds.Cell.Shut).Version == 9,"nowhere to go, nothing changes");
    foreach (int turn in new[] { 0, 1, 2, 3 }) foreach (ulong seed in new ulong[] { 3, 11, 42, 99, 12345 })
    {
        var hold = new PlacedBuilding { Id = 7, Kind = "hold", X = 500, Y = 150, Z = 900, Facing = (Facing)turn, Seed = seed, Households = [2, 3, 2], StyleV2 = new StyleProfile() };
        var hp = hold.Plan(); var old = Caves.Room(hold, hp)!.Value;
        Check(old.Crops == 40 && old.Beds.X2 - old.Beds.X1 + old.Beds.Z2 - old.Beds.Z1 == 12, "the farm room of a hold");
        var taken = hp.Blocks.Where(c => c.Role is not (BlockRole.Wall or BlockRole.DungeonFloor)).Select(c => (hold.X + c.X, hold.Y + c.Y, hold.Z + c.Z)).ToHashSet();
        var room = old.Beds.Grow(1); int fits = 0;
        foreach (var (spec, x0, z0) in Caves.Choices(old.Beds, old.Crops, old.Entrance, 2.5, 7))
        {
            Check(CaveSpec.Read(spec.ToString()) == spec, "a cave is stored");
            var dug = new PlacedBuilding { Id = 8, Kind = "farm", X = x0, Y = old.Y, Z = z0, Facing = Facing.South, Seed = seed, StyleV2 = new StyleProfile { Trade = spec.ToString() } };
            var inside = spec.Opening().All(o => { var (dx, dz) = spec.Side switch { 0 => (-1, 0), 1 => (1, 0), 2 => (0, -1), _ => (0, 1) }; return room.Has(x0 + o.X + dx, z0 + o.Z + dz) && !room.Has(x0 + o.X, z0 + o.Z); });
            if (!inside) throw new Exception($"opening {spec} {x0},{z0} {room}");
            if (new Area(x0 + 1, z0 + 1, x0 + spec.SizeX, z0 + spec.SizeZ) is var r && r.X1 <= room.X2 && r.X2 >= room.X1 && r.Z1 <= room.Z2 && r.Z2 >= room.Z1) throw new Exception("rooms overlap");
            bool clear = true;
            for (int x = x0; clear && x <= x0 + spec.SizeX + 1; x++) for (int z = z0; clear && z <= z0 + spec.SizeZ + 1; z++) for (int y = old.Y - 1; clear && y <= old.Y + 5; y++) clear = !taken.Contains((x, y, z));
            if (!clear) continue;
            if (fits++ > 0) { if (fits > 40) break; continue; }
            var cave = dug.Plan(); var water = cave.Blocks.Where(c => c.Role == BlockRole.Water).ToList();
            Check(cave.SizeX == spec.SizeX + 2 && cave.SizeZ == spec.SizeZ + 2 && cave.Count(BlockRole.Crop) == cave.Count(BlockRole.Farmland) && cave.Count(BlockRole.Crop) >= spec.Crops * .9, "cave size");
            Check((old.Crops + spec.Crops) / 42d is > 2.2 and < 2.8, "cave makes it about two and a half times as large");
            Check(cave.Blocks.Where(c => c.Role == BlockRole.Farmland).All(c => water.Any(w => Math.Max(Math.Abs(w.X - c.X), Math.Abs(w.Z - c.Z)) <= 1)), "cave soil is watered");
            Check(cave.Blocks.Where(c => c.Role == BlockRole.Light).All(c => Lamps.Mount(cave, c) == LampMount.Hang) && cave.Count(BlockRole.Light) >= 16, "lanterns hang");
            Check(cave.MarkersOf(MarkerKind.Field).Count() >= 8 && cave.MarkersOf(MarkerKind.Door).Count() == 1, "places to work");
            Check(Crowds.Assign([], 1, 1, Want(1, 1, 3), 1, Room).Version == 3, "sanity");
        }
        Check(fits > 0, $"a free side, facing {turn} seed {seed}");
    }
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
            Check(laid != null && laid.Where(c=>c.Role==BlockRole.Farmland).All(c=>laid.Any(q=>q.Role==BlockRole.Water && Math.Max(Math.Abs(q.X-c.X),Math.Abs(q.Z-c.Z))<=1)),"laid farm is watered");
            Check(big != null && big.Id==3 && Math.Abs((double)big.Plan().Blocks.Count(c=>c.Role==BlockRole.Crop)/shape.Crops-ratio)<.25,$"lay {turn} {seed} {area} {shape.Fence} {ratio}");
        }
        Check(Fields.Lay(small,shape,shape.Fence,2,shape.Crops) != null,"same size with path");
    }
    // Watering: every tile in every kind of plot is next to water, in all shapes and directions.
    var tally = new SortedDictionary<string, (int Plots, int Before, int After, int Water, int Far)>();
    foreach (string kind in new[] { "farm", "cottage", "tavern", "smithy", "storehouse", "pen", "shrine", "well", "hold" })
    foreach (int version in new[] { 1, 3 }) foreach (int turn in new[] { 0, 1, 2, 3 }) for (ulong seed = 1; seed <= 80; seed++)
    {
        if (kind == "hold" && (version == 1 || seed > 12) || version == 1 && kind is "shrine" or "pen") continue;
        var b = new PlacedBuilding { Id = 5, Kind = kind, Facing = (Facing)turn, Seed = seed, GenVersion = version, StyleV2 = new StyleProfile(), Households = kind == "hold" ? [2, 3] : null };
        b.StyleV2.Garden = true; if (seed % 3 == 0) b.StyleV2.Decor.Add("flowers");
        rules.GardenWater = false; BuildPlan dry; try { dry = b.Plan(); } catch (ArgumentException) { rules.GardenWater = true; continue; }
        rules.GardenWater = true; var plan = b.Plan();
        int crops = dry.Count(BlockRole.Crop);
        if (crops == 0) { Check(plan.Blocks.SequenceEqual(dry.Blocks) && plan.Markers.SequenceEqual(dry.Markers), "no plot, no change"); continue; }
        var water = plan.Blocks.Where(c => c.Role == BlockRole.Water).ToList(); var soil = plan.Blocks.Where(c => c.Role == BlockRole.Farmland).ToList();
        string name = $"{kind} v{version} turn {turn} seed {seed}";
        Check(soil.All(c => water.Any(w => w.Y == c.Y && Math.Abs(w.X - c.X) <= 1 && Math.Abs(w.Z - c.Z) <= 1)), "next to water: " + name);
        Check(soil.All(c => plan.Get(c.X, c.Y + 1, c.Z)?.Role is not (null or BlockRole.Air)) && plan.Count(BlockRole.Crop) >= crops * .7, "crops: " + name);
        foreach (var w in water.Where(w => dry.Get(w.X, w.Y, w.Z)?.Role != BlockRole.Water))
        {
            Check(dry.Get(w.X, w.Y, w.Z)?.Role is BlockRole.Farmland or BlockRole.Grass && plan.Get(w.X, w.Y + 1, w.Z)?.Role == BlockRole.Air, "only soil or a flower bed becomes water: " + name);
            foreach (var (dx, dz) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
            {
                Check(plan.Get(w.X + dx, w.Y, w.Z + dz)?.Role is BlockRole.Farmland or BlockRole.Grass or BlockRole.Path or BlockRole.DungeonFloor or BlockRole.Wall or BlockRole.Foundation or BlockRole.Floor, "water is enclosed: " + name + " " + plan.Get(w.X + dx, w.Y, w.Z + dz)?.Role);
                Check(plan.Get(w.X + dx, w.Y + 1, w.Z + dz)?.Role != BlockRole.FenceGate, "dry behind the gate: " + name);
            }
        }
        Check(plan.MarkersOf(MarkerKind.Field).All(m => plan.Get(m.X, m.Y - 1, m.Z)?.Role != BlockRole.Water) && plan.Markers.Count == dry.Markers.Count, "nobody stands in water: " + name);
        Check(plan.Blocks.Where(c => c.Role is BlockRole.Fence or BlockRole.FenceGate or BlockRole.Hay).SequenceEqual(dry.Blocks.Where(c => c.Role is BlockRole.Fence or BlockRole.FenceGate or BlockRole.Hay)), "fence stays: " + name);
        var was = dry.Blocks.Where(c => c.Role == BlockRole.Water).ToList();
        int far = dry.Blocks.Count(c => c.Role == BlockRole.Farmland && !was.Any(w => w.Y == c.Y && Math.Max(Math.Abs(w.X - c.X), Math.Abs(w.Z - c.Z)) <= 1));
        var t = tally.GetValueOrDefault(kind); tally[kind] = (t.Plots + 1, t.Before + crops, t.After + plan.Count(BlockRole.Crop), t.Water + water.Count, t.Far + far);
    }
    foreach (var (k, t) in tally) Console.WriteLine($"{k}: {t.Plots} plans with crops, {t.Before} crop tiles before ({t.Far} not next to water), {t.After} after, {t.Water} water blocks");
    Check(tally.ContainsKey("farm") && tally.ContainsKey("cottage") && tally.ContainsKey("hold"), "farms, house gardens and holds");
    void Draw(string title, BuildPlan plan, int y = 0) { Console.WriteLine(title); for (int z = 0; z < plan.SizeZ; z++) Console.WriteLine("  " + string.Concat(Enumerable.Range(0, plan.SizeX).Select(x => plan.Get(x, y + 1, z)?.Role is BlockRole.FenceGate ? 'G' : plan.Get(x, y + 1, z)?.Role is BlockRole.Fence ? '|' : plan.Get(x, y, z)?.Role switch { BlockRole.Water => '~', BlockRole.Farmland => 'f', BlockRole.Path => '.', null => ' ', _ => '#' }))); }
    foreach (var size in new[] { new FieldSpec(15, 11, 4, 5, 2, 42), new FieldSpec(9, 16, 5, 4, 2, 72) }) Draw($"enlarged farm {size.Width}x{size.Length}", new PlacedBuilding { Kind = "farm", Facing = Facing.South, Seed = 4, StyleV2 = new StyleProfile { Trade = size.ToString() } }.Plan());
    for (ulong seed = 1, shown = 0; shown < 3 && seed < 200; seed++) { var b = new PlacedBuilding { Kind = "cottage", Facing = Facing.South, Seed = seed, StyleV2 = new StyleProfile { Garden = true } }; if (b.Plan() is { } p && p.Count(BlockRole.Crop) > 0) { shown++; Draw("cottage " + seed, p); } }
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
