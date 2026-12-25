using System.Reflection;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace ProsperCraft.HHHelpFix;

public sealed class HHHelpFixSystem : ModSystem
{
    ICoreServerAPI? sapi;
    readonly HashSet<IChatCommand> done = new(ReferenceEqualityComparer.Instance);

    public override bool ShouldLoad(EnumAppSide forSide) => forSide == EnumAppSide.Server;

    public override void StartServerSide(ICoreServerAPI api)
    {
        sapi = api;
        // Hearth & Hold registers /hh during startup; patch once everything is registered.
        api.Event.ServerRunPhase(EnumServerRunPhase.RunGame, () => Apply("startup"));
    }

    void Apply(string when)
    {
        if (sapi == null) return;
        var root = sapi.ChatCommands.Get("hh");
        if (root == null)
        {
            sapi.Logger.Warning("[HHHelpFix] /hh command not found ({0}); nothing patched.", when);
            return;
        }
        int texts = 0, handlers = 0;
        Walk(root, ref texts, ref handlers);
        sapi.Logger.Notification("[HHHelpFix] Escaped {0} help texts and wrapped {1} /hh handlers ({2}).", texts, handlers, when);
    }

    void Walk(IChatCommand cmd, ref int texts, ref int handlers)
    {
        if (!done.Add(cmd)) return;
        texts += FixTexts(cmd);
        if (WrapHandler(cmd)) handlers++;
        foreach (var sub in cmd.Subcommands.ToList()) Walk(sub, ref texts, ref handlers);
    }

    public static int FixTexts(IChatCommand cmd)
    {
        int n = 0;
        var d = cmd.Description;
        if (d != null) { var e = VtmlEscape.Escape(d); if (e != d) { cmd.WithDescription(e); n++; } }
        var a = cmd.AdditionalInformation;
        if (a != null) { var e = VtmlEscape.Escape(a); if (e != a) { cmd.WithAdditionalInformation(e); n++; } }
        var ex = cmd.Examples;
        if (ex != null && ex.Length > 0)
        {
            var fixedEx = ex.Select(VtmlEscape.Escape).ToArray();
            if (!fixedEx.SequenceEqual(ex)) { cmd.WithExamples(fixedEx); n++; }
        }
        return n;
    }

    public static FieldInfo? HandlerField(Type t)
    {
        for (var cur = t; cur != null; cur = cur.BaseType)
        {
            var f = cur.GetField("handler", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly);
            if (f != null && f.FieldType == typeof(OnCommandDelegate)) return f;
        }
        return null;
    }

    public static bool WrapHandler(IChatCommand cmd)
    {
        var field = HandlerField(cmd.GetType());
        if (field?.GetValue(cmd) is not OnCommandDelegate original) return false;
        cmd.HandleWith(args =>
        {
            var result = original(args);
            if (result != null) result.StatusMessage = VtmlEscape.Escape(result.StatusMessage);
            return result!;
        });
        return true;
    }
}
