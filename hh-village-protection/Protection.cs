using System.Reflection.Emit;
using HarmonyLib;
using HearthAndHold;
using HearthAndHold.Building;
using HearthAndHold.Villages;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace ProsperCraft.HHVillageProtection;

public sealed class Settings
{
    /// <summary>Whether villages are protected while someone lives there.</summary>
    public bool ProtectVillages = true;
    /// <summary>Whether new smithies get copper anvils, and the iron ones that villages already built are swapped once.</summary>
    public bool CopperAnvils = true;
}

public sealed class Protection : ModSystem
{
    const string Id = "prospercraft.hhvillageprotection", Tag = "[HHVillageProtection] ";
    static VillageProperty? villages;
    static ILogger? log;
    static bool told;
    Harmony? harmony;

    public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;

    public override void StartServerSide(ICoreServerAPI api)
    {
        log = api.Logger; told = false;
        if (api.ModLoader.GetMod("hearthandhold")?.Info.Version is not ("0.11.2" or "0.11.3"))
        {
            log.Warning(Tag + "Requires Hearth & Hold 0.11.2 or 0.11.3. Disabled.");
            return;
        }
        try
        {
            const string file = "HHVillageProtection.json";
            var settings = api.LoadModConfig<Settings>(file);
            if (settings == null) api.StoreModConfig(settings = new Settings(), file);
            var hearth = api.ModLoader.GetModSystem<HearthAndHoldMod>();
            villages = new VillageProperty(api, () => hearth.Systems.OfType<VillageSystem>().FirstOrDefault());
            harmony = new Harmony(Id);
            HarmonyMethod Hook(string name) => new(typeof(Protection), name);
            if (settings.ProtectVillages)
            {
                // Every check of the game and of other mods ends here, and it also supplies the name in "It belongs to ...".
                // No land claim is made: claims would shut villagers out of their own doors and stop farms and building.
                harmony.Patch(AccessTools.Method(AccessTools.TypeByName("Vintagestory.Common.WorldMap"), "GetBlockingLandClaimant"), postfix: Hook(nameof(Claimant)));
                harmony.Patch(AccessTools.Method(AccessTools.TypeByName("Vintagestory.Server.ServerMain"), "CreateExplosion"), transpiler: Hook(nameof(Blast)));
            }
            if (settings.CopperAnvils)
            {
                harmony.Patch(AccessTools.Method(typeof(BlockPalette), "DecorPatterns"), postfix: Hook(nameof(Copper)));
                Anvils.Start(api, villages);
            }
            log.Notification(Tag + "Protection {0}, copper anvils {1}", settings.ProtectVillages ? "on" : "off", settings.CopperAnvils ? "on" : "off");
        }
        catch (Exception ex)
        {
            Dispose();
            log.Error(Tag + "Disabled after startup error {0}", ex);
        }
    }

    public override void Dispose()
    {
        harmony?.UnpatchAll(Id);
        harmony = null; villages = null;
    }

    static void Claimant(IPlayer? forPlayer, BlockPos pos, EnumBlockAccessFlags accessFlag, ref LandClaim? __result)
    {
        if (__result != null || villages is not { } v || forPlayer?.WorldData == null || forPlayer.WorldData.CurrentGameMode == EnumGameMode.Creative) return;
        try
        {
            if (v.Refuses(pos, accessFlag) is { } name) __result = LandClaim.CreateClaim(name);
        }
        catch (Exception ex) { Tell(ex); }
    }

    /// <summary>Explosions still hurt and still break everything else.</summary>
    static IEnumerable<CodeInstruction> Blast(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        var call = code.Single(i => i.opcode == OpCodes.Callvirt && i.operand is System.Reflection.MethodInfo { Name: "OnBlockExploded" } m && m.GetParameters().Length == 5);
        call.opcode = OpCodes.Call;
        call.operand = AccessTools.Method(typeof(Protection), nameof(Explode));
        return code;
    }

    static void Explode(Block block, IWorldAccessor world, BlockPos pos, BlockPos center, EnumBlastType type, string? uid)
    {
        try { if (villages?.OwnerOf(pos) != null) return; }
        catch (Exception ex) { Tell(ex); }
        block.OnBlockExploded(world, pos, center, type, uid);
    }

    static void Copper(ref string[] __result)
    {
        if (Array.IndexOf(__result, "anvil-iron") >= 0) __result = ["anvil-copper"];
    }

    static void Tell(Exception ex)
    {
        if (told) return;
        told = true;
        log?.Error(Tag + "A check failed and was skipped (told once) {0}", ex);
    }
}
