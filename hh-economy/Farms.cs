using System.Runtime.CompilerServices;
using HarmonyLib;
using HearthAndHold.Building;
using HearthAndHold.Core.Building;
using HearthAndHold.Core.Settlements;
using HearthAndHold.Core.Villages;
using HearthAndHold.Settlements;
using HearthAndHold.Villages;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace ProsperCraft.HHEconomy;

public static class Farms
{
    static Balance C => Economy.Rules;
    static readonly ConditionalWeakTable<BlockEntityFarmland, object> protectedSoil = new();
    static readonly Dictionary<(int,int),long> serviced = new();
    static readonly Dictionary<BlockPos,long> opened = new();
    static readonly object tag = new();
    static bool reported;

    public static void Clear()
    {
        protectedSoil.Clear();
        serviced.Clear();
        opened.Clear();
        reported = false;
    }

    public static void Install(Harmony h)
    {
        HarmonyMethod Hook(string name) => new(typeof(Farms), name);
        h.Patch(AccessTools.Method(typeof(VillageLife), "Fields"), prefix: Hook(nameof(Before)), postfix: Hook(nameof(After)));
        if (!C.ProtectCrops) return;
        h.Patch(AccessTools.Method(typeof(BlockEntityFarmland), "IsSuitableFor"), prefix: Hook(nameof(Forage)));
        h.Patch(AccessTools.Method(typeof(BlockEntityFarmland), "ConsumeOnePortion"), prefix: Hook(nameof(Eat)));
    }

    static bool Forage(BlockEntityFarmland __instance, ref bool __result)
    {
        if (!protectedSoil.TryGetValue(__instance, out _)) return true;
        __result = false;
        return false;
    }
    static bool Eat(BlockEntityFarmland __instance, ref float __result)
    {
        if (!protectedSoil.TryGetValue(__instance, out _)) return true;
        __result = 0;
        return false;
    }

    public static bool Weed(string code) => code.StartsWith("game:tallgrass-", StringComparison.Ordinal)
        || code.StartsWith("game:flower-horsetail-", StringComparison.Ordinal) || code == "game:deadcrop";

    public static bool Improve(int[] baseline, float[] current, int floor)
    {
        bool changed = false;
        for (int i = 0; i < 3; i++)
        {
            if (baseline[i] < floor) { baseline[i] = floor; changed = true; }
            if (current[i] < floor) { current[i] = floor; changed = true; }
        }
        return changed;
    }

    static void Before(VillageSite site, Season season, ICoreServerAPI ____api, VillageSystem ____villages,
        SettlementSystem ____settlements, out List<BlockPos>? __state)
    {
        __state = null;
        try
        {
            long day = ____settlements.SimDay;
            lock (____settlements.Lock)
            {
                var s = ____settlements.Model?.GetSettlement(site.SettlementId);
                if (s == null || s.IsDead || s.PlayerTown) return;
            }
            var world = ____api.World;
            var ba = world.BlockAccessor;
            foreach (var farm in site.Buildings.Where(b => b.Done && b.Kind == "farm"))
            {
                var key = (site.SettlementId, farm.Id);
                var plan = ____villages.Placer.PlanOf(farm).Item1;
                if (!____villages.Placer.AreaLoaded(StructurePlacer.Bounds(farm, plan))) continue;
                bool daily = !serviced.TryGetValue(key, out long done) || done != day;
                foreach (var cell in plan.Blocks)
                {
                    if (cell.Role is not (BlockRole.FenceGate or BlockRole.Fence or BlockRole.Crop)) continue;
                    if (!daily && cell.Role != BlockRole.FenceGate) continue;
                    var pos = new BlockPos(farm.X + cell.X, farm.Y + cell.Y, farm.Z + cell.Z, 0);
                    if (world.Claims.Get(pos).Length > 0) continue;
                    Block here = ba.GetBlock(pos);
                    if (cell.Role != BlockRole.Crop)
                    {
                        Boundary(world, pos, here, farm, plan, cell, ____villages, site, daily);
                        continue;
                    }
                    var below = pos.DownCopy();
                    if (world.Claims.Get(below).Length > 0 || ba.GetBlockEntity(below) is not BlockEntityFarmland soil) continue;
                    if (C.ProtectCrops) protectedSoil.GetValue(soil, _ => tag);
                    if (Improve(soil.OriginalFertility, soil.Nutrients, C.FertilityFloor)) soil.MarkDirty(true);
                    if (season == Season.Autumn && soil.HasRipeCrop())
                        (__state ??= new()).Add(pos);
                    // Let the native daily planting pass choose the crop and respect the available farmers.
                    if (season is Season.Spring or Season.Summer && Weed(here.Code.ToString()))
                        ba.SetBlock(0, pos);
                }
                serviced[key] = day;
            }
        }
        catch (Exception ex) { Report(____api, ex); }
    }

