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

Console.WriteLine(fail == 0 ? $"PASS: {pass} wall fix checks" : $"{fail} failed, {pass} passed");
return fail == 0 ? 0 : 1;
