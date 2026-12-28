using HarmonyLib;
using HearthAndHold.Core.Settlements;
using HearthAndHold.Core.Villages;
using HearthAndHold.Villages;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace ProsperCraft.HHEconomy;

/// <summary>Gives every villager a place of their own. Hearth and Hold sends all guards of a post, everyone at the same hearth or bar and anyone without
/// a free chair to one and the same point, where the game cannot push them apart, and a player cannot pick out the one to talk to.</summary>
public static class Crowds
{
    /// <summary>Villagers stop up to a block short of where they are sent, so places this far apart keep them out of each other.</summary>
    public const double Apart = 1.9, Least = 0.95;
    const int Reach = 6;
    public sealed record Place(int Town, long Base, Vec3d Pos, RoutineTarget Target, double Hours);
    static readonly Dictionary<int, Place> places = new();
    static readonly object gate = new();
    static bool failed;
    public static void Clear() { lock (gate) places.Clear(); failed = false; }
    public static void Left(int town) { lock (gate) foreach (int id in places.Where(p => p.Value.Town == town).Select(p => p.Key).ToList()) places.Remove(id); }

    public static void Install(Harmony h)
    {
        h.Patch(AccessTools.Method(typeof(LiveVillagerSystem), "Compute"), postfix: new(typeof(Crowds), nameof(Settle)));
        h.Patch(AccessTools.Method(typeof(LiveVillagerSystem), "Dissolve"), postfix: new(typeof(Crowds), nameof(Gone)));
    }
    static void Gone(int settlementId) => Left(settlementId);
    public static void Start(ICoreServerAPI api) => api.Event.RegisterGameTickListener(_ => Loosen(api), 1000);

    static void Settle(VillageSite site, Villager v, ref RoutineTarget? __result, ICoreServerAPI ____api)
    {
        if (__result == null || failed || !Economy.Rules.SpreadVillagers) return;
        try
        {
            var world = ____api.World; var ba = world.BlockAccessor;
            lock (gate) __result = Assign(places, site.SettlementId, v.Id, __result, world.Calendar.TotalHours, (x, y, z) => Look(ba, x, y, z));
        }
        catch (Exception ex)
        {
            failed = true;
            ____api.Logger.Warning("[HHEconomy] Villagers are no longer spread out after an error {0}", ex);
        }
    }

    /// <summary>Keeps the place someone already has, else takes the wanted one when it is free, else the nearest free one in the same room.</summary>
    public static RoutineTarget Assign(Dictionary<int, Place> places, int town, int who, RoutineTarget want, double hours, System.Func<int, int, int, Cell> look)
    {
        // A plan holds for half an hour of game time. Whoever has not asked again since then has gone.
        var others = places.Where(p => p.Key != who && p.Value.Town == town && hours - p.Value.Hours is < 1.1 and > -1.1).Select(p => p.Value.Pos).ToList();
        bool Free(Vec3d at, double far) => !others.Any(o => Math.Abs(o.Y - at.Y) < 1.6 && o.HorizontalSquareDistanceTo(at) < far * far);
        RoutineTarget got = want;
        if (places.TryGetValue(who, out var mine) && mine.Town == town && mine.Base == want.Version && Free(mine.Pos, Least)) got = mine.Target;
        else if (!Free(want.Pos, Least) && Find(want.WalkTo, Free, look) is { } spot)
            got = new RoutineTarget
            {
                Pos = spot, Activity = want.Activity, Speed = want.Speed, Yaw = want.Yaw, Anim = want.Anim == "sitchairtable" ? null : want.Anim, Snap = want.Anim == "lie",
                Version = (want.Version * 31 + (int)spot.X * 7919L + (int)spot.Z * 104729L + (int)spot.Y) & 0x7FFFFFFFFFFFL,
            };
        places[who] = new(town, want.Version, got.Pos, got, hours);
        return got;
    }

    public enum Cell { Shut, Pass, Narrow, Open }

