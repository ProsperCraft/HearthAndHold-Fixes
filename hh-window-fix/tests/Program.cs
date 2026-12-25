using System.Runtime.CompilerServices;
using HarmonyLib;
using HearthAndHold.Building;
using HearthAndHold.Core.Building;
using ProsperCraft.HHWindowFix;

int pass = 0, fail = 0;
void Check(string name, bool ok) { if (ok) pass++; else { fail++; Console.WriteLine("FAIL: " + name); } }

Check("ns becomes ew", WindowRules.Swap("glasspane-leaded-oak-ns") == "glasspane-leaded-oak-ew");
Check("ew becomes ns", WindowRules.Swap("glasspane-leaded-*-ew") == "glasspane-leaded-*-ns");
Check("wildcard wood kept", WindowRules.Swap("glasspane-leaded-{wood}-ns") == "glasspane-leaded-{wood}-ew");
Check("other codes untouched", WindowRules.Swap("debarkedlog-oak-ud") == "debarkedlog-oak-ud");
Check("pane detected", WindowRules.IsPane("glasspane-leaded-oak-ns") && !WindowRules.IsPane("planks-oak-ns"));

var target = WindowFixSystem.FindPatterns();
Check("BlockPalette.Patterns found", target != null);
var palette = (BlockPalette)RuntimeHelpers.GetUninitializedObject(typeof(BlockPalette));
List<string> Window(Facing f) => palette.Patterns(new PlanBlock(0, 2, 0, BlockRole.Window, f), null!).ToList();

// Unpatched Hearth & Hold: a north-south wall (Facing.North) gets the "-ns" pane, the bug.
var before = Window(Facing.North);
Check("unpatched: north window uses -ns (the bug)", before.Count > 0 && before.All(p => p.EndsWith("-ns")));

var h = new Harmony("test." + WindowFixSystem.HarmonyId);
try
{
    h.Patch(target!, postfix: new HarmonyMethod(typeof(WindowFixSystem), nameof(WindowFixSystem.PatternsPostfix)));
    var north = Window(Facing.North);
    var east = Window(Facing.East);
    Check("patched: north-south wall gets -ew pane", north.Count > 0 && north.All(p => p.EndsWith("-ew")));
    Check("patched: east-west wall gets -ns pane", east.Count > 0 && east.All(p => p.EndsWith("-ns")));
    Check("patched: south same as north", Window(Facing.South).SequenceEqual(north));
    Check("patched: west same as east", Window(Facing.West).SequenceEqual(east));
    Console.WriteLine("  north patterns: " + string.Join(", ", north));
}
catch (Exception ex) { fail++; Console.WriteLine("FAIL: " + ex.GetType().Name + ": " + ex.Message); }
finally { h.UnpatchAll(h.Id); }

// Existing-pane repair rule
Check("wall running east-west wants ns", PaneRepair.WantedAxis(2, 0) == "ns");
Check("wall running north-south wants ew", PaneRepair.WantedAxis(0, 2) == "ew");
Check("furniture on one side still decided", PaneRepair.WantedAxis(2, 1) == "ns" && PaneRepair.WantedAxis(1, 2) == "ew");
Check("enclosed pane left alone", PaneRepair.WantedAxis(2, 2) == null);
Check("free-standing pane left alone", PaneRepair.WantedAxis(1, 1) == null && PaneRepair.WantedAxis(0, 0) == null);
var hh = new HearthAndHold.HearthAndHoldMod();
Check("no village system before Hearth & Hold starts", WindowFixSystem.FindVillages(hh) == null && WindowFixSystem.FindVillages(null) == null);
var village = (HearthAndHold.Villages.VillageSystem)RuntimeHelpers.GetUninitializedObject(typeof(HearthAndHold.Villages.VillageSystem));
((List<HearthAndHold.Infrastructure.IHHSystem>)AccessTools.Field(typeof(HearthAndHold.HearthAndHoldMod), "_systems").GetValue(hh)!).Add(village);
Check("village system found after Hearth & Hold has started", ReferenceEquals(WindowFixSystem.FindVillages(hh), village));
Check("WorldLayer.Lock and State.Villages exist", typeof(HearthAndHold.World.WorldLayer).GetField("Lock") != null && typeof(HearthAndHold.Core.Villages.WorldLayerState).GetProperty("Villages") != null);

Console.WriteLine(fail == 0 ? $"PASS: {pass} window fix checks" : $"{fail} failed, {pass} passed");
return fail == 0 ? 0 : 1;
