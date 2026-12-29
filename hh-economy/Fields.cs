using HarmonyLib;
using HearthAndHold.Building;
using HearthAndHold.Core.Building;
using HearthAndHold.Core.Util;
using HearthAndHold.Core.Villages;
using HearthAndHold.Villages;
using HearthAndHold.World;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace ProsperCraft.HHEconomy;

/// <summary>The size of an enlarged farm. It is stored in the farm's Style.Trade, which Hearth and Hold saves but does not use for farms.
/// Width runs along the gate side, Length away from it, both without the fence. Gate and Canal are columns, and canals repeat every eight.
/// Path is the width of the bare, level strip outside the fence.</summary>
public readonly record struct FieldSpec(int Width, int Length, int Gate, int Canal, int Path, int BaseCrops)
{
    const string Tag = "field:";
    public override string ToString() => $"{Tag}{Width},{Length},{Gate},{Canal},{Path},{BaseCrops}";
    public static FieldSpec? Read(string? trade)
    {
        if (trade == null || !trade.StartsWith(Tag, StringComparison.Ordinal)) return null;
        var n = trade[Tag.Length..].Split(',').Select(t => int.TryParse(t, out int v) ? v : -1).ToArray();
        if (n.Length != 6 || n.Where((v, i) => i != 4).Any(v => v < 1) || n[4] is < 0 or > 4 || n[0] > 60 || n[1] > 60 || n[2] > n[0] || n[3] > n[0]) return null;
        return new(n[0], n[1], n[2], n[3], n[4], n[5]);
    }
    public bool Wet(int column) => (column - Canal) % 8 == 0;
    public int Crops { get { var me = this; return Enumerable.Range(1, Width).Count(x => !me.Wet(x)) * Length; } }
}

public readonly record struct Area(int X1, int Z1, int X2, int Z2)
{
    public bool Has(int x, int z) => x >= X1 && x <= X2 && z >= Z1 && z <= Z2;
    public Area Grow(int n) => new(X1 - n, Z1 - n, X2 + n, Z2 + n);
}

/// <summary>Rebuilds village farms two to three times as large, with a level path round the fence that animals cannot jump from, where there is free land for it.</summary>
public static class Fields
{
    static readonly HashSet<(int, int)> tried = new();
    public static void Clear() => tried.Clear();

    public static void Install(Harmony h) =>
        h.Patch(AccessTools.Method(typeof(Generators), "MakeFarm"), prefix: new(typeof(Fields), nameof(Generate)));

    static bool Generate(ulong seed, StyleProfile st, ref BuildPlan __result)
    {
        if (CaveSpec.Read(st?.Trade) is { } cave) { __result = Caves.Make(seed, cave); return false; }
        if (FieldSpec.Read(st?.Trade) is not { } spec) return true;
        __result = Make(seed, spec);
        return false;
    }

    public static BuildPlan Make(ulong seed, FieldSpec s)
    {
        var rng = new SimRandom(seed);
        var plan = new BuildPlan { Kind = "farm" };
        var crop = new byte[s.Width + 2];
        for (int i = 0; i < crop.Length; i++) crop[i] = i % 2 == 0 ? (byte)rng.Next(1, 9) : crop[i - 1];
        for (int x = 0; x <= s.Width + 1; x++)
        for (int z = 0; z <= s.Length + 1; z++)
        {
            if (x == 0 || x == s.Width + 1 || z == 0 || z == s.Length + 1)
            {
                plan.Set(x, 0, z, BlockRole.Path);
                plan.Set(x, 1, z, BlockRole.Fence);
                plan.Set(x, 2, z, BlockRole.Air);
                continue;
            }
            bool wet = s.Wet(x);
            plan.Set(x, 0, z, wet ? BlockRole.Water : BlockRole.Farmland);
            plan.Set(x, 1, z, wet ? BlockRole.Air : BlockRole.Crop, Facing.North, wet ? (byte)0 : crop[x]);
            plan.Set(x, 2, z, BlockRole.Air);
        }
        for (int x = -s.Path; x <= s.Width + 1 + s.Path; x++)
        for (int z = -s.Path; z <= s.Length + 1 + s.Path; z++)
            if (x < 0 || x > s.Width + 1 || z < 0 || z > s.Length + 1) plan.Set(x, 0, z, BlockRole.Path);
        plan.Set(s.Gate, 1, s.Length + 1, BlockRole.FenceGate, Facing.South);
        // An arch: posts two high beside the gate and a rail on top of them, with room to walk under it.
        foreach (int side in new[] { -1, 1 }) plan.Set(s.Gate + side, 2, s.Length + 1, BlockRole.Fence);
        for (int x = s.Gate - 1; x <= s.Gate + 1; x++) plan.Set(x, 3, s.Length + 1, BlockRole.Fence);
        plan.Set(s.Gate, 0, s.Length + 2, BlockRole.Path);
        plan.Mark(MarkerKind.Door, s.Gate, 1, s.Length + 2);
        int spot = 0;
        for (int z = 1; z <= s.Length; z += 2)
        for (int x = 1; x <= s.Width; x++)
            if (!s.Wet(x) && (x > 1 && s.Wet(x - 1) || x < s.Width && s.Wet(x + 1))) plan.Mark(MarkerKind.Field, x, 1, z, spot++);
        plan.Look = $"farm:{s}:{string.Join("", crop)}";
        return plan;
    }

