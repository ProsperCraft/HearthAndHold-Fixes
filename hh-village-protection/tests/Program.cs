using System.Reflection;
using System.Runtime.Loader;
using HarmonyLib;
using ProsperCraft.HHVillageProtection;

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
    void Check(bool ok, string label) { if (!ok) throw new Exception(label); count++; }
    const BindingFlags F = BindingFlags.Static | BindingFlags.NonPublic;
    MethodInfo Hook(string name) => typeof(Protection).GetMethod(name, F)!;

    // The game methods the mod relies on still have the expected shape.
    var claimant = AccessTools.Method(AccessTools.TypeByName("Vintagestory.Common.WorldMap") ?? Assembly.LoadFrom(Path.Combine(Environment.GetEnvironmentVariable("VINTAGE_STORY")!, "VintagestoryLib.dll")).GetType("Vintagestory.Common.WorldMap"), "GetBlockingLandClaimant");
    Check(claimant != null && claimant.GetParameters().Select(p => p.Name).SequenceEqual(["forPlayer", "pos", "accessFlag"]), "claim check");
    var blast = AccessTools.Method(AccessTools.TypeByName("Vintagestory.Server.ServerMain"), "CreateExplosion");
    var before = PatchProcessor.GetOriginalInstructions(blast);
    var after = ((IEnumerable<CodeInstruction>)Hook("Blast").Invoke(null, [before.Select(i => new CodeInstruction(i)).ToList()])!).ToList();
    Check(before.Count == after.Count && after.Count(i => Equals(i.operand, Hook("Explode"))) == 1, "one block call replaced in explosions");

    var palette = AccessTools.Method(typeof(HearthAndHold.Building.BlockPalette), "DecorPatterns");
    Check(palette != null, "palette");
    string[] Copper(params string[] codes) { object[] a = [codes]; Hook("Copper").Invoke(null, a); return (string[])a[0]; }
    Check(Copper("anvil-iron", "anvil-copper", "anvil-tinbronze").SequenceEqual(["anvil-copper"]), "copper only");
    Check(Copper("forge").SequenceEqual(["forge"]), "others unchanged");
    Console.WriteLine($"{count} checks passed");
}
