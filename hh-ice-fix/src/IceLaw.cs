using System.Reflection;
using HarmonyLib;
using HearthAndHold.Core.Settlements;
using HearthAndHold.Villages;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace ProsperCraft.HHIceFix;

/// <summary>Digging a town out of the ice is no vandalism, and an admin can clear what a town holds against a player.</summary>
public static class IceLaw
{
    public static MethodInfo? Target() => AccessTools.Method(typeof(DialogueServer), "BrokeBlock", [typeof(IServerPlayer), typeof(int), typeof(BlockSelection)]);

    public static bool Free(Block? block) => block is { Id: not 0, BlockMaterial: EnumBlockMaterial.Ice or EnumBlockMaterial.Snow };

    /// <summary>False skips Hearth &amp; Hold's own check, so no crime is reported.</summary>
    public static bool Prefix(IServerPlayer player, int oldId) => !Free(player.Entity?.World.GetBlock(oldId));

    /// <summary>Pardons every open crime of this player, those they fled from included.</summary>
    public static List<Crime> Pardon(IEnumerable<Crime> crimes, string name)
    {
        var open = crimes.Where(c => c.Status is CrimeStatus.Open or CrimeStatus.Fled && c.PlayerName.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (var c in open) { c.Status = CrimeStatus.Pardoned; c.HostileUntil = 0; }
        return open;
    }
}
