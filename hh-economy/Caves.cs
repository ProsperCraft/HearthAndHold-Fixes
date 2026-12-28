using HearthAndHold.Building;
using HearthAndHold.Core.Building;
using HearthAndHold.Core.Util;
using HearthAndHold.Core.Villages;
using HearthAndHold.Villages;
using HearthAndHold.World;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace ProsperCraft.HHEconomy;

/// <summary>A second farm room for a hold in the mountains, dug next to the one it was built with. Like the size of an enlarged farm it is stored in Style.Trade.
/// Rows is the length of the beds, AlongZ the way they run, Side the wall with the opening (0 west, 1 east, 2 north, 3 south), At its middle and Half its half width.</summary>
public readonly record struct CaveSpec(int Rows, bool AlongZ, int Side, int At, int Half, int Hold)
{
    const string Tag = "cave:";
    public const int Across = 9, Height = 4;
    public override string ToString() => $"{Tag}{Rows},{(AlongZ ? 1 : 0)},{Side},{At},{Half},{Hold}";
    public static CaveSpec? Read(string? trade)
    {
        if (trade == null || !trade.StartsWith(Tag, StringComparison.Ordinal)) return null;
        var n = trade[Tag.Length..].Split(',').Select(t => int.TryParse(t, out int v) ? v : -1).ToArray();
        if (n.Length != 6 || n.Any(v => v < 0) || n[0] is < 2 or > 30 || n[1] > 1 || n[2] > 3 || n[4] > 1) return null;
        return new(n[0], n[1] == 1, n[2], n[3], n[4], n[5]);
    }
    /// <summary>The room inside, with the walkway round the beds and without the walls.</summary>
    public int SizeX => AlongZ ? Across : Rows + 2;
    public int SizeZ => AlongZ ? Rows + 2 : Across;
    public int Crops => Rows * (Across - 3);
    /// <summary>The columns of the opening, counted from the corner of the walls.</summary>
    public IEnumerable<(int X, int Z)> Opening()
    {
        for (int i = At - Half; i <= At + Half; i++)
            yield return Side switch { 0 => (0, i), 1 => (SizeX + 1, i), 2 => (i, 0), _ => (i, SizeZ + 1) };
    }
}

/// <summary>Holds grow food in one small room underground. This digs them another, through natural rock only.</summary>
public static class Caves
{
    const int Top = CaveSpec.Height + 1;

    public static BuildPlan Make(ulong seed, CaveSpec s)
    {
        var rng = new SimRandom(seed);
        var plan = new BuildPlan { Kind = "farm", Levelled = false, Underground = true };
        var crop = new byte[CaveSpec.Across + 2];
        for (int i = 0; i < crop.Length; i++) crop[i] = i % 2 == 0 ? (byte)rng.Next(1, 9) : crop[i - 1];
        int middle = (CaveSpec.Across + 1) / 2, spot = 0;
        for (int x = 0; x <= s.SizeX + 1; x++)
        for (int z = 0; z <= s.SizeZ + 1; z++)
        {
            bool wall = x == 0 || z == 0 || x > s.SizeX || z > s.SizeZ;
            if (wall) { for (int y = 0; y <= Top; y++) plan.Set(x, y, z, BlockRole.Wall); continue; }
            var (a, row) = s.AlongZ ? (x, z) : (z, x); // across the beds, along the beds
            bool bed = a > 1 && a < CaveSpec.Across && row > 1 && row <= s.Rows + 1, wet = bed && a == middle;
            plan.Set(x, 0, z, wet ? BlockRole.Water : bed ? BlockRole.Farmland : BlockRole.DungeonFloor);
            if (wet) plan.Set(x, -1, z, BlockRole.Wall);
            for (int y = 1; y < Top; y++) plan.Set(x, y, z, BlockRole.Air);
            if (bed && !wet) plan.Set(x, 1, z, BlockRole.Crop, Facing.North, crop[a]);
            plan.Set(x, Top, z, BlockRole.Wall);
            if (a % 2 == 0 && row % 2 == 0) plan.Set(x, CaveSpec.Height, z, BlockRole.Light, Facing.North, 1);
            if (bed && row % 2 == 0 && Math.Abs(a - middle) == 1) plan.Mark(MarkerKind.Field, x, 1, z, spot++);
        }
        foreach (var (x, z) in s.Opening())
        {
            plan.Set(x, 0, z, BlockRole.DungeonFloor);
            for (int y = 1; y <= 3; y++) plan.Set(x, y, z, BlockRole.Air);
        }
        var (dx, dz) = s.Side switch { 0 => (1, s.At), 1 => (s.SizeX, s.At), 2 => (s.At, 1), _ => (s.At, s.SizeZ) };
        plan.Mark(MarkerKind.Door, dx, 1, dz);
        plan.Look = $"farm:{s}:{string.Join("", crop)}";
        return plan;
    }

