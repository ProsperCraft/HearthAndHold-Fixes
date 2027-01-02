using System.Reflection;
using HarmonyLib;
using HearthAndHold;
using HearthAndHold.Building;
using HearthAndHold.Core.Building;
using HearthAndHold.Core.Villages;
using HearthAndHold.Villages;
using HearthAndHold.World;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace ProsperCraft.HHIceFix;

/// <summary>Lets Hearth &amp; Hold build on top of glacier ice, and digs out towns it already built underneath.</summary>
public sealed class IceFixSystem : ModSystem
{
    public const string HarmonyId = "prospercraft.hhicefix";
    const string Key = "hhicefix:done";
    const int PlansPerPass = 4, Margin = 16;

    ICoreServerAPI api = null!;
    Harmony? harmony;
    VillageSystem? villages;
    HashSet<string>? done;
    long listener;
    bool stopped;

    public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;

    public static MethodInfo? Target() => AccessTools.Method(typeof(NaturalBlocks), nameof(NaturalBlocks.IsGround), [typeof(Block)]);

    public static bool GlacierIce(Block? block) => block is { Id: not 0, Code: { Domain: "game", Path: "glacierice" or "packedglacierice" } };

    public static void Postfix(Block block, ref bool __result) => __result = __result || GlacierIce(block);

    public override void StartServerSide(ICoreServerAPI sapi)
    {
        api = sapi;
        harmony = new Harmony(HarmonyId);
        if (IceLaw.Target() is { } law)
        {
            harmony.Patch(law, prefix: new HarmonyMethod(typeof(IceLaw), nameof(IceLaw.Prefix)));
            api.Logger.Notification("[HHIceFix] Active: breaking ice and snow in a town is no vandalism.");
        }
        else api.Logger.Error("[HHIceFix] Hearth & Hold changed how it notices vandalism; breaking ice in a town may still be a crime.");
        api.ChatCommands.Create("hhpardon")
            .WithDescription("Clears a player's fines and wanted status in every Hearth & Hold town")
            .RequiresPrivilege(Privilege.controlserver)
            .WithArgs(api.ChatCommands.Parsers.Word("player"))
            .HandleWith(args => Pardon((string)args[0]));
        if (Target() is not { } target)
        {
            api.Logger.Error("[HHIceFix] Hearth & Hold changed how it finds the ground; the ice fix is off.");
            return;
        }
        harmony.Patch(target, postfix: new HarmonyMethod(typeof(IceFixSystem), nameof(Postfix)));
        listener = api.Event.RegisterGameTickListener(_ => Pass(), 5000, 10000);
        api.Logger.Notification("[HHIceFix] Active: towns are built on top of glacier ice; buried ones are dug out as their areas load.");
    }

    public override void Dispose()
    {
        if (listener != 0) api.Event.UnregisterGameTickListener(listener);
        harmony?.UnpatchAll(HarmonyId);
        harmony = null;
        villages = null;
    }

    VillageSystem? Villages => villages ??= api.ModLoader.GetModSystem<HearthAndHoldMod>()?.Systems.OfType<VillageSystem>().FirstOrDefault();

    TextCommandResult Pardon(string name)
    {
        if (Villages is not { } system || DialogueServer.Current?.QuestsForTower is not { } state) return TextCommandResult.Error("Hearth & Hold is not ready yet");
        lock (system.Settlements.Lock)
        {
            var cleared = IceLaw.Pardon(state.Crimes, name);
            if (cleared.Count == 0) return TextCommandResult.Success($"No town wants {name}");
            var towns = cleared.Select(c => system.Settlements.Model?.GetSettlement(c.SettlementId)?.Name ?? $"town {c.SettlementId}").Distinct();
            return TextCommandResult.Success($"Cleared {cleared.Count} crimes and {cleared.Sum(c => c.Fine)} gears in fines for {cleared[0].PlayerName}: {string.Join(", ", towns)}");
        }
    }

    void Pass()
    {
        if (stopped) return;
        try
        {
            if (Villages is not { Placer: not null, Layer: not null } system) return;
            done ??= [.. api.WorldManager.SaveGame.GetData<List<string>>(Key) ?? []];
            List<(string Id, PlacedBuilding B, List<PlacedBuilding> Paths)> todo;
            lock (system.Layer.Lock)
                todo = system.Layer.State.Villages.SelectMany(v =>
                {
                    var paths = v.Buildings.Where(b => b.Kind == PlacedBuilding.PathsKind).ToList();
                    return v.Buildings.Where(b => b.Done && b.Kind != "furnish")
                        .Select(b => ($"{v.SettlementId}:{b.Id}:{b.X},{b.Y},{b.Z}:{b.Cells?.Count ?? 0}", b, paths));
                }).ToList();
            int plans = 0, before = done.Count;
            foreach (var (id, b, paths) in todo)
            {
                if (done.Contains(id) || !Loaded(b.X, b.Y, b.Z)) continue;
                if (++plans > PlansPerPass) break;
                if (DigOut(b, paths) is not { } dug) continue;
                done.Add(id);
                if (dug.Blocks > 0) api.Logger.Notification("[HHIceFix] Dug out a {0} at {1}, {2}, {3}: {4} blocks of ice and snow, {5} stairs", b.Kind, b.X, b.Y, b.Z, dug.Blocks, dug.Stairs);
                if (!dug.Fits) api.Logger.Notification("[HHIceFix] No room for a stairway at the {0} at {1}, {2}, {3}", b.Kind, b.X, b.Y, b.Z);
            }
            if (done.Count != before) api.WorldManager.SaveGame.StoreData(Key, done.ToList());
        }
        catch (Exception ex)
        {
            stopped = true;
            api.Logger.Error("[HHIceFix] Digging out old towns stopped; new towns are still built on the ice. {0}", ex);
        }
    }

