using System.Runtime.CompilerServices;
using HearthAndHold.Building;
using HearthAndHold.Core.Building;
using HearthAndHold.Core.Settlements;
using HearthAndHold.Core.Villages;
using HearthAndHold.Villages;
using HearthAndHold.World;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace ProsperCraft.HHVillageProtection;

/// <summary>Knows which blocks a village placed itself. Anything a player put down inside a village stays that player's.</summary>
public sealed class VillageProperty(ICoreServerAPI api, Func<VillageSystem?> find)
{
    const int Reach = 128, Fresh = 5000;
    sealed class Box { public Cuboidi Area = null!; public long Until; }
    readonly ConditionalWeakTable<PlacedBuilding, Box> boxes = new();
    readonly Dictionary<(int, int), (long Until, List<VillageSite> Sites)> near = new();
    VillageSystem? system;

    public VillageSystem? System => system ??= find();
    long Now => api.World.ElapsedMilliseconds;

    /// <summary>The name of the village that keeps a player from doing this here, or null.</summary>
    public string? Refuses(BlockPos pos, EnumBlockAccessFlags flag)
    {
        pos = Main(pos);
        if (flag != EnumBlockAccessFlags.BuildOrBreak && !Takes(pos)) return null;
        return OwnerOf(pos);
    }

    /// <summary>The name of the living village that owns the block at this place, or null.</summary>
    public string? OwnerOf(BlockPos pos)
    {
        if (System is not { Placer: not null } villages || pos.dimension != 0) return null;
        pos = Main(pos);
        var block = api.World.BlockAccessor.GetBlock(pos, BlockLayersAccess.Solid);
        if (block.Id == 0) return null;
        foreach (var site in Near(villages, pos))
        {
            if (Living(villages, site) is not { } name) continue;
            if (site.NoticeBoard is { Count: >= 3 } n && n[0] == pos.X && n[1] == pos.Y && n[2] == pos.Z) return name;
            for (int i = 0; i + 2 < site.Graves.Count; i += 3)
                if (site.Graves[i] == pos.X && site.Graves[i + 1] == pos.Y && site.Graves[i + 2] == pos.Z) return name;
            foreach (var b in site.Buildings.ToArray())
                if (Area(villages, b).Contains(pos.X, pos.Y, pos.Z) && Placed(villages, site, b, pos, block) && !Sold(site, b)) return name;
        }
        return null;
    }

    /// <summary>Its name while someone lives there and no player founded it.</summary>
    static string? Living(VillageSystem villages, VillageSite site)
    {
        if (site.Stage == VillageStage.Abandoned) return null;
        lock (villages.Settlements.Lock)
            return villages.Settlements.Model?.GetSettlement(site.SettlementId) is { IsDead: false, PlayerTown: false, Residents.Count: > 0 } s ? s.Name : null;
    }

    static bool Sold(VillageSite site, PlacedBuilding b) =>
        DialogueServer.Current?.QuestsForTower is { } quests && Housing.Owned(quests, site.SettlementId, b.Id);

    bool Placed(VillageSystem villages, VillageSite site, PlacedBuilding b, BlockPos pos, Block block)
    {
        var plan = villages.Placer.PlanOf(b).plan;
        int x = pos.X - b.X, y = pos.Y - b.Y, z = pos.Z - b.Z;
        string path = block.Code.Path;
        if (plan.Get(x, y, z) is not { Role: not BlockRole.Air } cell)
        {
            // Lamps that would hang in the air are put down lower than planned.
            if (!Lamp(path)) return false;
            for (int up = 1; up <= 6; up++)
                if (plan.Get(x, y + up, z) is { Role: BlockRole.Light } lamp) return Lamps.DropBy(plan, lamp) == up;
            return false;
        }
        switch (cell.Role)
        {
            case BlockRole.Water or BlockRole.Grass or BlockRole.Weeds or BlockRole.Overgrowth or BlockRole.Cobweb or BlockRole.Vine or BlockRole.Rubble or BlockRole.Scorched:
                return false;
            case BlockRole.Crop: return Crop(block);
            case BlockRole.Farmland: return path.StartsWith("farmland");
            case BlockRole.Light: return Lamp(path);
            case BlockRole.Shelf when path.StartsWith("barrel"): return true;
        }
        var meant = villages.PaletteFor(site).Resolve(cell, b.Style, "1");
        if (meant?.Code == null) return !NaturalBlocks.IsNatural(block);
        return block.Id == meant.Id || block.FirstCodePart() == meant.FirstCodePart()
            || Weathering.Aged(meant.Code.Path, pos.X, pos.Y, pos.Z) == path;
    }

    static bool Lamp(string path) => path.Contains("lantern") || path.StartsWith("torch");
    static bool Crop(Block block) => block.CropProps != null || block is BlockCrop || block.Code.Path.StartsWith("crop-") || block.Code.Path.StartsWith("deadcrop");

    /// <summary>Whether using the block, rather than breaking it, takes something. Doors, beds, seats, hearths, anvils, forges and querns stay open to all.</summary>
    bool Takes(BlockPos pos)
    {
        var ba = api.World.BlockAccessor;
        var block = ba.GetBlock(pos, BlockLayersAccess.Solid);
        if (block.Id == 0) return false;
        if (Crop(block) || block is BlockSkep or BlockBunchOCandles or BlockToolRack || block.HasBehavior<BlockBehaviorHarvestable>() || block.HasBehavior<BlockBehaviorRightClickPickup>()) return true;
        string path = block.Code.Path;
        if (path.StartsWith("henbox")) return true;
        return ba.GetBlockEntity(pos) switch
        {
            BlockEntityFirepit or BlockEntityQuern or BlockEntityForge or BlockEntityAnvil or BlockEntityTrough or BlockEntityOven or BlockEntityFarmland => false,
            IBlockEntityContainer => true,
            _ => false
        };
    }

    /// <summary>Doors, trunks and the like fill several places; only one of them is the block itself.</summary>
    BlockPos Main(BlockPos pos)
    {
        var part = api.World.BlockAccessor.GetBlock(pos, BlockLayersAccess.Solid).GetInterface<IMultiblockOffset>(api.World, pos);
        return part?.GetControlBlockPos(pos) ?? pos;
    }

    List<VillageSite> Near(VillageSystem villages, BlockPos pos)
    {
        var key = (pos.X >> 5, pos.Z >> 5); long now = Now;
        lock (near)
        {
            if (near.TryGetValue(key, out var known) && known.Until > now) return known.Sites;
            if (near.Count > 500) near.Clear();
            List<VillageSite> sites;
            lock (villages.Layer.Lock)
                sites = villages.Layer.State.Villages.Where(v => v.SettlementId > 0 && Math.Abs(v.CenterX - pos.X) < Reach + 32 && Math.Abs(v.CenterZ - pos.Z) < Reach + 32).ToList();
            near[key] = (now + Fresh, sites);
            return sites;
        }
    }

    Cuboidi Area(VillageSystem villages, PlacedBuilding b)
    {
        var box = boxes.GetOrCreateValue(b);
        if (box.Area == null || box.Until < Now)
        {
            var plan = villages.Placer.PlanOf(b).plan;
            box.Area = b.Kind == PlacedBuilding.PathsKind
                ? new Cuboidi(b.X, b.Y + plan.MinY, b.Z, b.X + plan.SizeX, b.Y + plan.MaxY + 1, b.Z + plan.SizeZ)
                : StructurePlacer.Bounds(b, plan);
            box.Until = Now + Fresh;
        }
        return box.Area;
    }
}
