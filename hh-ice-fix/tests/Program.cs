using System.Runtime.CompilerServices;
using HarmonyLib;
using HearthAndHold.Core.Settlements;
using HearthAndHold.World;
using ProsperCraft.HHIceFix;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;

int pass = 0, fail = 0;
void Check(string name, bool ok) { if (ok) pass++; else { fail++; Console.WriteLine("FAIL: " + name); } }

// ground: ice counts once patched, and nothing else changes
Block Make(string code, EnumBlockMaterial m) => new() { BlockId = 5, Code = new AssetLocation(code), BlockMaterial = m, SideSolid = new SmallBoolArray(SmallBoolArray.OnAllSides) };
var ice = Make("game:glacierice", EnumBlockMaterial.Ice); var packed = Make("game:packedglacierice", EnumBlockMaterial.Ice);
Block[] others = [Make("game:rock-granite", EnumBlockMaterial.Stone), Make("game:soil-low-none", EnumBlockMaterial.Soil), Make("game:lakeice", EnumBlockMaterial.Ice), Make("game:snowblock", EnumBlockMaterial.Snow), Make("game:planks-oak-ud", EnumBlockMaterial.Wood), Make("other:glacierice", EnumBlockMaterial.Ice)];
Check("NaturalBlocks.IsGround found", IceFixSystem.Target() != null);
Check("unpatched: glacier ice is not ground (the bug)", !NaturalBlocks.IsGround(ice) && !NaturalBlocks.IsGround(packed));
var before = others.Select(NaturalBlocks.IsGround).ToArray();
var harmony = new Harmony("test");
harmony.Patch(IceFixSystem.Target(), postfix: new HarmonyMethod(typeof(IceFixSystem), nameof(IceFixSystem.Postfix)));
Check("patched: glacier ice is ground", NaturalBlocks.IsGround(ice) && NaturalBlocks.IsGround(packed));
Check("patched: other blocks unchanged", others.Select(NaturalBlocks.IsGround).SequenceEqual(before));
Check("patched: null is no ground", !NaturalBlocks.IsGround(null!));

// law: ice and snow may be broken, everything else is still vandalism
Check("DialogueServer.BrokeBlock found", IceLaw.Target() != null);
Check("ice and snow are free", new[] { ice, packed, others[2], others[3] }.All(IceLaw.Free));
Check("nothing else is free", new[] { others[0], others[1], others[4] }.All(b => !IceLaw.Free(b)) && !IceLaw.Free(null));
Crime Wrong(string who, CrimeStatus s, int town) => new() { PlayerUid = who, PlayerName = who, SettlementId = town, Status = s, Fine = 6, HostileUntil = 9 };
Crime[] crimes = [Wrong("Ann", CrimeStatus.Open, 1), Wrong("Ann", CrimeStatus.Fled, 2), Wrong("Ann", CrimeStatus.Paid, 1), Wrong("Bob", CrimeStatus.Open, 1)];
Check("pardon clears open and fled crimes", IceLaw.Pardon(crimes, "ann").Count == 2 && crimes[0].Status == CrimeStatus.Pardoned && crimes[1] is { Status: CrimeStatus.Pardoned, HostileUntil: 0 });
Check("pardon leaves settled crimes and other players alone", crimes[2].Status == CrimeStatus.Paid && crimes[3].Status == CrimeStatus.Open);
Check("nothing left to pardon", IceLaw.Pardon(crimes, "Ann").Count == 0);

