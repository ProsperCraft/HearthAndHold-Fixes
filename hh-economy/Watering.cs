using HarmonyLib;
using HearthAndHold.Building;
using HearthAndHold.Core.Building;
using HearthAndHold.Core.Villages;
using HearthAndHold.Villages;
using HearthAndHold.World;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace ProsperCraft.HHEconomy;

/// <summary>Lays out the water in every village plot the way a good garden has it: one water block in the middle of each three by three, so no tile is more
/// than one step from water. Soil next to water stays 75% moist, two steps away 50%, three steps 25%, and beyond that it only gets rain.
/// The layout follows from the plan alone, so nothing extra is saved.</summary>
public static class Watering
{
    static readonly (int X, int Z)[] sides = { (1, 0), (-1, 0), (0, 1), (0, -1) };

    public static void Install(Harmony h) =>
        h.Patch(AccessTools.Method(typeof(PlacedBuilding), nameof(PlacedBuilding.Plan)), postfix: new(typeof(Watering), nameof(Planned)));

    static void Planned(PlacedBuilding __instance, BuildPlan __result)
    {
        // Ruins, camps and roads have no living fields.
        if (Economy.Rules.GardenWater && (Farms.Tended(__instance.Kind) || __instance.Kind == "hold") && !__instance.Kind.StartsWith("ruin-", StringComparison.Ordinal)) Lay(__result);
    }

    /// <summary>First water and then every third tile, so that both ends are at most one step from water. Only one start does that unless the length is 3n + 2.</summary>
    static int[] Starts(int length) => (length % 3) switch { 0 => [1], 1 => [0], _ => [1, 0] };

    static bool Near((int X, int Z) a, (int X, int Z) b) => Math.Abs(a.X - b.X) <= 1 && Math.Abs(a.Z - b.Z) <= 1;

    /// <summary>The plots of a plan: soil that hangs together, with the channels in it. A well without soil beside it is none.</summary>
    public static List<(int Y, HashSet<(int X, int Z)> Cells)> Plots(BuildPlan plan)
    {
        var found = new List<(int, HashSet<(int, int)>)>(); var seen = new HashSet<(int, int, int)>();
        foreach (var start in plan.Blocks.Where(c => c.Role == BlockRole.Farmland).ToList())
        {
            if (!seen.Add((start.X, start.Y, start.Z))) continue;
            var cells = new HashSet<(int, int)>(); var todo = new Queue<(int X, int Z)>(); todo.Enqueue((start.X, start.Z));
            while (todo.TryDequeue(out var at))
            {
                cells.Add(at);
                foreach (var (dx, dz) in sides)
                    if (plan.Get(at.X + dx, start.Y, at.Z + dz)?.Role is BlockRole.Farmland or BlockRole.Water && seen.Add((at.X + dx, start.Y, at.Z + dz))) todo.Enqueue((at.X + dx, at.Z + dz));
            }
            found.Add((start.Y, cells));
        }
        return found;
    }