    /// <summary>What an existing farm looks like on the ground.</summary>
    public sealed class Shape
    {
        public Area Fence; public (int X, int Z) Gate; public (int X, int Z) Out;
        public readonly HashSet<(int, int)> Water = new();
        public int Crops, Width, Length;
        public static Shape? Of(PlacedBuilding b, BuildPlan plan)
        {
            var s = new Shape();
            var fence = plan.Blocks.Where(c => c.Y == 1 && c.Role is (BlockRole.Fence or BlockRole.FenceGate)).ToList();
            var gates = fence.Where(c => c.Role == BlockRole.FenceGate).ToList();
            if (gates.Count != 1) return null;
            s.Fence = new(b.X + fence.Min(c => c.X), b.Z + fence.Min(c => c.Z), b.X + fence.Max(c => c.X), b.Z + fence.Max(c => c.Z));
            s.Gate = (b.X + gates[0].X, b.Z + gates[0].Z);
            s.Out = s.Gate.X == s.Fence.X1 ? (-1, 0) : s.Gate.X == s.Fence.X2 ? (1, 0) : s.Gate.Z == s.Fence.Z1 ? (0, -1) : (0, 1);
            foreach (var c in plan.Blocks.Where(c => c.Role == BlockRole.Water)) s.Water.Add((b.X + c.X, b.Z + c.Z));
            s.Crops = plan.Blocks.Count(c => c.Role == BlockRole.Crop);
            int dx = s.Fence.X2 - s.Fence.X1 - 1, dz = s.Fence.Z2 - s.Fence.Z1 - 1;
            (s.Length, s.Width) = s.Out.X != 0 ? (dx, dz) : (dz, dx);
            return s;
        }
    }

    /// <summary>Larger outlines to try, best first: longer away from the gate, or eight wider with a channel of its own.</summary>
    public static IEnumerable<(Area Area, double Ratio)> Outlines(Shape s, double scale, int baseCrops)
    {
        var found = new List<(Area, double Ratio, double Score)>();
        foreach (int low in new[] { 0, 8 })
        foreach (int high in new[] { 0, 8 })
        for (int back = 0; back <= s.Length * 2 + 2; back++)
        {
            var f = s.Fence;
            Area a = s.Out switch
            {
                (1, 0) => new(f.X1 - back, f.Z1 - low, f.X2, f.Z2 + high),
                (-1, 0) => new(f.X1, f.Z1 - low, f.X2 + back, f.Z2 + high),
                (0, 1) => new(f.X1 - low, f.Z1 - back, f.X2 + high, f.Z2),
                _ => new(f.X1 - low, f.Z1, f.X2 + high, f.Z2 + back),
            };
            int channels = 1 + (low + high) / 8;
            double ratio = (double)(s.Width + low + high - channels) * (s.Length + back) / baseCrops;
            if (a == f || ratio > 3.001 || ratio < 1.25) continue;
            found.Add((a, ratio, Math.Abs(ratio - scale) + (low + high) / 8 * .15 + (ratio < 2 ? 1 : 0)));
        }
        return found.OrderBy(c => c.Score).Select(c => (c.Item1, c.Ratio));
    }

