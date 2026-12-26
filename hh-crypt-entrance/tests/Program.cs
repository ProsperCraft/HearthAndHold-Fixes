using HarmonyLib;
using HearthAndHold.Core.Building;
using HearthAndHold.Core.Villages;
using ProsperCraft.HHCryptEntrance;

int pass = 0, fail = 0;
void Check(string name, bool ok) { if (ok) pass++; else { fail++; Console.WriteLine("FAIL: " + name); } }
bool Open(BuildPlan p) => p.MarkersOf(MarkerKind.Entrance).First().Index == 1;
PlacedBuilding Crypt(ulong seed, int facing = 0) => new() { Id = 1, Kind = "dungeon-crypt", Seed = seed, Facing = (Facing)facing };

Check("the bug is still there: an untouched crypt is sealed", !Open(Crypt(1).Plan()));

for (int i = 0; i < 400; i++)
{
    ulong seed = (ulong)i * 7919 + 3;
    var b = Crypt(seed, i % 4);
    var plan = CryptEntranceSystem.PlanNew(b);
    Check($"seed {seed} opens", b.Beds == 0 && Open(plan));
    Check($"seed {seed} stays open when planned again from the save", Open(b.Plan()));

    // Walk from the surface: feet and head clear, at most one block up or down per step. Vessels, bones and dead torches
    // can stand across a corridor in any crypt; a player breaks or steps past them, so they do not count as walls.
    var cells = plan.Blocks.ToDictionary(c => (c.X, c.Y, c.Z), c => c.Role);
    bool Clear(int x, int y, int z) => cells.TryGetValue((x, y, z), out var r) ? r is BlockRole.Air or BlockRole.Cobweb or BlockRole.LootVessel or BlockRole.Bones or BlockRole.DeadTorch : y > 0;
    bool Floor(int x, int y, int z) => cells.TryGetValue((x, y, z), out var r) ? r is BlockRole.DungeonFloor or BlockRole.DungeonStairs or BlockRole.DungeonWall : y <= 0;
    var start = plan.MarkersOf(MarkerKind.Entrance).First();
    var seen = new HashSet<(int, int, int)>(); var todo = new Queue<(int x, int y, int z)>();
    todo.Enqueue((start.X, 1, start.Z));
    while (todo.TryDequeue(out var c))
    {
        if (!seen.Add(c) || seen.Count > 20000) continue;
        foreach (var (dx, dz) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
            for (int dy = -1; dy <= 1; dy++)
            {
                var n = (x: c.x + dx, y: c.y + dy, z: c.z + dz);
                if (n.x < -3 || n.z < -3 || n.x > plan.SizeX + 3 || n.z > plan.SizeZ + 3) continue;
                if (Clear(n.x, n.y, n.z) && Clear(n.x, n.y + 1, n.z) && Floor(n.x, n.y - 1, n.z)) todo.Enqueue(n);
            }
    }
    var rooms = plan.MarkersOf(MarkerKind.Lair).ToList();
    Check($"seed {seed} every room can be walked to", rooms.Count > 0 && rooms.All(m => seen.Any(s => s.Item2 == m.Y && Math.Abs(s.Item1 - m.X) <= 1 && Math.Abs(s.Item3 - m.Z) <= 1)));
}

var buried = Crypt(5); buried.Beds = 1;
Check("a crypt meant to be buried stays buried", !Open(CryptEntranceSystem.PlanNew(buried)) && buried.Beds == 1);
foreach (var kind in new[] { "mega", "burnedtree", "ruin-tower" })
{
    var other = new PlacedBuilding { Id = 1, Kind = kind, Seed = 5 };
    CryptEntranceSystem.PlanNew(other);
    Check(kind + " is not changed", other.Beds == CryptEntranceSystem.UnsetBeds);
}

var target = CryptEntranceSystem.FindPlan();
Check("site planner found", target != null);
var before = PatchProcessor.GetOriginalInstructions(target).ToList();
var after = CryptEntranceSystem.Transpile(before.Select(c => new CodeInstruction(c))).ToList();
var ours = AccessTools.Method(typeof(CryptEntranceSystem), nameof(CryptEntranceSystem.PlanNew));
Check("only plan calls are replaced", before.Count == after.Count
    && before.Zip(after).All(p => Equals(p.First.operand, p.Second.operand) || Equals(p.Second.operand, ours)) && after.Any(c => Equals(c.operand, ours)));
var harmony = new Harmony("test");
harmony.Patch(target, transpiler: new HarmonyMethod(typeof(CryptEntranceSystem), nameof(CryptEntranceSystem.Transpile)));
Check("patch applies", Harmony.GetPatchInfo(target)?.Transpilers.Count == 1);
bool refused = false;
try { CryptEntranceSystem.Transpile(new[] { new CodeInstruction(System.Reflection.Emit.OpCodes.Ret) }); } catch (InvalidOperationException) { refused = true; }
Check("an unknown planner is refused", refused);

Console.WriteLine(fail == 0 ? $"PASS: {pass} crypt entrance checks" : $"{fail} failed, {pass} passed");
return fail == 0 ? 0 : 1;
