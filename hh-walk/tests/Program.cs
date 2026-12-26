using HarmonyLib;
using ProsperCraft.HHWalk;
using Vintagestory.API.Datastructures;
using System.Runtime.Loader;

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
    var h = new Harmony("hhwalk.test");
    WalkSystem.Install(h);
    foreach (var type in new[] {"villagerrace", "villagerchild", "villager"})
    {
        var file = Path.Combine(Environment.GetEnvironmentVariable("HH_DIR")!, "assets/hearthandhold/entities", type + ".json");
        var entity = new JsonObject(Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(file)));
        var routine = entity["server"]["behaviors"].AsArray()!.SelectMany(x => x["aitasks"].AsArray() ?? [])
            .Single(x => x["code"].AsString() == "hhroutine");
        var before = routine["animation"].AsString();
        var result = WalkSystem.Correct(type + "-male", routine);
        if (type == "villagerrace" && (before != "idle1" || result["animation"].AsString() != "walk"
            || !entity["client"]["animations"].AsArray()!.Any(x => x["animation"].AsString() == "walk")))
            throw new Exception("Missing adult walk clip");
        if (type != "villagerrace" && result != routine || before != routine["animation"].AsString())
            throw new Exception("Unrelated animation changed");
        Console.WriteLine($"{type} {before} -> {result["animation"].AsString()}");
    }
    h.UnpatchAll(h.Id);
}
