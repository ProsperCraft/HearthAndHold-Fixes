using HarmonyLib;
using HearthAndHold.Building;
using HearthAndHold.Core.Building;
using HearthAndHold.Core.Settlements;
using HearthAndHold.Core.Villages;
using HearthAndHold.Settlements;
using HearthAndHold.Villages;
using HearthAndHold.World;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace ProsperCraft.HHEconomy;

/// <summary>Which crops will live through the coming weeks, going by the real temperatures of the place and not by the season.</summary>
public static class Planting
{
    static readonly string[] Names = { "spelt", "rye", "flax", "carrot", "turnip", "onion", "cabbage", "parsnip" }; // the order Hearth and Hold numbers them in
    static readonly Dictionary<(int, int), (int Day, double Low, double High)> outlook = new();
    public static void Clear() => outlook.Clear();

    public static bool Lives(double low, double high, double coldLimit, double heatLimit) => low > coldLimit + 1 && high < heatLimit - 1 && high > 3;

    static (double Low, double High) Outlook(IWorldAccessor world, BlockPos pos)
    {
        var key = (pos.X >> 5, pos.Z >> 5); double today = world.Calendar.TotalDays;
        if (outlook.TryGetValue(key, out var known) && known.Day == (int)today) return (known.Low, known.High);
        double low = 99, high = -99;
        for (int d = 0; d < Math.Max(12, world.Calendar.DaysPerMonth * 3 / 2); d++)
            foreach (double hour in new[] { 4, 15 })
            {
                var c = world.BlockAccessor.GetClimateAt(pos, EnumGetClimateMode.ForSuppliedDate_TemperatureOnly, Math.Floor(today) + d + hour / world.Calendar.HoursPerDay);
                if (c == null) continue;
                low = Math.Min(low, c.Temperature); high = Math.Max(high, c.Temperature);
            }
        outlook[key] = ((int)today, low, high);
        return (low, high);
    }

    /// <summary>A seedling for this spot: the planned crop if it will live, else the first other one that will.</summary>
    public static Block? Choose(IWorldAccessor world, BlockPos pos, int variant)
    {
        var (low, high) = Outlook(world, pos);
        int first = variant > 0 ? (variant - 1) % Names.Length : Math.Abs(pos.X / 3 * 31 + pos.Z) % Names.Length;
        for (int i = 0; i < Names.Length; i++)
        {
            var block = world.GetBlock(new AssetLocation("game", $"crop-{Names[(first + i) % Names.Length]}-1"));
            if (block?.CropProps != null && Lives(low, high, block.CropProps.ColdDamageBelow, block.CropProps.HeatDamageAbove)) return block;
        }
        return null;
    }

    public static bool Plant(IWorldAccessor world, BlockEntityFarmland soil, BlockPos pos, int variant) =>
        soil.CanPlant() && Choose(world, pos, variant) is { } seedling && soil.TryPlant(seedling, null, null, null);
}

/// <summary>Farmers walk the rows all through their working day, in every season, and put right what is wrong with the crops.</summary>
public static class Rounds
{
    sealed class Stop { public Vec3d Stand = null!; public PlacedBuilding Farm = null!; public readonly List<PlanBlock> Cells = new(); }
    sealed class Round
    {
        public string Farms = ""; public List<Stop> Stops = new(); public int At, Seen, Lap, Told = -1; public long Started, Arrived; public bool Busy; public RoutineTarget? Target;
        public int Weeds, Planted, Harvested, Repaired, Dug;
    }
    static readonly Dictionary<long, Round> rounds = new();
    static bool failed, smartDoors;
    public static void Clear() { rounds.Clear(); Planting.Clear(); failed = false; }

    public static void Install(Harmony h)
    {
        h.Patch(AccessTools.Method(typeof(LiveVillagerSystem), "TargetFor"), postfix: new(typeof(Rounds), nameof(Send)));
        h.Patch(AccessTools.Method(typeof(StructurePlacer), "DoorPositions"), postfix: new(typeof(Rounds), nameof(Doors)));
    }
    public static void Start(ICoreServerAPI api) => smartDoors = api.ModLoader.IsModEnabled("waywright");

    /// <summary>Hearth and Hold opens every gate of a farm whenever someone sets off inside it. Waywright opens just the one a villager walks through and shuts it behind them.</summary>
    static void Doors(StructurePlacer __instance, PlacedBuilding b, List<BlockPos> __result)
    {
        if (!smartDoors || !Farms.Tended(b.Kind)) return;
        var plan = __instance.PlanOf(b).plan;
        __result.RemoveAll(p => plan.Get(p.X - b.X, p.Y - b.Y, p.Z - b.Z)?.Role == BlockRole.FenceGate);
    }

