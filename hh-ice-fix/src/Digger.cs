namespace ProsperCraft.HHIceFix;

public enum Cell { Open, Snow, Ice, Stair, Solid }

/// <summary>One block to change: cleared when Stair is null, else a stair that rises towards Stair.</summary>
public readonly record struct Change(int X, int Y, int Z, (int X, int Z)? Stair);

/// <summary>Works out what to dig around a buried town. Only ever removes or replaces natural ice and snow; everything else stays.</summary>
public sealed class Digger(Func<int, int, int, Cell> world)
{
    public const int Headroom = 3, MaxRise = 8, Reach = 8, Landing = 2;

    readonly Dictionary<(int, int, int), Cell> now = [];
    readonly Dictionary<(int, int, int), Change> changes = [];
    readonly HashSet<(int, int)> paths = [];

    public IReadOnlyCollection<Change> Changes => changes.Values;

    public Cell At(int x, int y, int z) => now.TryGetValue((x, y, z), out var c) ? c : world(x, y, z);

    bool Passable(int x, int y, int z) => At(x, y, z) is Cell.Open or Cell.Snow;
    bool Firm(int x, int y, int z) => At(x, y, z) is Cell.Ice or Cell.Stair or Cell.Solid;
    bool Stands(int x, int y, int z) => Firm(x, y - 1, z) && Passable(x, y, z) && Passable(x, y + 1, z);

    void Clear(int x, int y, int z)
    {
        now[(x, y, z)] = Cell.Open;
        changes[(x, y, z)] = new(x, y, z, null);
    }

    /// <summary>Opens the ice above a spot up to the sky or a roof. Under very thick ice only a passage is opened.</summary>
    void Open(int x, int y, int z)
    {
        int top = y;
        while (top <= y + MaxRise && At(x, top, z) == Cell.Ice) top++;
        int limit = top > y + MaxRise ? y + Headroom : y + MaxRise;
        for (int at = y; at < limit; at++)
        {
            var c = At(x, at, z);
            if (c is Cell.Solid or Cell.Stair) return;
            if (c != Cell.Open) Clear(x, at, z);
        }
    }

    public void AddPaths(IEnumerable<(int X, int Z)> cells) => paths.UnionWith(cells);

    /// <summary>A path is only touched where ice lies over it.</summary>
    public void OpenPath(int x, int y, int z)
    {
        if (At(x, y, z) == Cell.Ice || At(x, y + 1, z) == Cell.Ice) Open(x, y, z);
    }

    /// <summary>Where someone would stand on top of the ice in front of an entrance, or null when the entrance is not buried.</summary>
    public int? Surface(int x, int y, int z, (int X, int Z) front)
    {
        List<int> depths = [];
        int seen = 0;
        for (int d = 1; d <= 6; d++)
            for (int s = -4; s <= 4; s++)
            {
                int cx = x + front.X * d + front.Z * s, cz = z + front.Z * d + front.X * s;
                if (world(cx, y, cz) == Cell.Solid) continue;
                seen++;
                int n = 0;
                while (n <= MaxRise && (world(cx, y + n, cz) == Cell.Ice || n == 0 && world(cx, y + 1, cz) == Cell.Ice)) n++;
                if (n > 0) depths.Add(n);
            }
        if (depths.Count * 3 < seen || depths.Count == 0) return null;
        depths.Sort();
        int depth = depths[depths.Count / 2];
        return depth is < 1 or > MaxRise ? null : y + depth;
    }

    /// <summary>Digs out one entrance. (x, y, z) is where someone stands just outside it. False when it is buried and no stairway fits.</summary>
    public bool OpenEntrance(int x, int y, int z, (int X, int Z) front, int halfWidth = 1)
    {
        if (Surface(x, y, z, front) is not { } surface) return true;
        for (int d = 0; d < Landing; d++)
            for (int s = -halfWidth; s <= halfWidth; s++)
            {
                int cx = x + front.X * d + front.Z * s, cz = z + front.Z * d + front.X * s;
                if (Firm(cx, y - 1, cz)) Open(cx, y, cz);
            }
        if (WayOut(x, y, z, surface)) return true;
        foreach (int target in new[] { surface, surface - 1 })
        {
            if (target <= y) break;
            if (Stairway(x, y, z, front, target) is not { } best) continue;
            foreach (var (cx, cz) in best.Walk) Open(cx, y, cz);
            for (int k = 0; k < best.Steps.Count; k++)
            {
                var (sx, sz) = best.Steps[k];
                Open(sx, y + k + 1, sz);
                now[(sx, y + k, sz)] = Cell.Stair;
                changes[(sx, y + k, sz)] = new(sx, y + k, sz, best.Dir);
            }
            return true;
        }
        return false;
    }