    /// <summary>The building that fills this outline with the gate exactly where it was. Without garden watering the water channel stays put as well.</summary>
    public static PlacedBuilding? Lay(PlacedBuilding old, Shape s, Area a, int path, int baseCrops)
    {
        var (length, width) = s.Out.X != 0 ? (a.X2 - a.X1 - 1, a.Z2 - a.Z1 - 1) : (a.Z2 - a.Z1 - 1, a.X2 - a.X1 - 1);
        for (int gate = 1; gate <= width; gate++)
        foreach (int side in new[] { -1, 1 })
        {
            int canal = gate + side;
            if (canal < 1 || canal > width) continue;
            var b = old.PlanCopy();
            b.StyleV2 ??= old.Style.Clone();
            b.StyleV2.Trade = new FieldSpec(width, length, gate, canal, path, baseCrops).ToString();
            b.GenVersion = 3;
            var plan = b.Plan();
            var fence = plan.Blocks.Where(c => c.Role == BlockRole.Fence).ToList();
            b.X = a.X1 - fence.Min(c => c.X); b.Z = a.Z1 - fence.Min(c => c.Z);
            if (Shape.Of(b, plan) is { } n && n.Fence == a && n.Gate == s.Gate && (Economy.Rules.GardenWater || s.Water.IsSubsetOf(n.Water))) return b;
        }
        return null;
    }

    /// <summary>Enlarges at most one farm. Returns its number, or null when there was nothing to do.</summary>
    public static int? Improve(VillageSite site, ICoreServerAPI api, VillageSystem villages)
    {
        var rules = Economy.Rules;
        int path = rules.FarmPathWidth;
        if (rules.FarmScale < 1.25 && path == 0) return null;
        foreach (var farm in site.Buildings.Where(b => b.Done && b.Kind == "farm").ToList())
        {
            if (tried.Contains((site.SettlementId, farm.Id)) || CaveSpec.Read(farm.StyleV2?.Trade) != null) continue;
            var now = FieldSpec.Read(farm.StyleV2?.Trade);
            if (now is { } n && n.Crops >= n.BaseCrops * Math.Min(2, rules.FarmScale) && n.Path >= path) continue;
            if (Try(site, farm, now, path, api, villages) is not { } answer) continue; // someone is in the way, look again later
            tried.Add((site.SettlementId, farm.Id));
            api.Logger.Notification("[HHEconomy] Village {0}, farm #{1}: {2}", site.SettlementId, farm.Id, answer);
            return farm.Id;
        }
        if (rules.FarmScale < 1.25) return null;
        foreach (var hold in site.Buildings.Where(b => b.Done && b.Kind == "hold").ToList())
        {
            if (tried.Contains((site.SettlementId, hold.Id)) || site.Buildings.Any(b => CaveSpec.Read(b.StyleV2?.Trade)?.Hold == hold.Id)) continue;
            if (Caves.Try(site, hold, api, villages) is not { } answer) continue;
            tried.Add((site.SettlementId, hold.Id));
            api.Logger.Notification("[HHEconomy] Village {0}, hold #{1}: {2}", site.SettlementId, hold.Id, answer);
            return hold.Id;
        }
        return null;
    }