    /// <summary>The farm room a hold was built with: its beds, the height of its soil, and the wall people come in by.</summary>
    public static (Area Beds, int Y, int Crops, int Entrance)? Room(PlacedBuilding hold, BuildPlan plan)
    {
        var beds = plan.Blocks.Where(c => c.Role is BlockRole.Farmland or BlockRole.Water).ToList();
        var marks = plan.MarkersOf(MarkerKind.Field).ToList();
        if (beds.Count == 0 || marks.Count == 0 || beds.Any(c => c.Y != beds[0].Y)) return null;
        var a = new Area(hold.X + beds.Min(c => c.X), hold.Z + beds.Min(c => c.Z), hold.X + beds.Max(c => c.X), hold.Z + beds.Max(c => c.Z));
        double mx = hold.X + marks.Average(m => m.X), mz = hold.Z + marks.Average(m => m.Z);
        int entrance = mx < a.X1 ? 0 : mx > a.X2 ? 1 : mz < a.Z1 ? 2 : 3;
        return (a, hold.Y + beds[0].Y, plan.Count(BlockRole.Crop), entrance);
    }

    /// <summary>Every room that could be built against the old one, best first: the right size, then a wide opening, then in line with the old room.</summary>
    public static IEnumerable<(CaveSpec Spec, int X, int Z)> Choices(Area beds, int crops, int entrance, double scale, int hold)
    {
        var room = beds.Grow(1); var found = new List<(CaveSpec, int, int, double Score)>();
        for (int rows = 4; rows <= 16; rows++)
        {
            double ratio = (crops + rows * 6d) / crops;
            if (ratio > 3.001 || ratio < 1.25) continue;
            for (int wall = 0; wall < 4; wall++) // the wall of the old room to go through
            foreach (bool alongZ in new[] { true, false })
            foreach (int half in new[] { 1, 0 })
            {
                if (wall == entrance) continue;
                var s = new CaveSpec(rows, alongZ, wall ^ 1, 0, half, hold);
                bool east = wall < 2;
                var (from, to, size) = east ? (room.Z1, room.Z2, s.SizeZ) : (room.X1, room.X2, s.SizeX);
                for (int corner = from - size; corner <= to; corner++)
                    for (int door = Math.Max(from, corner + 1) + half; door <= Math.Min(to, corner + size) - half; door++)
                    {
                        int x = wall switch { 0 => room.X1 - 2 - s.SizeX, 1 => room.X2 + 1, _ => corner }, z = wall switch { 2 => room.Z1 - 2 - s.SizeZ, 3 => room.Z2 + 1, _ => corner };
                        double off = Math.Abs(corner + (size + 1) / 2d - (from + to) / 2d) * .02 + Math.Abs(door - (from + to) / 2d) * .01;
                        found.Add((s with { At = door - corner }, x, z, Math.Abs(ratio - scale) + (half == 0 ? .5 : 0) + off));
                    }
            }
        }
        return found.OrderBy(f => f.Score).Select(f => (f.Item1, f.Item2, f.Item3));
    }

