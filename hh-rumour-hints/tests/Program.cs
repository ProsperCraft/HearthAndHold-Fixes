using System.Text.Json;
using ProsperCraft.HHRumourHints;

int pass = 0, fail = 0;
void Check(string name, bool ok) { if (ok) pass++; else { fail++; Console.WriteLine("FAIL: " + name); } }

string dir = AppContext.BaseDirectory;
while (!File.Exists(Path.Combine(dir, "modinfo.json"))) dir = Path.GetDirectoryName(dir)!;
var lang = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(dir, "assets/hhrumourhints/lang/en.json")))!;
string Say(string key, object[] args) => string.Format(lang[key], args);

for (int i = 0; i < 16; i++)
{
    double a = i * 22.5 * Math.PI / 180;
    Check("direction " + i, HintRules.Direction(Math.Sin(a) * 1000, -Math.Cos(a) * 1000) == i && lang.ContainsKey("dir-" + i));
}
Check("just west of north wraps", HintRules.Direction(-1, -1000) == 0);
Check("distances sound natural", HintRules.SayDistance(1347) == 1300 && HintRules.SayDistance(263) == 250 && HintRules.SayDistance(42) == 40 && HintRules.SayDistance(1) == 10);

var p = new PlaceFacts(0, 0, 540, 1234, 20, 32, new[] { "ruin-cottage", "ruin-cottage", "furnish", "ruin-well" }, false, "Oakford", 740, 1234);
string H(PlaceFacts f, int n) => HintRules.Hint(f, n, Say);
const string Mark = " I've marked your map. It's within 20 blocks of that mark.";
Check("distance", H(p, 1) == "It's a long walk: about 1300 blocks from here, south and a bit east." + Mark);
Check("height", H(p, 2) == "It's south and a bit east, and up high. The ground there is about 30 blocks higher than our village." + Mark);
Check("looks", H(p, 3) == "It's south and a bit east. Look for 2 ruined cottages and an old well." + Mark);
Check("village", H(p, 4) == "The nearest village to it is Oakford. From there it's about 200 blocks west." + Mark);
Check("wraps after every fact", H(p, 5) == H(p, 1));
Check("lower ground", H(p with { HeightDifference = -21 }, 2).Contains("about 20 blocks lower"));
Check("level ground", H(p with { HeightDifference = -7 }, 2).Contains("about as high as our village"));
var bare = new PlaceFacts(0, 0, 0, -300, 90);
Check("unknown facts are never mentioned", Enumerable.Range(0, 9).All(n => H(bare, n) == "It's not so far: about 300 blocks from here, north. I've marked your map. It's within 90 blocks of that mark."));
var crypt = bare with { Crypt = true };
Check("crypt is described as underground", H(crypt, 2).Contains("under the ground"));
Check("unknown parts are skipped", H(bare with { Parts = new[] { "ruin-spaceship" } }, 2) == H(bare, 1));
Check("dialogue method found", RumourHintsSystem.FindChoose() != null);
Console.WriteLine(fail == 0 ? $"PASS: {pass} rumour hint checks" : $"{fail} failed, {pass} passed");
return fail == 0 ? 0 : 1;