    static string? Try(VillageSite site, PlacedBuilding farm, FieldSpec? now, int path, ICoreServerAPI api, VillageSystem villages)
    {
        var placer = villages.Placer; var rules = Economy.Rules;
        var plan = placer.PlanOf(farm).plan;
        if (Shape.Of(farm, plan) is not { } shape) return "left alone, no single gate";
        if (villages.Owned?.Invoke(site.SettlementId, farm.Id) == true) return "left alone, a player owns it";
        var ba = api.World.BlockAccessor;
        var reach = shape.Fence.Grow(shape.Length * 2 + 12);
        if (!placer.AreaLoaded(new Cuboidi(reach.X1, farm.Y - 8, reach.Z1, reach.X2, farm.Y + 8, reach.Z2))) return null;
        if (Built(farm, plan, ba) < .8) return "left alone, players have changed it";

        var pal = villages.PaletteFor(site);
        var own = placer.StillOwned(farm, pal).cells;
        var props = site.Buildings.Where(o => o.Kind == "furnish" && o.Of?.Id == farm.Id).ToList();
        foreach (var p in props) own.UnionWith(placer.StillOwned(p, pal).cells);
        int baseCrops = now?.BaseCrops ?? shape.Crops;
        var ground = new Ground(site, farm, shape.Fence, own, api, villages);

        PlacedBuilding? next = null; double got = 0;
        foreach (var (area, ratio) in rules.FarmScale < 1.25 ? [] : Outlines(shape, rules.FarmScale, baseCrops))
            if (ratio * baseCrops > shape.Crops && ground.Free(area, path) && Lay(farm, shape, area, path, baseCrops) is { } laid) { next = laid; got = ratio; break; }
        if (next == null)
        {
            string why = ground.Problem;
            if (now is { } s && s.Path >= path || path == 0) return $"no room to grow ({why})";
            if (!ground.Free(shape.Fence, path)) return $"no room to grow ({why}), nor for the path ({ground.Problem})";
            ground.Problem = why;
            next = Lay(farm, shape, shape.Fence, path, baseCrops); got = (double)shape.Crops / baseCrops;
            if (next == null) return "left alone, unusual shape";
        }
        next.Residents = farm.Residents.ToList();
        next.Weathering = farm.Weathering;
        next.Progress = 1;
        var bigger = placer.PlanOf(next).plan;
        var outline = Shape.Of(next, bigger)!.Fence;
        if (!placer.AreaLoaded(StructurePlacer.Bounds(next, bigger))) return null;
        var room = outline.Grow(path + 2);
        if (api.World.AllOnlinePlayers.Any(p => p.Entity != null && room.Has((int)p.Entity.Pos.X, (int)p.Entity.Pos.Z))) return null;
        var middle = new Vec3d((outline.X1 + outline.X2 + 1) / 2d, farm.Y + 1, (outline.Z1 + outline.Z2 + 1) / 2d);
        var inner = outline.Grow(-2); var outer = outline.Grow(1);
        if (api.World.GetEntitiesAround(middle, 48, 6, e => e is EntityAgent && e.Alive && outer.Has((int)e.Pos.X, (int)e.Pos.Z) && !inner.Has((int)e.Pos.X, (int)e.Pos.Z)).Length > 0) return null;

        // Fence raised on top of the old one is not in any plan, and water does not wash away the path under the old fence.
        var spot = new BlockPos(0);
        foreach (var c in plan.Blocks.Where(c => c.Y == 1 && c.Role == BlockRole.Fence))
            for (int up = 2; up <= 3; up++)
            {
                spot.Set(farm.X + c.X, farm.Y + up, farm.Z + c.Z);
                if (ba.GetBlock(spot) is BlockFence) own.Add((spot.X, spot.Y, spot.Z)); else break;
            }
        foreach (var c in bigger.Blocks.Where(c => c.Role == BlockRole.Water))
        {
            spot.Set(next.X + c.X, next.Y + c.Y, next.Z + c.Z);
            if (own.Contains((spot.X, spot.Y, spot.Z)) && ba.GetBlock(spot, BlockLayersAccess.Solid).Id != 0) ba.SetBlock(0, spot, BlockLayersAccess.Solid);
        }
        // The other way round, the old channel becomes soil.
        foreach (var c in bigger.Blocks.Where(c => c.Role == BlockRole.Farmland))
        {
            spot.Set(next.X + c.X, next.Y + c.Y, next.Z + c.Z);
            if (shape.Water.Contains((spot.X, spot.Z)) && ba.GetBlock(spot, BlockLayersAccess.Fluid).Id != 0) ba.SetBlock(0, spot, BlockLayersAccess.Fluid);
        }
        placer.Clear(own, farm.Y);
        placer.Owned.Clear(); placer.Owned.UnionWith(own);
        try { placer.Step(next, pal, 0, 1, villages.CropStage()); }
        finally { placer.Owned.Clear(); }
        // In winter Hearth and Hold has no crop to place and leaves whatever was there, even solid ground.
        foreach (var c in bigger.Blocks.Where(c => c.Role is BlockRole.Farmland or BlockRole.Water))
            Farms.Dig(api.World, new BlockPos(next.X + c.X, next.Y + c.Y, next.Z + c.Z, 0));
        lock (villages.Layer.Lock)
        {
            foreach (var p in props) site.Buildings.Remove(p);
            int at = site.Buildings.IndexOf(farm);
            if (at >= 0) site.Buildings[at] = next;
        }
        int crops = bigger.Blocks.Count(c => c.Role == BlockRole.Crop);
        return $"rebuilt from {shape.Crops} to {crops} crop tiles ({got:0.0} times the original) at {outline.X1},{outline.Z1} to {outline.X2},{outline.Z2}, path {path} wide, {next.Skipped} blocks left alone"
            + (got < 1.25 ? $". No room to grow: {ground.Problem}" : "");
    }