    /// <summary>Searches outward over the floor from where they were going, so nobody is sent through a wall or a closed door.</summary>
    static Vec3d? Find(Vec3d from, System.Func<Vec3d, double, bool> free, System.Func<int, int, int, Cell> look)
    {
        int x0 = (int)Math.Floor(from.X), y0 = (int)Math.Floor(from.Y + .1), z0 = (int)Math.Floor(from.Z);
        var queue = new Queue<(int X, int Y, int Z)>(); var seen = new HashSet<(int, int)> { (x0, z0) };
        Vec3d? best = null; double bestScore = double.MaxValue;
        queue.Enqueue((x0, y0, z0));
        while (queue.Count > 0)
        {
            var c = queue.Dequeue();
            foreach (var (dx, dz) in new[] { (1, 0), (0, 1), (-1, 0), (0, -1) })
            {
                int x = c.X + dx, z = c.Z + dz;
                if (Math.Abs(x - x0) > Reach || Math.Abs(z - z0) > Reach || seen.Contains((x, z))) continue;
                foreach (int up in new[] { 0, 1, -1 })
                {
                    var cell = look(x, c.Y + up, z);
                    if (cell == Cell.Shut) continue;
                    seen.Add((x, z)); queue.Enqueue((x, c.Y + up, z));
                    if (cell == Cell.Pass) break;
                    var at = new Vec3d(x + .5, c.Y + up, z + .5);
                    if (!free(at, Least)) break;
                    double score = Math.Sqrt((x - x0) * (x - x0) + (z - z0) * (z - z0)) + (free(at, Apart) ? 0 : 4) + (cell == Cell.Narrow ? 3 : 0) + Math.Abs(c.Y + up - y0);
                    if (score < bestScore) (best, bestScore) = (at, score);
                    break;
                }
            }
        }
        return best;
    }

    static bool Clear(IBlockAccessor ba, BlockPos pos)
    {
        if (ba.GetBlock(pos, BlockLayersAccess.Fluid).Id != 0) return false;
        var block = ba.GetBlock(pos, BlockLayersAccess.Solid);
        if (block.Id == 0) return true;
        string path = block.Code?.Path ?? "";
        if (path.Contains("door") || path.Contains("gate") || path.Contains("fire") || path.Contains("ladder")) return false;
        var boxes = block.GetCollisionBoxes(ba, pos);
        return boxes == null || boxes.All(b => b.Y2 <= .2);
    }

    static bool Floor(IBlockAccessor ba, BlockPos pos)
    {
        var boxes = ba.GetBlock(pos, BlockLayersAccess.Solid).GetCollisionBoxes(ba, pos);
        return boxes != null && boxes.Any(b => b.Y2 is >= .9f and <= 1.01f && b.X2 - b.X1 > .7 && b.Z2 - b.Z1 > .7);
    }

    static Cell Look(IBlockAccessor ba, int x, int y, int z)
    {
        var pos = new BlockPos(x, y, z, 0);
        if (ba.GetChunkAtBlockPos(pos) == null || !Clear(ba, pos) || !Clear(ba, pos.UpCopy()) || !Floor(ba, pos.DownCopy())) return Cell.Shut;
        if (ba.GetBlock(pos).CropProps != null) return Cell.Pass;
        bool Side(int dx, int dz) => Clear(ba, pos.AddCopy(dx, 0, dz));
        foreach (var (dx, dz) in new[] { (1, 0), (0, 1), (-1, 0), (0, -1) })
            if ((ba.GetBlock(pos.AddCopy(dx, 0, dz)).Code?.Path ?? "").Contains("door")) return Cell.Pass; // never block a doorway
        return !Side(1, 0) && !Side(-1, 0) || !Side(0, 1) && !Side(0, -1) ? Cell.Narrow : Cell.Open;
    }

    /// <summary>Two bodies in exactly the same place get no push from the game, so give one a nudge. The game does the rest.</summary>
    static void Loosen(ICoreServerAPI api)
    {
        if (failed || !Economy.Rules.SpreadVillagers) return;
        List<Vec3d> spots; lock (gate) spots = places.Values.Where(p => p.Target.Snap).Select(p => p.Pos).ToList();
        var here = new Dictionary<(int, int, int), HHVillager>();
        foreach (var e in api.World.LoadedEntities.Values)
        {
            if (e is not HHVillager { Alive: true, MountedOn: null } npc) continue;
            var p = npc.Pos;
            if (!here.TryAdd(((int)(p.X * 8), (int)(p.Y * 2), (int)(p.Z * 8)), npc) && !spots.Any(s => s.SquareDistanceTo(p.X, p.Y, p.Z) < .1))
            {
                double turn = npc.EntityId * 2.4;
                npc.Pos.Motion.Add(Math.Cos(turn) * .04, 0, Math.Sin(turn) * .04);
            }
        }
    }
}