    static void Send(HHVillager entity, ref RoutineTarget? __result, ICoreServerAPI ____api, VillageSystem ____villages, SettlementSystem ____settlements)
    {
        if (__result == null || failed || !Economy.Rules.FarmerRounds || __result.Activity is not (Activity.Work or Activity.Chores)) return;
        if (entity.Raider || entity.Bandit || entity.Defender || entity.WatchedAttributes.GetInt("hhCaravan") > 0 || entity.WatchedAttributes.GetInt("hhRoad") > 0) return;
        try
        {
            if (Next(entity, ____api, ____villages, ____settlements) is { } target) __result = target;
        }
        catch (Exception ex)
        {
            failed = true;
            ____api.Logger.Warning("[HHEconomy] Farmers' rounds stopped after an error {0}", ex);
        }
    }

    static RoutineTarget? Next(HHVillager entity, ICoreServerAPI api, VillageSystem villages, SettlementSystem settlements)
    {
        List<int> farmers; string name;
        lock (settlements.Lock)
        {
            var model = settlements.Model; var who = model?.GetVillager(entity.VillagerId); var town = model?.GetSettlement(entity.SettlementId);
            if (who is not { Alive: true, Job: Job.Farmer } || town == null || town.IsDead || town.PlayerTown) return null;
            farmers = model!.ResidentsOf(town).Where(v => v.Job == Job.Farmer).Select(v => v.Id).OrderBy(v => v).ToList();
            name = town.Name;
        }
        if (villages.SiteOf(entity.SettlementId) is not { } site) return null;
        var farms = site.Buildings.Where(b => b.Done && (b.Kind is "farm" or "hold")).ToList();
        if (farms.Count == 0) return null;
        string shape = string.Join(";", farms.Select(f => $"{f.Id}:{f.X},{f.Z}:{f.StyleV2?.Trade}"));
        long now = api.World.ElapsedMilliseconds;
        if (!rounds.TryGetValue(entity.EntityId, out var r) || r.Farms != shape)
        {
            if (rounds.Count > 300) rounds.Clear();
            rounds[entity.EntityId] = r = new Round { Farms = shape, Started = now, Stops = farms.SelectMany(f => Stops(f, villages.Placer.PlanOf(f).plan)).ToList() };
            if (r.Stops.Count == 0) return null;
            r.At = Math.Max(0, farmers.IndexOf(entity.VillagerId)) * r.Stops.Count / Math.Max(1, farmers.Count);
        }
        if (r.Stops.Count == 0) return null;
        var stop = r.Stops[r.At]; var pos = entity.Pos.XYZ;
        bool here = pos.HorizontalSquareDistanceTo(stop.Stand) < 2.6 && Math.Abs(pos.Y - stop.Stand.Y) < 1.6;
        if (here && r.Arrived == 0) r.Arrived = now;
        bool finished = r.Arrived > 0 && now - r.Arrived > (r.Busy ? 6500 : 3500);
        if (finished) Tend(stop, r, api, villages, settlements, site);
        // Someone may be talking to them, or the way may be shut. Do not get hung up on one spot.
        if (finished || r.Arrived == 0 && now - r.Started > 60000)
        {
            // Two farmers never tend the same spot at once.
            int tries = r.Stops.Count;
            do { r.At = (r.At + 1) % r.Stops.Count; r.Seen++; }
            while (--tries > 0 && rounds.Values.Any(o => o != r && o.Stops.Count > 0 && now - o.Started < 70000 && o.Stops[o.At].Stand.SquareDistanceTo(r.Stops[r.At].Stand) < 1.5));
            r.Lap++; r.Arrived = 0; r.Started = now; r.Target = null; stop = r.Stops[r.At];
            if (r.Seen >= r.Stops.Count) Report(r, name, entity.GetName(), api);
        }
        if (r.Target == null)
        {
            r.Busy = Work(stop, api, villages, site, null) > 0;
            r.Target = new RoutineTarget { Pos = stop.Stand, Activity = Activity.Work, Anim = r.Busy ? "hoe-till" : null, Version = (entity.EntityId * 1000003L + r.Lap + 1) & 0x7FFFFFFFFFFFL };
        }
        return r.Target;
    }

    static void Report(Round r, string town, string who, ICoreServerAPI api)
    {
        int day = (int)api.World.Calendar.TotalDays; r.Seen = 0;
        if (r.Told == day) return;
        r.Told = day;
        api.Logger.Notification("[HHEconomy] {0}: {1} has checked every field. Weeded {2}, planted {3}, harvested {4}, repaired {5}, dug out {6}", town, who, r.Weeds, r.Planted, r.Harvested, r.Repaired, r.Dug);
        r.Weeds = r.Planted = r.Harvested = r.Repaired = r.Dug = 0;
    }

