namespace ProsperCraft.HHRumourHints;

/// <summary>What is known to be true about the place a rumour is about. Null means unknown, so it is never mentioned.</summary>
public sealed record PlaceFacts(
    double FromX, double FromZ, double TargetX, double TargetZ, int MarkRadius,
    int? HeightDifference = null, IReadOnlyList<string>? Parts = null, bool Crypt = false,
    string? VillageName = null, double VillageX = 0, double VillageZ = 0);

/// <summary>Picks and words a hint. Free of game types, so it can be tested on its own.</summary>
public static class HintRules
{
    static readonly string[] KnownParts = { "tower", "hall", "farmstead", "cottage", "well" };

    /// <summary>Sixteen directions, clockwise from north. North is negative Z.</summary>
    public static int Direction(double dx, double dz)
    {
        double degrees = Math.Atan2(dx, -dz) * 180 / Math.PI;
        return (int)Math.Round((degrees + 360) / 22.5) % 16;
    }

    /// <summary>Rounded the way a person would say it: to 100 when far, to 50 when closer, to 10 when very close.</summary>
    public static int SayDistance(double d)
    {
        int step = d >= 400 ? 100 : d >= 100 ? 50 : 10;
        return Math.Max(10, (int)Math.Round(d / step, MidpointRounding.AwayFromZero) * step);
    }

    /// <summary>One hint per villager. The number asked so far picks the fact, so each person adds something new.</summary>
    public static string Hint(PlaceFacts p, int asked, Func<string, object[], string> say)
    {
        string T(string key, params object[] args) => say(key, args);
        string Dir(double dx, double dz) => T("dir-" + Direction(dx, dz));
        double dx = p.TargetX - p.FromX, dz = p.TargetZ - p.FromZ, distance = Math.Sqrt(dx * dx + dz * dz);
        string where = Dir(dx, dz);

        var hints = new List<string> { T(distance >= 500 ? "far" : "near", SayDistance(distance), where) };
        if (p.HeightDifference is { } h)
        {
            int rounded = (int)Math.Round(Math.Abs(h) / 5.0, MidpointRounding.AwayFromZero) * 5;
            hints.Add(Math.Abs(h) < 8 ? T("level", where) : T(h > 0 ? "higher" : "lower", where, rounded));
        }
        if (p.Crypt) hints.Add(T("crypt", where));
        else if (Looks(p.Parts, T) is { } looks) hints.Add(T("looks", looks, where));
        if (p.VillageName != null)
        {
            double vx = p.TargetX - p.VillageX, vz = p.TargetZ - p.VillageZ;
            hints.Add(T("village", p.VillageName, SayDistance(Math.Sqrt(vx * vx + vz * vz)), Dir(vx, vz)));
        }
        return hints[Math.Max(0, asked - 1) % hints.Count] + " " + T("mark", p.MarkRadius);
    }

    delegate string Say(string key, params object[] args);

    static string? Looks(IReadOnlyList<string>? parts, Say t)
    {
        if (parts == null) return null;
        var said = KnownParts.Select(k => (k, n: parts.Count(p => p == "ruin-" + k))).Where(x => x.n > 0)
            .Select(x => x.n == 1 ? t("part-" + x.k + "-one") : t("part-" + x.k + "-many", x.n)).ToList();
        if (said.Count == 0) return null;
        string text = said[0];
        for (int i = 1; i < said.Count; i++) text = t("and", text, said[i]);
        return text;
    }
}