    public static void Lay(BuildPlan plan)
    {
        foreach (var (y, cells) in Plots(plan))
        {
            int x1 = cells.Min(c => c.X), x2 = cells.Max(c => c.X), z1 = cells.Min(c => c.Z), z2 = cells.Max(c => c.Z);
            // Not where a scarecrow or bale stands, and not where people step in through the gate.
            bool Free((int X, int Z) c) => plan.Get(c.X, y + 1, c.Z)?.Role is null or BlockRole.Air or BlockRole.Crop
                && !sides.Any(d => plan.Get(c.X + d.X, y + 1, c.Z + d.Z)?.Role == BlockRole.FenceGate);
            var wet = x1 == x2 || z1 == z2 ? Beside(plan, y, cells) : null;
            if (wet == null)
                foreach (int sx in Starts(x2 - x1 + 1)) foreach (int sz in Starts(z2 - z1 + 1))
                {
                    var next = cells.Where(c => (c.X - x1 - sx) % 3 == 0 && c.X - x1 >= sx && (c.Z - z1 - sz) % 3 == 0 && c.Z - z1 >= sz && Free(c)).ToHashSet();
                    while (cells.Where(c => !next.Any(w => Near(w, c))).ToList() is { Count: > 0 } dry)
                    {
                        var best = cells.Where(c => !next.Contains(c) && Free(c)).Select(c => (Cell: c, Gain: dry.Count(d => Near(d, c))))
                            .Where(c => c.Gain > 0).OrderByDescending(c => c.Gain).ThenBy(c => c.Cell).Select(c => ((int, int)?)c.Cell).FirstOrDefault();
                        if (best is not { } add) break;
                        next.Add(add);
                    }
                    if (wet == null || next.Count < wet.Count) wet = next;
                }
            var crops = cells.Where(c => plan.Get(c.X, y + 1, c.Z)?.Role == BlockRole.Crop).ToDictionary(c => c, c => plan.Get(c.X, y + 1, c.Z)!.Value.Variant);
            foreach (var c in wet!)
            {
                plan.Set(c.X, y, c.Z, BlockRole.Water);
                plan.Set(c.X, y + 1, c.Z, BlockRole.Air);
            }
            foreach (var c in cells.Where(c => !wet.Contains(c) && plan.Get(c.X, y, c.Z)?.Role == BlockRole.Water).OrderBy(c => c))
            {
                plan.Set(c.X, y, c.Z, BlockRole.Farmland);
                byte kind = crops.Count == 0 ? (byte)0 : crops.OrderBy(o => Math.Abs(o.Key.X - c.X) + Math.Abs(o.Key.Z - c.Z)).ThenBy(o => o.Key).First().Value;
                plan.Set(c.X, y + 1, c.Z, BlockRole.Crop, Facing.North, kind);
            }
            // Places to stand and work move off the water.
            for (int i = 0; i < plan.Markers.Count; i++)
            {
                var m = plan.Markers[i];
                if (m.Kind != MarkerKind.Field || m.Y != y + 1 || !wet.Contains((m.X, m.Z))) continue;
                var dry = cells.Where(c => !wet.Contains(c) && plan.Get(c.X, y + 1, c.Z)?.Role == BlockRole.Crop && !plan.Markers.Any(o => o.Kind == MarkerKind.Field && o.X == c.X && o.Z == c.Z && o.Y == y + 1))
                    .OrderBy(c => Math.Abs(c.X - m.X) + Math.Abs(c.Z - m.Z)).ThenBy(c => c).Select(c => ((int X, int Z)?)c).FirstOrDefault();
                if (dry is { } to) plan.Markers[i] = m with { X = to.X, Z = to.Z };
            }
        }
    }

    /// <summary>A single row, as in many house gardens, has flowers along both sides. The water takes the place of some of those, so no crop is lost.</summary>
    static HashSet<(int X, int Z)>? Beside(BuildPlan plan, int y, HashSet<(int X, int Z)> cells)
    {
        bool alongZ = cells.Min(c => c.X) == cells.Max(c => c.X);
        var row = cells.OrderBy(c => c).ToList();
        foreach (int side in new[] { -1, 1 })
        {
            var wet = new HashSet<(int X, int Z)>();
            for (int i = Starts(row.Count)[0]; i < row.Count; i += 3) wet.Add(alongZ ? (row[i].X + side, row[i].Z) : (row[i].X, row[i].Z + side));
            if (wet.All(c => plan.Get(c.X, y, c.Z)?.Role == BlockRole.Grass && plan.Get(c.X, y + 1, c.Z) is { Role: BlockRole.Decor, Variant: (byte)DecorKind.Flower })
                && row.All(c => wet.Any(w => Near(w, c))) && !wet.Any(w => sides.Any(d => plan.Get(w.X + d.X, y + 1, w.Z + d.Z)?.Role == BlockRole.FenceGate))) return wet;
        }
        return null;
    }

    /// <summary>The water cells of a plan that belong to a plot, and its soil cells.</summary>
    static (List<PlanBlock> Wet, List<PlanBlock> Soil) Cells(BuildPlan plan)
    {
        var soil = plan.Blocks.Where(c => c.Role == BlockRole.Farmland).ToList(); var at = soil.Select(c => (c.X, c.Y, c.Z)).ToHashSet();
        return (plan.Blocks.Where(c => c.Role == BlockRole.Water && Enumerable.Range(0, 9).Any(i => at.Contains((c.X + i % 3 - 1, c.Y, c.Z + i / 3 - 1)))).ToList(), soil);
    }