    static double Built(PlacedBuilding b, BuildPlan plan, IBlockAccessor ba)
    {
        int all = 0, ok = 0; var pos = new BlockPos(0);
        foreach (var c in plan.Blocks.Where(c => c.Role is BlockRole.Fence or BlockRole.FenceGate or BlockRole.Farmland))
        {
            pos.Set(b.X + c.X, b.Y + c.Y, b.Z + c.Z); all++;
            if (ba.GetBlock(pos).Code?.Path.Contains(c.Role == BlockRole.Farmland ? "farmland" : "fence") == true) ok++;
        }
        return all == 0 ? 0 : (double)ok / all;
    }

    /// <summary>Decides whether land around a farm is free: natural, unclaimed, dry, nearly level, and clear of the village's own houses and roads.</summary>
    sealed class Ground
    {
        readonly IBlockAccessor ba; readonly ICoreServerAPI api; readonly int y; readonly Area old; readonly HashSet<(int, int, int)> own;
        readonly List<Area> houses = new(); readonly HashSet<(int, int)> roads = new();
        readonly Dictionary<(int, int), (string? Bad, int Height)> seen = new();
        public string Problem = "nothing suitable";
        public Ground(VillageSite site, PlacedBuilding farm, Area old, HashSet<(int, int, int)> own, ICoreServerAPI api, VillageSystem villages)
        {
            this.api = api; this.old = old; this.own = own; ba = api.World.BlockAccessor; y = farm.Y;
            foreach (var b in site.Buildings.Where(b => b != farm && b.Kind != "furnish"))
            {
                if (b.Kind == "paths")
                {
                    for (int i = 0; b.Cells != null && i + 2 < b.Cells.Count; i += 3) roads.Add((b.Cells[i], b.Cells[i + 2]));
                    continue;
                }
                var c = StructurePlacer.Bounds(b, villages.Placer.PlanOf(b).plan);
                houses.Add(new(c.X1, c.Z1, c.X2, c.Z2));
            }
        }

        /// <summary>The fenced area with its path must be free. The land just beyond may be no more than a step higher, or animals could jump in from it.</summary>
        public bool Free(Area fence, int path)
        {
            var a = fence.Grow(path); var ring = a.Grow(3); var next = a.Grow(1);
            for (int x = ring.X1; x <= ring.X2; x++)
            for (int z = ring.Z1; z <= ring.Z2; z++)
            {
                if (old.Has(x, z)) continue;
                bool inside = a.Has(x, z), edge = !inside && next.Has(x, z);
                string? bad = null;
                if (roads.Contains((x, z))) bad = fence.Has(x, z) ? "a road" : null;
                else if ((inside || edge) && houses.Any(h => h.Has(x, z))) bad = "another building";
                else if (inside || !houses.Any(h => h.Grow(3).Has(x, z)))
                {
                    var (what, height) = Column(x, z);
                    if (what != null && (inside || what != "water")) bad = what;
                    else if (inside && height is < -4 or > 3) bad = "steep ground";
                    else if (edge && what == null && height > 1) bad = "steep ground";
                }
                if (bad == null) continue;
                Problem = $"{bad} at {x},{z}";
                return false;
            }
            return true;
        }

        (string? Bad, int Height) Column(int x, int z)
        {
            if (seen.TryGetValue((x, z), out var known)) return known;
            var pos = new BlockPos(x, 0, z, 0);
            int top = ba.GetRainMapHeightAt(pos);
            (string?, int) answer = ("no ground", 0);
            for (int at = top; at > 1 && at > top - 40; at--)
            {
                pos.Y = at;
                if (ba.GetBlock(pos, BlockLayersAccess.Fluid) is { Id: not 0 } fluid && fluid.IsLiquid()) { answer = ("water", 0); break; }
                var block = ba.GetBlock(pos, BlockLayersAccess.Solid);
                if (block.Id == 0 || own.Contains((x, at, z))) continue;
                if (!NaturalBlocks.IsNatural(block)) { answer = ("something built", 0); break; }
                if (NaturalBlocks.IsGround(block)) { answer = (Farms.Claimed(api.World, pos) ? "a land claim" : null, at - y); break; }
            }
            return seen[(x, z)] = answer;
        }
    }
}