    static void Boundary(IWorldAccessor world, BlockPos pos, Block block, PlacedBuilding farm, BuildPlan plan,
        PlanBlock cell, VillageSystem villages, VillageSite site, bool daily)
    {
        var ba = world.BlockAccessor;
        bool gate = cell.Role == BlockRole.FenceGate;
        if (gate && C.CloseGateAfterSeconds > 0)
        {
            if (block is BlockFenceGate door && door.IsOpened())
            {
                if (!opened.TryGetValue(pos, out long start)) opened[pos] = world.ElapsedMilliseconds;
                else if (world.ElapsedMilliseconds - start >= C.CloseGateAfterSeconds * 1000L &&
                    world.GetEntitiesAround(pos.ToVec3d().Add(.5,.5,.5), 1.6f, 2).Length == 0)
                {
                    var closed = world.GetBlock(block.CodeWithVariant("state", "closed"));
                    if (closed is BlockFenceGate g && !g.IsOpened()) ba.ExchangeBlock(closed.Id, pos);
                    opened.Remove(pos);
                }
            }
            else opened.Remove(pos);
        }
        if (!daily) return;
        if (C.RepairFences && block.Id == 0 && ba.GetBlock(pos.DownCopy()).Code.Path == "packeddirt"
            && world.GetEntitiesAround(pos.ToVec3d().Add(.5,.5,.5), 1, 1.5f).Length == 0)
        {
            bool Connect(int x, int z) => plan.Get(cell.X + x, cell.Y, cell.Z + z)?.Role is BlockRole.Fence or BlockRole.FenceGate;
            string conn = (Connect(0,-1) ? "n" : "") + (Connect(1,0) ? "e" : "") +
                (Connect(0,1) ? "s" : "") + (Connect(-1,0) ? "w" : "");
            var replacement = villages.PaletteFor(site).Resolve(cell, farm.Style, null, conn);
            if (replacement != null && replacement.Id != 0)
            {
                ba.SetBlock(replacement.Id, pos);
                block = replacement;
            }
        }
        if (gate || !C.RaiseExposedFences || !block.Code.Path.StartsWith("woodenfence-")) return;
        var top = pos.UpCopy();
        if (ba.GetBlock(top).Id != 0 || world.Claims.Get(top).Length > 0) return;
        for (int x = -1; x <= 1; x++)
        for (int z = -1; z <= 1; z++)
        {
            if (x == 0 && z == 0) continue;
            var adjacent = ba.GetBlock(pos.AddCopy(x,0,z));
            if (!adjacent.SideSolid[BlockFacing.UP.Index] || adjacent.Code.Path.Contains("fence")) continue;
            if (world.GetEntitiesAround(top.ToVec3d().Add(.5,.5,.5), .9f, 1.2f).Length == 0)
                ba.SetBlock(block.Id, top);
            return;
        }
    }

    static void After(VillageSite site, ICoreServerAPI ____api, SettlementSystem ____settlements, List<BlockPos>? __state)
    {
        if (__state == null) return;
        try
        {
            int harvested = __state.Count(p => ____api.World.BlockAccessor.GetBlock(p).Id == 0);
            lock (____settlements.Lock)
            {
                if (____settlements.Model?.GetSettlement(site.SettlementId) is { IsDead: false } s)
                    s.Grain += harvested * C.GrainPerHarvest;
            }
        }
        catch (Exception ex) { Report(____api, ex); }
    }

    static void Report(ICoreServerAPI api, Exception ex)
    {
        if (!reported) api.Logger.Warning("[HHEconomy] Farm maintenance error {0}", ex);
        reported = true;
    }
}
