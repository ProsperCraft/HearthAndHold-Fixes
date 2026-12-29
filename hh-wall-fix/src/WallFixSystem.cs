using System.Reflection;
using HarmonyLib;
using HearthAndHold;
using HearthAndHold.Building;
using HearthAndHold.Core.Building;
using HearthAndHold.Core.Villages;
using HearthAndHold.Villages;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace ProsperCraft.HHWallFix;

/// <summary>Keeps Hearth &amp; Hold from building walls out of loose peat bricks, and closes the walls that already have them.</summary>
public sealed class WallFixSystem : ModSystem
{
    public const string HarmonyId = "prospercraft.hhwallfix";
    const string Key = "hhwallfix:done";
    const int PlansPerPass = 4;

    ICoreServerAPI api = null!;
    Harmony? harmony;
    VillageSystem? villages;
    HashSet<string>? done;
    long listener;
    bool stopped;

    public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;

    public static MethodInfo? Target() => AccessTools.Method(typeof(BlockPalette), nameof(BlockPalette.WallPatterns), [typeof(string), typeof(string)]);

    public static void Postfix(ref string[] __result) => __result = WallRules.Fix(__result);

    public override void StartServerSide(ICoreServerAPI sapi)
    {
        api = sapi;
        if (Target() is not { } target)
        {
            api.Logger.Error("[HHWallFix] Hearth & Hold changed how it picks wall blocks; the wall fix is off.");
            return;
        }
        harmony = new Harmony(HarmonyId);
        harmony.Patch(target, postfix: new HarmonyMethod(typeof(WallFixSystem), nameof(Postfix)));
        listener = api.Event.RegisterGameTickListener(_ => Pass(), 5000, 10000);
        api.Logger.Notification("[HHWallFix] Active: peat brick walls are built from cob; standing ones are closed as their areas load.");
    }

    public override void Dispose()
    {
        if (listener != 0) api.Event.UnregisterGameTickListener(listener);
        harmony?.UnpatchAll(HarmonyId);
        harmony = null;
        villages = null;
    }

    void Pass()
    {
        if (stopped) return;
        try
        {
            villages ??= api.ModLoader.GetModSystem<HearthAndHoldMod>()?.Systems.OfType<VillageSystem>().FirstOrDefault();
            if (villages is not { Placer: not null, Layer: not null } system) return;
            done ??= [.. api.WorldManager.SaveGame.GetData<List<string>>(Key) ?? []];
            List<(string Id, PlacedBuilding B, Func<BlockPalette> Palette)> todo;
            lock (system.Layer.Lock)
                todo = system.Layer.State.Villages.SelectMany(v => v.Buildings.Select(b =>
                        ($"{v.SettlementId}:{b.Id}:{b.X},{b.Y},{b.Z}", b, (Func<BlockPalette>)(() => system.PaletteFor(v)))))
                    .Where(t => t.b.Placed > 0 || t.b.Done).Where(t => WallRules.Affected(t.b.Style)).ToList();
            int plans = 0, before = done.Count;
            foreach (var (id, b, palette) in todo)
            {
                if (done.Contains(id) || !Loaded(new BlockPos(b.X, b.Y, b.Z, 0))) continue;
                if (++plans > PlansPerPass) break;
                if (Close(b, palette()) is not { } closed) continue;
                if (b.Done) done.Add(id);
                if (closed > 0) api.Logger.Notification("[HHWallFix] Closed {0} gaps in the walls of a {1} at {2}, {3}, {4}", closed, b.Kind, b.X, b.Y, b.Z);
            }
            if (done.Count != before) api.WorldManager.SaveGame.StoreData(Key, done.ToList());
        }
        catch (Exception ex)
        {
            stopped = true;
            api.Logger.Error("[HHWallFix] Closing old walls stopped; new walls are still right. {0}", ex);
        }
    }

    bool Loaded(BlockPos pos) => api.World.BlockAccessor.GetChunkAtBlockPos(pos) != null;

    /// <summary>Only loose bricks standing exactly where the plan has a peat brick wall are changed. Null while part of the house is not loaded.</summary>
    int? Close(PlacedBuilding b, BlockPalette palette)
    {
        var style = b.Style;
        var cells = villages!.Placer.PlanOf(b).plan.Blocks.Where(c => WallRules.Material(c.Role, style) == WallRules.LooseBrick)
            .Select(c => (Cell: c, Pos: new BlockPos(b.X + c.X, b.Y + c.Y, b.Z + c.Z, 0))).ToList();
        if (!cells.All(c => Loaded(c.Pos))) return null;
        var ba = api.World.BlockAccessor;
        int closed = 0;
        foreach (var (cell, pos) in cells)
        {
            if (ba.GetBlock(pos).Code?.ToString() != "game:" + WallRules.LooseBrick) continue;
            if (palette.Resolve(cell, style, null) is not { Id: > 0 } wall || wall.Code.Path == WallRules.LooseBrick) continue;
            ba.SetBlock(wall.Id, pos);
            closed++;
        }
        return closed;
    }
}
