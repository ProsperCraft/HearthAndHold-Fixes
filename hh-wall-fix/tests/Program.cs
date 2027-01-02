using System.Runtime.CompilerServices;
using HarmonyLib;
using HearthAndHold.Building;
using HearthAndHold.Core.Building;
using ProsperCraft.HHWallFix;

int pass = 0, fail = 0;
void Check(string name, bool ok) { if (ok) pass++; else { fail++; Console.WriteLine("FAIL: " + name); } }

var target = WallFixSystem.Target();
Check("BlockPalette.WallPatterns found", target != null);
var palette = (BlockPalette)RuntimeHelpers.GetUninitializedObject(typeof(BlockPalette));
BlockRole[] walls = [BlockRole.Wall, BlockRole.Gable, BlockRole.Plinth, BlockRole.RoofDeck, BlockRole.Chimney];
StyleProfile Style(string m) => new() { WallMaterial = m, ChimneyMaterial = m };
List<string> Of(BlockRole r, StyleProfile s) => palette.Patterns(new PlanBlock(0, 2, 0, r, Facing.North), s).ToList();
string[] materials = ["cob", "rammed", "logs", "drystone", "cobblestone", "stonebricks", "plaster", "daub", "daub-brownlight", "claybricks", "claybricks-red", "mudbrick", "mudbrick-dark", "planks", "agedplanks", "debarkedlogs", "mossycobblestone", "unknown"];
var others = materials.ToDictionary(m => m, m => walls.Select(r => Of(r, Style(m))).ToList());

foreach (var r in walls) Check($"unpatched: {r} starts with the loose brick (the bug)", Of(r, Style("peatbrick"))[0] == "peatbrick");

var h = new Harmony("test." + WallFixSystem.HarmonyId);
try
{
    h.Patch(target!, postfix: new HarmonyMethod(typeof(WallFixSystem), nameof(WallFixSystem.Postfix)));
    foreach (var r in walls) Check($"patched: {r} is cob", Of(r, Style("peatbrick")).SequenceEqual(["cob-none"]));
    foreach (var m in materials)
        Check($"patched: {m} unchanged", walls.Select(r => Of(r, Style(m))).Zip(others[m]).All(p => p.First.SequenceEqual(p.Second)));
    Check("drystone accent under a peat brick wall unchanged", Of(BlockRole.Plinth, new() { WallMaterial = "peatbrick", AccentMaterial = "drystone" })[0].StartsWith("drystone"));
}
catch (Exception ex) { fail++; Console.WriteLine("FAIL: " + ex); }
finally { h.UnpatchAll(h.Id); }

// The repair looks only at cells whose material is the loose brick: it must agree with Hearth & Hold for every role.
foreach (var r in Enum.GetValues<BlockRole>())
    foreach (var s in new StyleProfile[] { Style("peatbrick"), new() { WallMaterial = "peatbrick", AccentMaterial = "drystone", GableMaterial = "planks" }, new() { WallMaterial = "logs", AccentMaterial = "peatbrick", GableMaterial = "peatbrick" }, new() { WallMaterial = "logs", ChimneyMaterial = "peatbrick" } })
    {
        bool theirs;
        try { theirs = Of(r, s).FirstOrDefault() == "peatbrick"; } catch { continue; }
        Check($"{r}: repair and Hearth & Hold agree", theirs == (WallRules.Material(r, s) == "peatbrick"));
    }
Check("affected styles", WallRules.Affected(Style("peatbrick")) && !WallRules.Affected(Style("cob")) && WallRules.Affected(new() { WallMaterial = "logs", AccentMaterial = "peatbrick" }));
Check("a list with nothing else becomes cob", WallRules.Fix(["peatbrick"]).SequenceEqual(["cob-none"]));

// Underground holds: every step needs three open cells above it, in every turn, and nothing but the low wall blocks may change.
static List<(int X, int Y, int Z)> Low(BuildPlan p) => [.. p.Blocks.Where(b => b.Role == BlockRole.DungeonStairs)
    .SelectMany(b => Enumerable.Range(1, 3).Select(u => (b.X, b.Y + u, b.Z))).Where(c => p.Get(c.X, c.Item2, c.Z) is { Role: not (BlockRole.Air or BlockRole.Light) })];
Check("HoldGenerator.Generate found", HoldEntrance.Target() != null);
var homes = Enumerable.Range(0, 60).Select(i => Enumerable.Range(0, 1 + i % 16).Select(n => 1 + (n + i) % 6).ToList()).ToList();
BuildPlan Hold(int i) => HoldGenerator.Generate((ulong)(i * 7919 + 3), homes[i], Style("stonebricks"));
List<PlanBlock> Extras(BuildPlan p, int i) => [.. Furnishing.Overlay(p, "hold", "", "", (ulong)i, false).Blocks];
var old = Enumerable.Range(0, 60).Select(Hold).ToList();
var oldExtras = old.Select(Extras).ToList();
Check("unpatched: three blocks hang too low over the stairs of every hold (the bug)", old.All(p => Low(p).Count == 3 && Low(p).All(c => c.Y == 1)));
for (int i = 0; i < 60; i++)
    for (int level = 1; level <= 3; level++) Check($"deep level {level} has clear stairs", Low(HoldGenerator.Deep((ulong)i, level, Style("stonebricks"))).Count == 0);
try
{
    h.Patch(HoldEntrance.Target()!, postfix: new HarmonyMethod(typeof(HoldEntrance), nameof(HoldEntrance.Postfix)));
    for (int i = 0; i < 60; i++)
    {
        var now = Hold(i); var low = Low(old[i]);
        Check($"hold {i}: all stairs clear", Low(now).Count == 0);
        Check($"hold {i}: only the three wall blocks became air", now.Blocks.Count == old[i].Blocks.Count && now.Blocks.Zip(old[i].Blocks).Where(x => x.First != x.Second)
            .Select(x => x.Second.Role == BlockRole.Wall && x.First == x.Second with { Role = BlockRole.Air } ? (x.First.X, x.First.Y, x.First.Z) : default).ToHashSet().SetEquals(low));
        Check($"hold {i}: markers unchanged", now.Markers.SequenceEqual(old[i].Markers));
        Check($"hold {i}: furniture unchanged", Extras(now, i).SequenceEqual(oldExtras[i]));
        for (int t = 0; t < 4; t++)
        {
            var was = Low(old[i].Rotated(t)).ToHashSet();
            Check($"hold {i} turn {t}: the repair finds the same blocks in old and new plans",
                new[] { old[i], now }.All(p => HoldEntrance.Cells(p.Rotated(t)) is var c && c.All(x => x.Role == BlockRole.Wall) && c.Select(x => (x.X, x.Y, x.Z)).ToHashSet().SetEquals(was)));
        }
    }
}
catch (Exception ex) { fail++; Console.WriteLine("FAIL: " + ex); }
finally { h.UnpatchAll(h.Id); }

Console.WriteLine(fail == 0 ? $"PASS: {pass} wall fix checks" : $"{fail} failed, {pass} passed");
return fail == 0 ? 0 : 1;