// digging: a house wall at z < 0, its entrance at (0, 1, 0) facing south, ice of some depth all around, a snow layer on top
foreach (int depth in new[] { 1, 2, 3, 5, 8 })
    foreach (var front in new[] { (X: 0, Z: 1), (X: 0, Z: -1), (X: 1, Z: 0), (X: -1, Z: 0) })
        foreach (string setting in new[] { "bare", "eave", "path", "crossroad" })
        {
            string name = $"depth {depth} front {front} {setting}";
            (int D, int S) Turn(int x, int z) => (x * front.X + z * front.Z, x * front.Z + z * front.X);
            bool Path(int d, int s) => setting is "path" or "crossroad" && s == 0 && d is >= 0 and <= 12 || setting == "crossroad" && d == 3 && Math.Abs(s) <= 12;
            Cell World(int x, int y, int z)
            {
                var (d, s) = Turn(x, z);
                if (y <= 0) return Cell.Solid;
                if (d < 0) return d == -1 && s == 0 && y <= 2 ? Cell.Open : y <= 6 ? Cell.Solid : Cell.Open;
                if (setting == "eave" && d == 0 && y == 3) return Cell.Solid;
                if (Path(d, s) && y == 1) return Cell.Open;
                return y <= depth ? Cell.Ice : y == depth + 1 ? Cell.Snow : Cell.Open;
            }
            Digger dig = new(World);
            var paths = (from x in Enumerable.Range(-14, 29) from z in Enumerable.Range(-14, 29) where Path(Turn(x, z).D, Turn(x, z).S) select (x, z)).ToList();
            dig.AddPaths(paths);
            foreach (var (x, z) in paths) dig.OpenPath(x, 1, z);
            Check(name + ": buried at first", depth == 1 || !new Digger(World).WayOut(0, 1, 0, depth + 1));
            Check(name + ": a stairway fits", dig.OpenEntrance(0, 1, 0, front));
            Check(name + ": there is a way up", dig.WayOut(0, 1, 0, depth + 1));
            Check(name + ": nothing solid is touched", dig.Changes.All(c => World(c.X, c.Y, c.Z) is Cell.Ice or Cell.Snow));
            var stairs = dig.Changes.Where(c => c.Stair != null).ToList();
            Check(name + ": stairs stand on something", stairs.All(c => dig.At(c.X, c.Y - 1, c.Z) is Cell.Ice or Cell.Solid or Cell.Stair));
            Check(name + ": each stair leads to the next or to the surface", stairs.All(c => stairs.Any(n => n.Y == c.Y + 1 && (n.X, n.Z) == (c.X + c.Stair!.Value.X, c.Z + c.Stair.Value.Z)) || c.Y == depth));
            Check(name + ": stairs keep off the paths", stairs.All(c => !paths.Contains((c.X, c.Z))));
            Check(name + ": a second round changes nothing", Again(dig, paths, front));
        }

bool Again(Digger first, List<(int, int)> paths, (int, int) front)
{
    Digger second = new(first.At);
    second.AddPaths(paths);
    foreach (var (x, z) in paths) second.OpenPath(x, 1, z);
    return second.OpenEntrance(0, 1, 0, front) && second.Changes.Count == 0;
}

// an open-fronted house with furniture to climb on is still buried
Cell Smithy(int x, int y, int z) => y <= 0 ? Cell.Solid : z < 0 ? (z >= -4 && Math.Abs(x) <= 3 ? (y <= -z - 1 && y <= 3 && x == 0 ? Cell.Solid : y <= 5 ? Cell.Open : Cell.Solid) : y <= 6 ? Cell.Solid : Cell.Open) : y <= 2 ? Cell.Ice : Cell.Open;
Digger open = new(Smithy);
Check("open front: gets a stairway", open.OpenEntrance(0, 1, 0, (0, 1), 2) && open.Changes.Any(c => c.Stair != null));

// a barrel beside the door is no staircase
Cell Barrel(int x, int y, int z) => y <= 0 || z < 0 && y <= 6 ? Cell.Solid : z == 0 && x == 1 && y == 1 ? Cell.Solid : z == 0 && Math.Abs(x) <= 1 ? Cell.Open : y <= 2 ? Cell.Ice : Cell.Open;
Digger barrel = new(Barrel);
Check("barrel by the door: still gets a stairway", barrel.OpenEntrance(0, 1, 0, (0, 1)) && barrel.Changes.Any(c => c.Stair != null));

Cell Free(int x, int y, int z) => y <= 0 ? Cell.Solid : y == 1 ? Cell.Snow : Cell.Open;
Digger none = new(Free);
Check("a door in ordinary snow is left alone", none.OpenEntrance(0, 1, 0, (0, 1)) && none.Changes.Count == 0);
none.OpenPath(0, 1, 0);
Check("a snowy path is left alone", none.Changes.Count == 0);
Cell Drift(int x, int y, int z) => y <= 0 ? Cell.Solid : x is 2 && z is 2 && y < 4 ? Cell.Ice : Cell.Open;
Digger few = new(Drift);
Check("a lone block of ice nearby is left alone", few.OpenEntrance(0, 1, 0, (0, 1)) && few.Changes.Count == 0);

Console.WriteLine($"{(fail == 0 ? "PASS" : "FAILED")}: {pass} checks, {fail} failed");
return fail == 0 ? 0 : 1;