    /// <summary>The places to stand, up one row and down the next, each with the tiles nearest to it.</summary>
    static List<Stop> Stops(PlacedBuilding farm, BuildPlan plan)
    {
        var marks = plan.MarkersOf(MarkerKind.Field).ToList();
        // A hold only marks places along one wall. Walk the rows beside the water there too.
        if (farm.Kind == "hold")
            marks = plan.Blocks.Where(c => c.Role == BlockRole.Farmland && (c.X + c.Z) % 2 == 0 && new[] { (1, 0), (-1, 0), (0, 1), (0, -1) }.Any(d => plan.Get(c.X + d.Item1, c.Y, c.Z + d.Item2)?.Role == BlockRole.Water))
                .Select(c => new Marker(MarkerKind.Field, c.X, c.Y + 1, c.Z, 0)).ToList();
        bool alongZ = marks.Select(m => m.X).Distinct().Count() <= marks.Select(m => m.Z).Distinct().Count();
        var ordered = new List<Marker>(); bool back = false;
        foreach (var row in marks.GroupBy(m => alongZ ? m.X : m.Z).OrderBy(g => g.Key))
        {
            var line = row.OrderBy(m => alongZ ? m.Z : m.X).ToList();
            if (back) line.Reverse();
            ordered.AddRange(line); back = !back;
        }
        var stops = ordered.Select(m => new Stop { Farm = farm, Stand = StructurePlacer.MarkerPos(farm, m) }).ToList();
        if (stops.Count == 0) return stops;
        foreach (var c in plan.Blocks.Where(c => c.Role is BlockRole.Farmland or BlockRole.Water))
        {
            int best = 0, bestD = int.MaxValue;
            for (int i = 0; i < ordered.Count; i++)
            {
                int dx = ordered[i].X - c.X, dz = ordered[i].Z - c.Z, d = dx * dx + dz * dz;
                if (d < bestD) (best, bestD) = (i, d);
            }
            stops[best].Cells.Add(c);
        }
        return stops;
    }

    static void Tend(Stop stop, Round r, ICoreServerAPI api, VillageSystem villages, SettlementSystem settlements, VillageSite site)
    {
        int before = r.Harvested;
        if (Work(stop, api, villages, site, r) > 0)
            api.World.PlaySoundAt(new AssetLocation("sounds/block/plant"), stop.Stand.X, stop.Stand.Y, stop.Stand.Z, null, true, 16);
        if (r.Harvested == before) return;
        lock (settlements.Lock)
            if (settlements.Model?.GetSettlement(site.SettlementId) is { IsDead: false } s) s.Grain += (r.Harvested - before) * Economy.Rules.GrainPerHarvest;
    }

    /// <summary>Counts what needs doing round a stop, and does it when given a round to book it under.</summary>
    static int Work(Stop stop, ICoreServerAPI api, VillageSystem villages, VillageSite site, Round? r)
    {
        var world = api.World; var ba = world.BlockAccessor; int jobs = 0; BlockPalette? pal = null;
        var plan = villages.Placer.PlanOf(stop.Farm).plan;
        foreach (var c in stop.Cells)
        {
            var ground = new BlockPos(stop.Farm.X + c.X, stop.Farm.Y + c.Y, stop.Farm.Z + c.Z, 0); var up = ground.UpCopy();
            if (ba.GetChunkAtBlockPos(ground) == null || Farms.Claimed(world, ground)) continue;
            // A hillside or loose stones on top of the row. Farms enlarged in winter were left with these.
            if (Farms.Dig(world, ground, r != null)) { jobs++; if (r == null) continue; r.Dug++; }
            var solid = ba.GetBlock(ground, BlockLayersAccess.Solid);
            if (c.Role == BlockRole.Water)
            {
                if (ba.GetBlock(ground, BlockLayersAccess.Fluid).Id != 0 || !NaturalBlocks.IsNatural(solid)) continue;
                jobs++; if (r == null) continue;
                if ((pal ??= villages.PaletteFor(site)).Resolve(c, stop.Farm.Style, null) is { Id: not 0 } water)
                {
                    if (solid.Id != 0) ba.SetBlock(0, ground, BlockLayersAccess.Solid);
                    ba.SetBlock(water.Id, ground, BlockLayersAccess.Fluid); ba.TriggerNeighbourBlockUpdate(ground); r.Repaired++;
                }
                continue;
            }
            if (ba.GetBlockEntity(ground) is not BlockEntityFarmland soil)
            {
                if (!NaturalBlocks.IsNatural(solid) || solid.Id == 0 && ba.GetBlock(ground, BlockLayersAccess.Fluid).Id != 0) continue;
                jobs++; if (r == null) continue;
                if ((pal ??= villages.PaletteFor(site)).Resolve(c, stop.Farm.Style, null) is { Id: not 0 } tilled) { ba.SetBlock(tilled.Id, ground); r.Repaired++; }
                if (ba.GetBlockEntity(ground) is not BlockEntityFarmland made) continue;
                soil = made;
            }
            if (r != null) Farms.Look(soil);
            var above = ba.GetBlock(up);
            if (above.Id != 0 && Farms.Weed(above.Code.ToString()))
            {
                jobs++; if (r == null) continue;
                ba.SetBlock(0, up); r.Weeds++;
            }
            else if (soil.HasRipeCrop())
            {
                jobs++; if (r == null) continue;
                ba.SetBlock(0, up); r.Harvested++;
            }
            else if (above.Id != 0) continue;
            int variant = plan.Get(c.X, c.Y + 1, c.Z)?.Variant ?? 0;
            if (r == null) { if (Planting.Choose(world, up, variant) != null) jobs++; }
            else if (Planting.Plant(world, soil, up, variant)) { r.Planted++; jobs++; }
        }
        return jobs;
    }
}