    bool Loaded(int x, int y, int z) => api.World.BlockAccessor.GetChunkAtBlockPos(new BlockPos(x, y, z, 0)) != null;

    bool AreaLoaded(int x1, int z1, int x2, int z2, int y)
    {
        for (int x = x1 >> 5; x <= x2 >> 5; x++)
            for (int z = z1 >> 5; z <= z2 >> 5; z++)
                if (!Loaded(x << 5, y, z << 5) || !Loaded(x << 5, y + 12, z << 5)) return false;
        return true;
    }

    Cell Look(IBlockAccessor ba, BlockPos pos, int x, int y, int z)
    {
        pos.Set(x, y, z);
        if (ba.GetBlock(pos, BlockLayersAccess.Fluid).Id != 0) return Cell.Solid;
        var block = ba.GetBlock(pos, BlockLayersAccess.Solid);
        if (block.Id == 0) return Cell.Open;
        string path = block.Code is { Domain: "game" } code ? code.Path : "";
        if (GlacierIce(block) || path == "snowblock") return Cell.Ice;
        if (path.StartsWith("snowlayer-", StringComparison.Ordinal)) return Cell.Snow;
        if (path.StartsWith("stonepathstairs-", StringComparison.Ordinal)) return Cell.Stair;
        return block.GetCollisionBoxes(ba, pos) is { Length: > 0 } ? Cell.Solid : Cell.Open;
    }

    public static (int X, int Z) Front(Facing f) => f switch { Facing.North => (0, -1), Facing.East => (1, 0), Facing.West => (-1, 0), _ => (0, 1) };

    static string Name((int X, int Z) dir) => dir switch { (0, -1) => "north", (1, 0) => "east", (-1, 0) => "west", _ => "south" };

    /// <summary>Null while part of the surroundings is not loaded.</summary>
    (int Blocks, int Stairs, bool Fits)? DigOut(PlacedBuilding b, List<PlacedBuilding> townPaths)
    {
        var ba = api.World.BlockAccessor;
        BlockPos look = new(0, 0, 0, 0);
        Digger digger = new((x, y, z) => Look(ba, look, x, y, z));
        bool fits = true;
        if (b.Kind == PlacedBuilding.PathsKind)
        {
            var cells = Triples(b).ToList();
            if (cells.Count == 0) return (0, 0, true);
            if (!AreaLoaded(cells.Min(c => c.X), cells.Min(c => c.Z), cells.Max(c => c.X), cells.Max(c => c.Z), b.Y)) return null;
            foreach (var (x, y, z) in cells) digger.OpenPath(x, y + 1, z);
        }
        else
        {
            var plan = villages!.Placer.PlanOf(b).plan;
            var box = StructurePlacer.Bounds(b, plan);
            if (!AreaLoaded(box.X1 - Margin, box.Z1 - Margin, box.X2 + Margin, box.Z2 + Margin, b.Y)) return null;
            digger.AddPaths(townPaths.SelectMany(Triples).Select(c => (c.X, c.Z)));
            bool doors = plan.Blocks.Any(c => c.Role is BlockRole.Door or BlockRole.FenceGate);
            foreach (var m in plan.MarkersOf(MarkerKind.Door).Where(m => m.Index == 0))
                fits &= digger.OpenEntrance(b.X + m.X, b.Y + m.Y, b.Z + m.Z, Front(b.Facing), doors ? 1 : 2);
        }
        int blocks = 0, stairs = 0;
        BlockPos pos = new(0, 0, 0, 0);
        foreach (var c in digger.Changes)
        {
            pos.Set(c.X, c.Y, c.Z);
            if (Look(ba, look, c.X, c.Y, c.Z) is not (Cell.Ice or Cell.Snow) || api.World.Claims.Get(pos) is { Length: > 0 }) continue;
            var stair = c.Stair is { } dir ? api.World.GetBlock(new AssetLocation("game", $"stonepathstairs-up-{Name(dir)}-free")) : null;
            ba.SetBlock(stair?.Id ?? 0, pos);
            blocks++;
            if (stair != null) stairs++;
        }
        return (blocks, stairs, fits);
    }

    static IEnumerable<(int X, int Y, int Z)> Triples(PlacedBuilding b)
    {
        var cells = b.Cells ?? [];
        for (int i = 0; i + 2 < cells.Count; i += 3) yield return (cells[i], cells[i + 1], cells[i + 2]);
    }
}
