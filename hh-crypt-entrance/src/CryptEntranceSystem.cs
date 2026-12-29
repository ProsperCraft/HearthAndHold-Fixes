using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using HearthAndHold;
using HearthAndHold.Building;
using HearthAndHold.Core.Building;
using HearthAndHold.Core.Villages;
using HearthAndHold.Sites;
using HearthAndHold.Villages;
using HearthAndHold.World;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace ProsperCraft.HHCryptEntrance;

/// <summary>
/// Hearth &amp; Hold stores "this crypt is buried" as Beds &gt; 0 and sets Beds to 1 for the unlucky share. The others keep
/// PlacedBuilding's default of 2, so they count as buried too. This gives them 0 before their first plan is made, and digs the
/// missing stairway of crypts that already stand. It also clears reef out of crypts that were planned next to land that did not exist yet.
/// </summary>
public sealed class CryptEntranceSystem : ModSystem
{
    public const string HarmonyId = "prospercraft.hhcryptentrance";
    /// <summary>What PlacedBuilding.Beds holds when nothing has set it.</summary>
    public static readonly int UnsetBeds = new PlacedBuilding().Beds;
    static readonly MethodInfo? MakePlan = AccessTools.Method(typeof(PlacedBuilding), nameof(PlacedBuilding.Plan), Type.EmptyTypes);
    const string Key = "hhcryptentrance:repaired";
    const int PerPass = 2;
    Harmony? harmony;
    ICoreServerAPI api = null!;
    VillageSystem? villages;
    HashSet<int>? repaired;
    long listener;
    bool stopped;

    public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;

    public static MethodInfo? FindPlan() => AccessTools.Method(typeof(SiteSystem), nameof(SiteSystem.Plan), new[] { typeof(GeneratedSite) });

    public override void StartServerSide(ICoreServerAPI sapi)
    {
        api = sapi;
        listener = api.Event.RegisterGameTickListener(_ => Pass(), 5000, 10000);
        try
        {
            harmony = new Harmony(HarmonyId);
            harmony.Patch(FindPlan() ?? throw new MissingMethodException("SiteSystem.Plan"),
                transpiler: new HarmonyMethod(typeof(CryptEntranceSystem), nameof(Transpile)));
            api.Logger.Notification("[HHCryptEntrance] Active: new crypts get their stairway to the surface; old ones are repaired as their land loads.");
        }
        catch (Exception ex)
        {
            harmony?.UnpatchAll(HarmonyId);
            harmony = null;
            api.Logger.Error("[HHCryptEntrance] Hearth & Hold changed how it plans crypts; this fix is disabled. " + ex.Message);
        }
    }

    public override void Dispose()
    {
        if (listener != 0) api.Event.UnregisterGameTickListener(listener);
        villages = null;
        harmony?.UnpatchAll(HarmonyId);
        harmony = null;
    }

    /// <summary>Only the site planner is changed, so crypts already in the save keep the plan they were built from.</summary>
    public static IEnumerable<CodeInstruction> Transpile(IEnumerable<CodeInstruction> code)
    {
        var list = code.ToList();
        int calls = 0;
        foreach (var c in list.Where(c => MakePlan != null && c.Calls(MakePlan)))
        {
            c.opcode = OpCodes.Call;
            c.operand = AccessTools.Method(typeof(CryptEntranceSystem), nameof(PlanNew));
            calls++;
        }
        if (calls == 0) throw new InvalidOperationException("no plan call found");
        return list;
    }

    public static BuildPlan PlanNew(PlacedBuilding part)
    {
        if (part.Kind == DungeonGenerator.Crypt && part.Beds == UnsetBeds && UnsetBeds > 1) part.Beds = 0;
        return part.Plan();
    }

    /// <summary>Repairs crypts that already stand, once each, as their land loads.</summary>
    void Pass()
    {
        if (stopped) return;
        try
        {
            villages ??= api.ModLoader.GetModSystem<HearthAndHoldMod>()?.Systems.OfType<VillageSystem>().FirstOrDefault();
            if (villages is not { Placer: not null, Layer: not null } system) return;
            repaired ??= [.. api.WorldManager.SaveGame.GetData<List<int>>(Key) ?? []];
            List<(GeneratedSite Site, PlacedBuilding Part)> todo;
            lock (system.Layer.Lock)
                todo = system.Layer.State.Sites.Where(s => s.Placed && !s.Abandoned && !repaired.Contains(s.Id))
                    .SelectMany(s => s.Parts.Where(p => p.Kind == DungeonGenerator.Crypt && p.Done).Take(1).Select(p => (s, p))).ToList();
            int plans = 0, before = repaired.Count;
            foreach (var (site, part) in todo)
            {
                if (api.World.BlockAccessor.GetChunkAtBlockPos(new BlockPos(site.X, part.Y, site.Z, 0)) == null) continue;
                if (++plans > PerPass) break;
                if (Repair(site, part)) repaired.Add(site.Id);
            }
            if (repaired.Count != before) api.WorldManager.SaveGame.StoreData(Key, repaired.ToList());
        }
        catch (Exception ex)
        {
            stopped = true;
            api.Logger.Error("[HHCryptEntrance] Repairing old crypts stopped; new crypts still get their stairway. {0}", ex);
        }
    }