    /// <summary>Brings a plot that was laid out with one channel, or without water, in line with its plan. Crops stay standing except where water goes.
    /// Returns what was done, or null when there was nothing to do.</summary>
    public static string? Convert(PlacedBuilding b, BuildPlan plan, VillageSite site, ICoreServerAPI api, VillageSystem villages)
    {
        var (wet, soil) = Cells(plan);
        if (wet.Count == 0) return null;
        var world = api.World; var ba = world.BlockAccessor; BlockPalette? pal = null; int dug = 0, filled = 0, left = 0; string why = "";
        BlockPos At(PlanBlock c) => new(b.X + c.X, b.Y + c.Y, b.Z + c.Z, 0);
        foreach (var c in wet)
        {
            var pos = At(c); var up = pos.UpCopy(); var solid = ba.GetBlock(pos, BlockLayersAccess.Solid);
            bool filledUp = ba.GetBlock(pos, BlockLayersAccess.Fluid).Id != 0;
            if (filledUp && solid.Id == 0) continue;
            var above = ba.GetBlock(up, BlockLayersAccess.Solid);
            string? bad = Farms.Claimed(world, pos) ? "claimed" : !(solid.Id == 0 || solid.Code.Path.StartsWith("farmland") || NaturalBlocks.IsNatural(solid)) ? solid.Code.Path
                : !(above.Id == 0 || above is BlockCrop || Farms.Weed(above.Code.ToString()) || Farms.InTheWay(above)) ? above.Code.Path
                : Leaks(ba, pos) ? "open ground beside it" : null;
            if (bad == null && (pal ??= villages.PaletteFor(site)).Resolve(c, b.Style, null) is { Id: not 0 } water)
            {
                Farms.Dig(world, pos);
                if (ba.GetBlock(up, BlockLayersAccess.Solid).Id != 0) ba.SetBlock(0, up, BlockLayersAccess.Solid);
                if (solid.Id != 0) ba.SetBlock(0, pos, BlockLayersAccess.Solid);
                ba.SetBlock(water.Id, pos, BlockLayersAccess.Fluid); ba.TriggerNeighbourBlockUpdate(pos); dug++;
            }
            else { left++; why = $", first at {pos.X},{pos.Y},{pos.Z}: {bad ?? "no water block"}"; }
        }
        // The old channel is only closed once all the new water is there.
        if (left == 0)
            foreach (var c in soil)
            {
                var pos = At(c);
                if (ba.GetBlock(pos, BlockLayersAccess.Solid).Id != 0 || ba.GetBlock(pos, BlockLayersAccess.Fluid).Id == 0 || Farms.Claimed(world, pos)) continue;
                if ((pal ??= villages.PaletteFor(site)).Resolve(c, b.Style, null) is not { Id: not 0 } tilled) continue;
                ba.SetBlock(0, pos, BlockLayersAccess.Fluid); ba.SetBlock(tilled.Id, pos, BlockLayersAccess.Solid); ba.TriggerNeighbourBlockUpdate(pos); filled++;
                if (ba.GetBlockEntity(pos) is BlockEntityFarmland made)
                {
                    Farms.Look(made);
                    if (ba.GetBlock(pos.UpCopy()).Id == 0) Planting.Plant(world, made, pos.UpCopy(), plan.Get(c.X, c.Y + 1, c.Z)?.Variant ?? 0);
                }
            }
        if (dug + filled == 0) return null;
        return $"{dug} new water blocks, {filled} channel tiles turned into soil" + (left > 0 ? $", {left} left alone{why}" : "");
    }

    /// <summary>Whether water put here would run out to a side or below.</summary>
    static bool Leaks(IBlockAccessor ba, BlockPos pos)
    {
        foreach (var face in BlockFacing.ALLFACES)
        {
            if (face == BlockFacing.UP) continue;
            var next = pos.AddCopy(face); var block = ba.GetBlock(next, BlockLayersAccess.Solid);
            if (block.SideSolid[face.Opposite.Index] || block.Code?.Path.StartsWith("farmland") == true || ba.GetBlock(next, BlockLayersAccess.Fluid).Id != 0) continue;
            return true;
        }
        return false;
    }
}
