using HarmonyLib;
using HearthAndHold;
using HearthAndHold.Building;
using HearthAndHold.Core.Building;
using HearthAndHold.Core.Villages;
using HearthAndHold.Villages;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;

namespace ProsperCraft.HHWindowFix;

/// <summary>Swaps the pane axis Hearth &amp; Hold chooses for window blocks, so panes sit in the wall.</summary>
public sealed class WindowFixSystem : ModSystem
{
    public const string HarmonyId = "prospercraft.hhwindowfix";
    const string DoneKey = "prospercraft-hhwindowfix-done";
    VillageSystem? villages;
    bool reportedMissing;
    Harmony? harmony;
    ICoreServerAPI sapi = null!;
    HashSet<string> done = new();
    long listener;
    int turned, buildingsChecked;

    public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;

    public static System.Reflection.MethodInfo? FindPatterns() => AccessTools.Method(typeof(BlockPalette), nameof(BlockPalette.Patterns));

    public override void StartServerSide(ICoreServerAPI api)
    {
        var target = FindPatterns();
        if (target == null)
        {
            api.Logger.Error("[HHWindowFix] Hearth & Hold changed its block palette; the window fix is disabled.");
            return;
        }
        sapi = api;
        harmony = new Harmony(HarmonyId);
        harmony.Patch(target, postfix: new HarmonyMethod(typeof(WindowFixSystem), nameof(PatternsPostfix)));
        api.Event.SaveGameLoaded += () =>
        {
            try { done = new HashSet<string>(SerializerUtil.Deserialize<List<string>>(api.WorldManager.SaveGame.GetData(DoneKey)) ?? new()); }
            catch { done = new(); }
        };
        api.Event.GameWorldSave += () => api.WorldManager.SaveGame.StoreData(DoneKey, SerializerUtil.Serialize(done.ToList()));
        listener = api.Event.RegisterGameTickListener(_ => RepairTick(), 20000, 30000);
        api.Logger.Notification("[HHWindowFix] Active: Hearth & Hold window panes will be placed in line with their walls; existing village panes are turned as their areas load.");
    }

    public override void Dispose()
    {
        harmony?.UnpatchAll(HarmonyId);
        harmony = null;
        villages = null;
    }

    /// <summary>
    /// Hearth &amp; Hold loads before this mod and builds its village system while starting, so ask it for the
    /// finished system. Hooking the constructor from here is always too late (the 1.0.0 bug).
    /// </summary>
    public static VillageSystem? FindVillages(HearthAndHoldMod? hh) => hh?.Systems.OfType<VillageSystem>().FirstOrDefault();

    public static IEnumerable<string> BuildingKeys(VillageSite v) =>
        v.Buildings.Where(b => b.Done && b.Kind != "paths" && b.Kind != "furnish").Select(b => v.SettlementId + ":" + b.Id);

    void RepairTick()
    {
        villages ??= FindVillages(sapi.ModLoader.GetModSystem<HearthAndHoldMod>());
        if (villages?.Layer is not { } layer)
        {
            if (!reportedMissing) sapi.Logger.Error("[HHWindowFix] Could not find Hearth & Hold's villages; existing windows will not be turned.");
            reportedMissing = true;
            return;
        }
        List<(string key, int x, int y, int z)> todo;
        try
        {
            lock (layer.Lock)
                todo = layer.State.Villages.Where(v => v.SettlementId > 0)
                    .SelectMany(v => v.Buildings.Where(b => b.Done && b.Kind != "paths" && b.Kind != "furnish")
                        .Select(b => (v.SettlementId + ":" + b.Id, b.X, b.Y, b.Z)))
                    .Where(t => !done.Contains(t.Item1)).ToList();
        }
        catch (Exception ex) { sapi.Logger.Warning("[HHWindowFix] Could not read villages: {0}", ex.Message); return; }

        int before = turned, scanned = 0;
        foreach (var (key, x, y, z) in todo)
        {
            if (scanned >= 8) break; // spread big batches over several ticks
            if (!AreaLoaded(x, y, z)) continue;
            scanned++;
            try { RepairArea(x, y, z); done.Add(key); buildingsChecked++; }
            catch (Exception ex) { sapi.Logger.Warning("[HHWindowFix] Repair at {0},{1},{2} failed: {3}", x, y, z, ex.Message); done.Add(key); }
        }
        if (scanned > 0) sapi.Logger.Notification("[HHWindowFix] Turned {0} village window panes so far ({1} buildings checked).", turned, buildingsChecked);
    }

    bool AreaLoaded(int x, int y, int z)
    {
        int cs = Vintagestory.API.Config.GlobalConstants.ChunkSize;
        for (int cx = (x - PaneRepair.Radius) / cs; cx <= (x + PaneRepair.Radius) / cs; cx++)
            for (int cz = (z - PaneRepair.Radius) / cs; cz <= (z + PaneRepair.Radius) / cs; cz++)
                if (sapi.WorldManager.GetMapChunk(cx, cz) == null || sapi.WorldManager.GetChunk(cx, y / cs, cz) == null) return false;
        return true;
    }

    void RepairArea(int x, int y, int z)
    {
        var ba = sapi.World.BlockAccessor;
        var pos = new BlockPos(0, 0, 0, 0);
        for (int px = x - PaneRepair.Radius; px <= x + PaneRepair.Radius; px++)
            for (int pz = z - PaneRepair.Radius; pz <= z + PaneRepair.Radius; pz++)
                for (int py = Math.Max(1, y - PaneRepair.Below); py <= y + PaneRepair.Above; py++)
                {
                    pos.Set(px, py, pz);
                    if (ba.GetChunkAtBlockPos(pos) == null) continue;
                    var block = ba.GetBlock(pos);
                    var path = block.Code?.Path;
                    if (path == null || !path.StartsWith("glasspane-leaded-", StringComparison.Ordinal)) continue;
                    string axis = path[^2..];
                    int we = WallLike(ba, pos.WestCopy(), BlockFacing.EAST) + WallLike(ba, pos.EastCopy(), BlockFacing.WEST);
                    int ns = WallLike(ba, pos.NorthCopy(), BlockFacing.SOUTH) + WallLike(ba, pos.SouthCopy(), BlockFacing.NORTH);
                    var want = PaneRepair.WantedAxis(we, ns);
                    if (want == null || want == axis) continue;
                    var turnedBlock = ba.GetBlock(new AssetLocation(block.Code!.Domain, path[..^2] + want));
                    if (turnedBlock == null || turnedBlock.Id == 0) continue;
                    ba.ExchangeBlock(turnedBlock.Id, pos.Copy());
                    turned++;
                }
    }

    static int WallLike(IBlockAccessor ba, BlockPos p, BlockFacing faceTowardPane)
    {
        var b = ba.GetBlock(p);
        if (b.Id == 0) return 0;
        if (b.Code?.Path.StartsWith("glasspane-", StringComparison.Ordinal) == true) return 1;
        return b.SideIsSolid(ba, p, faceTowardPane.Index) ? 1 : 0;
    }

    public static void PatternsPostfix(PlanBlock b, ref IEnumerable<string> __result)
    {
        if (b.Role != BlockRole.Window || __result == null) return;
        __result = __result.Select(p => WindowRules.IsPane(p) ? WindowRules.Swap(p) : p).ToList();
    }
}