    /// <summary>False while part of the crypt is not loaded.</summary>
    bool Repair(GeneratedSite site, PlacedBuilding part)
    {
        var placer = villages!.Placer;
        var opening = CryptRepair.WronglySealed(part) ? CryptRepair.Open(part) : null;
        var plan = opening?.Plan ?? part.Plan();
        int x = part.X + (opening?.Shift.X ?? 0), z = part.Z + (opening?.Shift.Z ?? 0);
        BlockPos At(PlanBlock c) => new(x + c.X, part.Y + c.Y, z + c.Z, 0);
        if (!placer.AreaLoaded(new Cuboidi(x - 2, part.Y + plan.MinY - 1, z - 2, x + plan.SizeX + 1, part.Y + plan.MaxY + 2, z + plan.SizeZ + 1))) return false;
        var ba = api.World.BlockAccessor;
        var write = plan.Blocks.Where(c => ba.GetBlock(At(c), BlockLayersAccess.Solid) is var b && CryptRepair.IsReef(b.Code?.Domain, b.Code?.Path) && !Claimed(At(c))).ToList();
        int reef = write.Count;
        string? kept = opening == null ? null : opening.New.Select(c => InTheWay(ba, At(c))).FirstOrDefault(r => r != null)
            ?? CryptRepair.OpenSides(opening).Select(c => Water(ba, new BlockPos(x + c.X, part.Y + c.Y, z + c.Z, 0))).FirstOrDefault(r => r != null);
        if (opening != null && kept == null) write = write.Union(opening.New).ToList();

        var note = site.Note?.Split('|') is { Length: >= 2 } n ? n : ["granite", "oak"];
        var palette = villages.PaletteFor(note[0], note[1]);
        // walls first, so that no water runs in while the inside is cleared
        foreach (var c in write.OrderBy(c => c.Role == BlockRole.Air ? 1 : 0).ThenBy(c => c.Y))
        {
            var pos = At(c);
            // the loot of a vessel the reef replaced never existed, so an empty one is not put back
            var block = c.Role is BlockRole.LootVessel or BlockRole.LootChest ? api.World.GetBlock(0) : palette.Resolve(c, part.Style, null);
            if (block == null) continue;
            ba.SetBlock(0, pos, BlockLayersAccess.Fluid);
            ba.SetBlock(block.Id, pos, BlockLayersAccess.Solid);
            ba.TriggerNeighbourBlockUpdate(pos);
        }
        if (opening != null && kept == null)
            lock (villages.Layer.Lock)
            {
                part.Beds = 0;
                part.X = x;
                part.Z = z;
                part.Placed = placer.PlanOf(part).order.Count;
            }
        if (reef > 0) api.Logger.Notification("[HHCryptEntrance] Cleared {0} reef blocks out of crypt #{1} at {2}, {3}", reef, site.Id, site.X, site.Z);
        if (opening != null) api.Logger.Notification(kept == null ? "[HHCryptEntrance] Opened the stairway of crypt #{0} at {1}, {2}" : "[HHCryptEntrance] Crypt #{0} at {1}, {2} stays closed: {3} is in the way", site.Id, site.X, site.Z, kept);
        return true;
    }

    bool Claimed(BlockPos pos) => api.World.Claims.Get(pos) is { Length: > 0 };

    static string? Water(IBlockAccessor ba, BlockPos pos) => ba.GetBlock(pos, BlockLayersAccess.Fluid) is { Id: not 0 } fluid ? fluid.Code.ToString() : null;

    /// <summary>What stops a stairway from being dug here: a land claim or anything somebody built. Null when it is free.</summary>
    string? InTheWay(IBlockAccessor ba, BlockPos pos)
    {
        if (Claimed(pos)) return "a land claim";
        var block = ba.GetBlock(pos, BlockLayersAccess.Solid);
        return block.Id == 0 || NaturalBlocks.IsNatural(block) || CryptRepair.IsMasonry(block.Code?.Path) || CryptRepair.IsReef(block.Code?.Domain, block.Code?.Path) ? null : block.Code?.ToString() ?? "an unknown block";
    }
}