    (List<(int, int)> Walk, List<(int, int)> Steps, (int, int) Dir)? Stairway(int x, int y, int z, (int X, int Z) front, int target)
    {
        (List<(int, int)>, List<(int, int)>, (int, int))? best = null;
        int bestCost = int.MaxValue;
        (int X, int Z)[] dirs = [front, (front.Z, front.X), (-front.Z, -front.X)];
        List<(int, int)> walk = [];
        for (int d = 0; d <= 5; d++)
        {
            int cx = x + front.X * d, cz = z + front.Z * d;
            if (!Firm(cx, y - 1, cz) || Blocked(cx, y, cz)) break;
            walk.Add((cx, cz));
            for (int i = 0; i < dirs.Length; i++)
            {
                if (Climb(cx, y, cz, dirs[i], target) is not { } steps) continue;
                int cost = steps.Count * 2 + Math.Abs(d - 1) * 2 + (i == 0 ? 0 : 1);
                if (cost < bestCost) (best, bestCost) = (([.. walk], steps, dirs[i]), cost);
            }
        }
        return best;
    }

    bool Blocked(int x, int y, int z)
    {
        for (int h = 0; h < 2; h++) if (At(x, y + h, z) is Cell.Solid or Cell.Stair) return true;
        return false;
    }

    List<(int, int)>? Climb(int x, int y, int z, (int X, int Z) dir, int target)
    {
        List<(int, int)> steps = [];
        int lead = 0;
        for (int k = 1; k <= MaxRise + 3; k++)
        {
            int cx = x + dir.X * k, cz = z + dir.Z * k, tread = y + steps.Count;
            if (paths.Contains((cx, cz))) return null;
            var c = At(cx, tread, cz);
            if (c is Cell.Solid or Cell.Stair) return null;
            if (c != Cell.Ice)
            {
                if (steps.Count == 0 && ++lead <= 2 && Stands(cx, tread, cz)) continue;
                return steps.Count > 0 && tread >= target && Stands(cx, tread, cz) ? steps : null;
            }
            for (int h = 1; h <= Headroom; h++) if (At(cx, tread + h, cz) is Cell.Solid or Cell.Stair) return null;
            steps.Add((cx, cz));
            if (steps.Count > MaxRise) return null;
        }
        return null;
    }

    /// <summary>Whether someone at this spot can already walk up onto the ice nearby. Only ice and stairs count as steps, not furniture or a barrel by the door.</summary>
    public bool WayOut(int x, int y, int z, int surface)
    {
        Queue<(int X, int Y, int Z)> open = new([(x, y, z)]);
        HashSet<(int, int, int)> seen = [(x, y, z)];
        while (open.TryDequeue(out var at))
        {
            if (at.Y >= surface && At(at.X, at.Y - 1, at.Z) == Cell.Ice) return true;
            foreach (var (dx, dz) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                for (int dy = 1; dy >= -1; dy--)
                {
                    var to = (X: at.X + dx, Y: at.Y + dy, Z: at.Z + dz);
                    if (Math.Abs(to.X - x) > Reach || Math.Abs(to.Z - z) > Reach || !Stands(to.X, to.Y, to.Z)) continue;
                    if (to.Y > y && At(to.X, to.Y - 1, to.Z) == Cell.Solid) continue;
                    if (dy == 1 && !Passable(at.X, at.Y + 2, at.Z) || dy == -1 && !Passable(to.X, to.Y + 2, to.Z)) continue;
                    if (seen.Add(to)) open.Enqueue(to);
                }
        }
        return false;
    }
}
