using HearthAndHold.Core.Building;
using HearthAndHold.Core.Villages;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace ProsperCraft.HHVillageProtection;

/// <summary>Swaps the iron anvils that villages built for copper ones, once per building, when the area is loaded.</summary>
public static class Anvils
{
    const string Key = "hhvillageprotection:anvils";
    const int PlansPerPass = 6;

    public static void Start(ICoreServerAPI api, VillageProperty villages)
    {
        HashSet<string>? done = null;
        var without = new HashSet<string>();
        bool failed = false;
        api.Event.RegisterGameTickListener(_ =>
        {
            if (failed || villages.System is not { Placer: not null } system) return;
            try
            {
                done ??= [.. api.WorldManager.SaveGame.GetData<List<string>>(Key) ?? []];
                List<(VillageSite Site, PlacedBuilding B)> todo;
                lock (system.Layer.Lock)
                    todo = system.Layer.State.Villages.Where(v => v.SettlementId > 0).SelectMany(v => v.Buildings.Where(b => b.Done).Select(b => (v, b))).ToList();
                int plans = 0, before = done.Count;
                foreach (var (site, b) in todo)
                {
                    string id = $"{site.SettlementId}:{b.Id}:{b.X},{b.Y},{b.Z}";
                    if (done.Contains(id) || without.Contains(id) || !Loaded(api, new BlockPos(b.X, b.Y, b.Z, 0))) continue;
                    if (++plans > PlansPerPass) break;
                    var spots = system.Placer.PlanOf(b).plan.Blocks.Where(c => c.Role == BlockRole.Decor && c.Variant == (byte)DecorKind.Anvil)
                        .Select(c => new BlockPos(b.X + c.X, b.Y + c.Y, b.Z + c.Z, 0)).ToList();
                    if (spots.Count == 0) { without.Add(id); continue; }
                    if (!spots.All(p => Loaded(api, p))) continue;
                    // A player's work on the anvil is left alone; the swap waits until it is finished.
                    if (spots.All(p => Swap(api, p))) done.Add(id);
                }
                if (done.Count != before) api.WorldManager.SaveGame.StoreData(Key, done.ToList());
            }
            catch (Exception ex)
            {
                failed = true;
                api.Logger.Error("[HHVillageProtection] Anvil swap stopped {0}", ex);
            }
        }, 5000, 15000);
    }

    static bool Loaded(ICoreServerAPI api, BlockPos pos) => api.World.BlockAccessor.GetChunkAtBlockPos(pos) != null;

    static bool Swap(ICoreServerAPI api, BlockPos pos)
    {
        var ba = api.World.BlockAccessor;
        if (ba.GetBlock(pos).Code?.ToString() != "game:anvil-iron") return true;
        if (api.World.GetBlock(new AssetLocation("game:anvil-copper")) is not { } copper) return true;
        var tree = new TreeAttribute();
        if (ba.GetBlockEntity(pos) is BlockEntityAnvil old)
        {
            if (old.WorkItemStack != null) return false;
            old.ToTreeAttributes(tree);
        }
        ba.SetBlock(copper.Id, pos);
        if (ba.GetBlockEntity(pos) is BlockEntityAnvil anvil && tree.Count > 0)
        {
            anvil.MeshAngle = tree.GetFloat("meshAngle");
            anvil.MarkDirty(true);
        }
        api.Logger.Notification("[HHVillageProtection] Iron anvil at {0} is now copper", pos);
        return true;
    }
}
