using System.Runtime.CompilerServices;
using HarmonyLib;
using HearthAndHold.Building;
using HearthAndHold.Core.Building;
using HearthAndHold.Core.Settlements;
using HearthAndHold.Core.Villages;
using HearthAndHold.Settlements;
using HearthAndHold.Villages;
using HearthAndHold.World;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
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
        Fields.Clear();
        Rounds.Clear();
        reported = false;
    }

    public static void Install(Harmony h)
    {
        HarmonyMethod Hook(string name) => new(typeof(Farms), name);
        h.Patch(AccessTools.Method(typeof(VillageLife), "Fields"), prefix: Hook(nameof(Before)), postfix: Hook(nameof(After)));
        Fields.Install(h);
        Watering.Install(h);
        Rounds.Install(h);
        h.Patch(AccessTools.Method(typeof(LiveVillagerSystem), "Dissolve"), postfix: Hook(nameof(Left)));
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

    static readonly string[] litter = { "looseboulders-", "loosestones-", "looseflints-", "looseores-", "loosestick", "flower-", "fern-", "tallfern", "mushroom-" };

    /// <summary>Natural ground, loose stones or wild plants where a crop should stand. Never crops, snow, trees or anything built.</summary>
    public static bool InTheWay(Block block) => block.Id != 0 && block.Code != null && !block.Code.Path.StartsWith("crop-", StringComparison.Ordinal) && NaturalBlocks.IsNatural(block)
        && (NaturalBlocks.IsGround(block) && block.BlockMaterial is EnumBlockMaterial.Soil or EnumBlockMaterial.Gravel or EnumBlockMaterial.Sand or EnumBlockMaterial.Stone or EnumBlockMaterial.Ore
            || litter.Any(p => block.Code.Path.StartsWith(p, StringComparison.Ordinal)));

    /// <summary>Digs away what lies on top of a tile, up to three blocks high. True when there was something.</summary>
    public static bool Dig(IWorldAccessor world, BlockPos tile, bool act = true)
    {
        var ba = world.BlockAccessor; var pos = tile.UpCopy(); bool any = false;
        for (int up = 0; up < 3; up++, pos.Up())
        {
            var block = ba.GetBlock(pos, BlockLayersAccess.Solid);
            if (!InTheWay(block) && !(any && block.Id != 0 && Weed(block.Code.ToString())) || Claimed(world, pos)) break;
            any = true;
            if (!act) break;
            ba.SetBlock(0, pos, BlockLayersAccess.Solid);
            ba.TriggerNeighbourBlockUpdate(pos);
        }
        return any;
    }

    /// <summary>Buildings with gates or crops out in the open: farms, animal pens and house gardens. Holds are underground.</summary>
    public static bool Tended(string kind) => kind is not ("hold" or "paths" or "furnish" or "adopted");

    /// <summary>Keeps animals off a plot and its soil fertile.</summary>
    public static void Look(BlockEntityFarmland soil)
    {
        if (C.ProtectCrops) protectedSoil.GetValue(soil, _ => tag);
        if (Improve(soil.OriginalFertility, soil.Nutrients, C.FertilityFloor)) soil.MarkDirty(true);
    }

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

    /// <summary>Whether someone claimed this spot. The game answers null, not an empty list, where there is no claim in the whole region.</summary>
    internal static bool Claimed(IWorldAccessor world, BlockPos pos) => world.Claims.Get(pos) is { Length: > 0 };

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
            if (C.GardenWater) foreach (var b in site.Buildings.Where(b => b.Done && (Tended(b.Kind) || b.Kind == "hold")).ToList())
            {
                if (serviced.TryGetValue((site.SettlementId, b.Id), out long last) && last == day || ____villages.Owned?.Invoke(site.SettlementId, b.Id) == true) continue;
                var laid = ____villages.Placer.PlanOf(b).plan;
                if (____villages.Placer.AreaLoaded(StructurePlacer.Bounds(b, laid)) && Watering.Convert(b, laid, site, ____api, ____villages) is { } watered)
                    ____api.Logger.Notification("[HHEconomy] Village {0}, {1} #{2}: {3}", site.SettlementId, b.Kind, b.Id, watered);
            }
            if (Fields.Improve(site, ____api, ____villages) is { } grown) serviced.Remove((site.SettlementId, grown));
            foreach (var farm in site.Buildings.Where(b => b.Done && (Tended(b.Kind) || b.Kind == "hold")))
            {
                // Holds have a farm room underground, and nothing else in them that needs this.
                bool hold = farm.Kind == "hold", field = hold || farm.Kind == "farm";
                var key = (site.SettlementId, farm.Id);
                var plan = ____villages.Placer.PlanOf(farm).Item1;
                if (!____villages.Placer.AreaLoaded(StructurePlacer.Bounds(farm, plan))) continue;
                bool daily = !serviced.TryGetValue(key, out long done) || done != day;
                foreach (var cell in plan.Blocks)
                {
                    if (cell.Role is not (BlockRole.FenceGate or BlockRole.Fence or BlockRole.Crop) || hold && cell.Role != BlockRole.Crop) continue;
                    if (cell.Role != BlockRole.FenceGate && !daily) continue;
                    if (cell.Role == BlockRole.Fence && !field) continue;
                    var pos = new BlockPos(farm.X + cell.X, farm.Y + cell.Y, farm.Z + cell.Z, 0);
                    if (Claimed(world, pos)) continue;
                    Block here = ba.GetBlock(pos);
                    if (cell.Role != BlockRole.Crop)
                    {
                        Boundary(world, pos, here, farm, plan, cell, ____villages, site, daily && field);
                        continue;
                    }
                    var below = pos.DownCopy();
                    if (Claimed(world, below) || ba.GetBlockEntity(below) is not BlockEntityFarmland soil) continue;
                    Look(soil);
                    if (field && season == Season.Autumn && soil.HasRipeCrop())
                        (__state ??= new()).Add(pos);
                    // Weed all year, so the fields are clear when spring comes. The native planting pass skips every tile that is not empty.
                    if (Weed(here.Code.ToString()))
                        ba.SetBlock(0, pos);
                    if (!field) Dig(world, below);
                    // Farmers dig and plant the farms on their rounds. Nobody else puts anything back in a house garden.
                    if (!field) Planting.Plant(world, soil, pos, cell.Variant);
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
                else if (world.ElapsedMilliseconds - start >= C.CloseGateAfterSeconds * 1000L && Shut(world, pos, door)) opened.Remove(pos);
            }
            else opened.Remove(pos);
        }
        if (!daily) return;
        if (C.RepairFences && block.Id == 0 && (cell.Y > 1 || ba.GetBlock(pos.DownCopy()).Code.Path == "packeddirt")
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
        if (gate || cell.Y > 1 || !C.RaiseExposedFences || !block.Code.Path.StartsWith("woodenfence-")) return;
        var top = pos.UpCopy();
        if (ba.GetBlock(top).Id != 0 || Claimed(world, top)) return;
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

    static bool InGateway(Entity e, BlockPos pos)
    {
        double dx = Math.Abs(e.Pos.X - pos.X - .5), dz = Math.Abs(e.Pos.Z - pos.Z - .5);
        if (e is EntityPlayer or HHVillager) return dx * dx + dz * dz < 1.6 * 1.6;
        double half = .5 + (e.CollisionBox?.XSize ?? .6) / 2;
        return dx < half && dz < half;
    }

    static bool Shut(IWorldAccessor world, BlockPos pos, BlockFenceGate gate)
    {
        // Leave room for people on their way through. An animal only counts when its body is in the gateway itself.
        if (world.GetEntitiesAround(pos.ToVec3d().Add(.5,.5,.5), 2.5f, 2, e => e.Alive && InGateway(e, pos)).Length > 0) return false;
        if (world.GetBlock(gate.CodeWithVariant("state", "closed")) is BlockFenceGate g && !g.IsOpened()) world.BlockAccessor.ExchangeBlock(g.Id, pos);
        return true;
    }

    /// <summary>The villagers are gone because no player is near. Hearth and Hold stops closing gates then, so close them all now.</summary>
    static void Left(int settlementId, ICoreServerAPI ____api, VillageSystem ____villages) => CloseAll(settlementId, ____api, ____villages, 12);

    static void CloseAll(int settlementId, ICoreServerAPI api, VillageSystem villages, int tries)
    {
        if (C.CloseGateAfterSeconds <= 0) return;
        try
        {
            var world = api.World;
            bool blocked = false;
            if (villages.SiteOf(settlementId) is not { } site) return;
            foreach (var b in site.Buildings.Where(b => b.Done && Tended(b.Kind)))
            {
                var plan = villages.Placer.PlanOf(b).Item1;
                if (!villages.Placer.AreaLoaded(StructurePlacer.Bounds(b, plan))) continue;
                foreach (var cell in plan.Blocks.Where(c => c.Role == BlockRole.FenceGate))
                {
                    var pos = new BlockPos(b.X + cell.X, b.Y + cell.Y, b.Z + cell.Z, 0);
                    if (world.BlockAccessor.GetBlock(pos) is BlockFenceGate gate && gate.IsOpened()
                        && !Claimed(world, pos))
                    {
                        if (Shut(world, pos, gate)) opened.Remove(pos); else blocked = true;
                    }
                }
            }
            // Something stands in a gateway. Try again for a minute, for as long as the area stays loaded.
            if (blocked && tries > 0) api.Event.RegisterCallback(_ => CloseAll(settlementId, api, villages, tries - 1), 5000);
        }
        catch (Exception ex) { Report(api, ex); }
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