    /// <summary>What to do for a hold. Null when it has to wait, because someone is there or part of the land is not loaded.</summary>
    public static string? Try(VillageSite site, PlacedBuilding hold, ICoreServerAPI api, VillageSystem villages)
    {
        var placer = villages.Placer; var plan = placer.PlanOf(hold).plan; var ba = api.World.BlockAccessor;
        if (Room(hold, plan) is not { } old) return "left alone, no farm room";
        if (villages.Owned?.Invoke(site.SettlementId, hold.Id) == true) return "left alone, a player owns it";
        int y = old.Y; var reach = old.Beds.Grow(24);
        if (!placer.AreaLoaded(new Cuboidi(reach.X1, y - 3, reach.Z1, reach.X2, y + Top + 3, reach.Z2))) return null;
        int soil = plan.Blocks.Where(c => c.Role == BlockRole.Farmland).Count(c => ba.GetBlock(new BlockPos(hold.X + c.X, hold.Y + c.Y, hold.Z + c.Z, 0)).Code?.Path.StartsWith("farmland") == true);
        if (soil < old.Crops * .8) return "left alone, players have changed it";

        var pal = villages.PaletteFor(site);
        var own = placer.StillOwned(hold, pal).cells;
        var seen = new Dictionary<(int, int, int), bool>(); string problem = "nothing suitable";
        bool Rock(int x, int at, int z)
        {
            if (seen.TryGetValue((x, at, z), out bool known)) return known;
            var pos = new BlockPos(x, at, z, 0); var block = ba.GetBlock(pos, BlockLayersAccess.Solid);
            bool ok = NaturalBlocks.IsNatural(block) && NaturalBlocks.IsGround(block) && ba.GetBlock(pos, BlockLayersAccess.Fluid).Id == 0 && !Farms.Claimed(api.World, pos);
            return seen[(x, at, z)] = ok;
        }
        bool Walk(int x, int z)
        {
            for (int up = 1; up <= 2; up++)
            {
                var pos = new BlockPos(x, y + up, z, 0); var boxes = ba.GetBlock(pos, BlockLayersAccess.Solid).GetCollisionBoxes(ba, pos);
                if (boxes is { Length: > 0 }) return false;
            }
            return true;
        }
        bool Fits(CaveSpec s, int x0, int z0)
        {
            int x1 = x0 + s.SizeX + 1, z1 = z0 + s.SizeZ + 1;
            var (inX, inZ) = s.Side switch { 0 => (-1, 0), 1 => (1, 0), 2 => (0, -1), _ => (0, 1) };
            foreach (var (x, z) in s.Opening())
            {
                if (!Walk(x0 + x + inX, z0 + z + inZ)) { problem = $"something stands at {x0 + x + inX},{z0 + z + inZ}"; return false; }
                for (int at = y; at <= y + 3; at++)
                    if (!own.Contains((x0 + x, at, z0 + z)) && !Rock(x0 + x, at, z0 + z)) { problem = $"no plain wall at {x0 + x},{z0 + z}"; return false; }
            }
            // One block of rock has to stay all round, so it never breaks into a cave, another room or the open air.
            for (int x = x0 - 1; x <= x1 + 1; x++)
            for (int z = z0 - 1; z <= z1 + 1; z++)
            {
                bool shared = s.Side switch { 0 => x <= x0, 1 => x >= x1, 2 => z <= z0, _ => z >= z1 }, beyond = shared && s.Side switch { 0 => x < x0, 1 => x > x1, 2 => z < z0, _ => z > z1 };
                if (beyond) continue;
                for (int at = y - 2; at <= y + Top + 1; at++)
                    if (!Rock(x, at, z) && !(shared && own.Contains((x, at, z)))) { problem = $"no solid rock at {x},{at},{z}"; return false; }
                if (ba.GetRainMapHeightAt(x, z) < y + Top + 3) { problem = $"too close to the surface at {x},{z}"; return false; }
            }
            return true;
        }

        foreach (var (spec, x0, z0) in Choices(old.Beds, old.Crops, old.Entrance, Economy.Rules.FarmScale, hold.Id))
        {
            if (!Fits(spec, x0, z0)) continue;
            var box = new Area(x0, z0, x0 + spec.SizeX + 1, z0 + spec.SizeZ + 1).Grow(3);
            if (api.World.AllOnlinePlayers.Any(p => p.Entity != null && Math.Abs(p.Entity.Pos.Y - y) < 8 && box.Has((int)p.Entity.Pos.X, (int)p.Entity.Pos.Z))) return null;
            var next = hold.PlanCopy();
            next.Kind = "farm"; next.X = x0; next.Y = y; next.Z = z0; next.Facing = Facing.South; next.GenVersion = 3; next.Decay = 0; next.Households = null; next.Marks = null;
            next.Seed = hold.Seed ^ 0x9E3779B97F4A7C15UL;
            next.StyleV2 = hold.Style.Clone(); next.StyleV2.Trade = spec.ToString();
            next.Progress = 1; next.Weathering = hold.Weathering;
            var room = next.Plan();
            if (!placer.AreaLoaded(StructurePlacer.Bounds(next, room))) return null;
            placer.Owned.Clear();
            foreach (var (x, z) in spec.Opening()) for (int up = 0; up <= 3; up++) placer.Owned.Add((x0 + x, y + up, z0 + z));
            lock (villages.Layer.Lock) next.Id = site.NextBuildingId++;
            try { placer.Step(next, pal, 0, 1, villages.CropStage()); }
            finally { placer.Owned.Clear(); }
            // Hearth and Hold has no crop to place in winter and would leave the rock.
            foreach (var c in room.Blocks.Where(c => c.Role == BlockRole.Crop))
            {
                var pos = new BlockPos(x0 + c.X, y + c.Y, z0 + c.Z, 0);
                if (NaturalBlocks.IsGround(ba.GetBlock(pos, BlockLayersAccess.Solid))) ba.SetBlock(0, pos, BlockLayersAccess.Solid);
            }
            lock (villages.Layer.Lock) site.Buildings.Add(next);
            return $"dug a second farm room, {old.Crops} and {spec.Crops} crop tiles ({(double)(old.Crops + spec.Crops) / old.Crops:0.0} times the original) at {x0},{y},{z0} to {x0 + spec.SizeX + 1},{z0 + spec.SizeZ + 1}, {next.Skipped} blocks left alone";
        }
        return $"no room to dig ({problem})";
    }
}
