using HearthAndHold.Villages;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace ProsperCraft.HHParty;

public sealed class PartyRenderer : IRenderer
{
    readonly ICoreClientAPI api;
    public bool Enabled = true;
    enum MarkerState { Active, Ready }
    string[] rows = [];
    string[]? displayed;
    readonly Dictionary<string, LoadedTexture> labels = new();
    Dictionary<long, MarkerState> markers = new();
    readonly Dictionary<long, (long checkedAt, bool visible)> visibility = new();
    LoadedTexture? activeTexture, readyTexture;
    long receivedAt;
    bool disposed;
    public double RenderOrder => 1.1;
    public int RenderRange => 48;

    public PartyRenderer(ICoreClientAPI api) { this.api = api; }

    public void Accept(Snapshot packet)
    {
        // Replace, rather than modify, the snapshot while the render loop is reading it.
        rows = (packet.Rows ?? []).Where(r => !string.IsNullOrEmpty(r) && r.Length <= 96).Take(7).ToArray();
        var updated = new Dictionary<long, MarkerState>();
        foreach (var id in (packet.Active ?? []).Take(64)) updated[id] = MarkerState.Active;
        foreach (var id in (packet.Ready ?? []).Take(64)) updated[id] = MarkerState.Ready;
        markers = updated;
        receivedAt = Environment.TickCount64;
    }

    public void Clear() { rows = []; markers = new(); visibility.Clear(); receivedAt = 0; }

    public void OnRenderFrame(float deltaTime, EnumRenderStage stage)
    {
        if (disposed || !Enabled || Environment.TickCount64 - receivedAt > 3500
            || api.World.Player?.Entity is not { } player) return;
        var names = rows;
        if (!ReferenceEquals(displayed, names))
        {
            displayed = names;
            foreach (var stale in labels.Keys.Where(k => !names.Contains(k)).ToArray())
            {
                labels[stale].Dispose();
                labels.Remove(stale);
            }
        }
        float top = api.Render.FrameHeight * .29f;
        foreach (var name in names)
        {
            if (!labels.TryGetValue(name, out var line))
                labels[name] = line = api.Gui.TextTexture.GenUnscaledTextTexture(name,
                    CairoFont.WhiteMediumText().WithFontSize(17).WithColor(new[] { .80, 1.0, .92, 1.0 }),
                    new TextBackground { FillColor = new[] { .03, .09, .11, .82 }, Padding = 6, Radius = 5, Shade = false });
            float sf = (float)RuntimeEnv.GUIScale;
            api.Render.Render2DTexture(line.TextureId, 14 * sf, top, line.Width * sf, line.Height * sf, 20);
            top += (line.Height + 3) * sf;
        }
        foreach (var pair in markers)
        {
            if (api.World.GetEntityById(pair.Key) is not HHVillager npc || !npc.Alive
                || npc.Pos.Dimension != player.Pos.Dimension
                || npc.Pos.SquareDistanceTo(player.Pos) > 48 * 48
                || npc.Properties.Client.Renderer is not EntityShapeRenderer model) continue;
            long now = Environment.TickCount64;
            if (!visibility.TryGetValue(pair.Key, out var sight) || now - sight.checkedAt >= 250)
            {
                BlockSelection? block = null;
                EntitySelection? entity = null;
                var eyes = player.Pos.XYZ.Add(player.LocalEyePos);
                var head = npc.Pos.XYZ.Add(0, Math.Max(0.25, npc.SelectionBox.Y2 * 0.9), 0);
                api.World.RayTraceForSelection(eyes, head, ref block, ref entity, null, _ => false);
                sight = (now, block == null);
                visibility[pair.Key] = sight;
            }
            if (!sight.visible) continue;
            // The nametag is drawn with its bottom edge on the "above head" point, scaled down with distance.
            // Put the marker above the nametag's real height, and above a point clear of tall hats.
            var anchor = model.getAboveHeadPosition(player);
            var screen = MatrixToolsd.Project(anchor, api.Render.PerspectiveProjectionMat,
                api.Render.PerspectiveViewMat, api.Render.FrameWidth, api.Render.FrameHeight);
            if (!double.IsFinite(screen.X) || !double.IsFinite(screen.Y) || screen.Z < 0) continue;
            var lifted = MatrixToolsd.Project(anchor.AddCopy(0, HatClearance, 0), api.Render.PerspectiveProjectionMat,
                api.Render.PerspectiveViewMat, api.Render.FrameWidth, api.Render.FrameHeight);
            LoadedTexture texture;
            if (pair.Value == MarkerState.Ready)
                texture = readyTexture ??= Texture(new[] { 0.55, 1.0, 0.35, 1.0 });
            else texture = activeTexture ??= Texture(new[] { 0.22, 0.88, 1.0, 1.0 });
            float tagScale = NameTagScale(screen.Z);
            float scale = (float)RuntimeEnv.GUIScale * Math.Max(0.7f, tagScale);
            float width = texture.Width * scale, height = texture.Height * scale;
            float x = (float)screen.X + width * .38f;
            float gap = 6 * (float)RuntimeEnv.GUIScale;
            float aboveTag = api.Render.FrameHeight - (float)screen.Y - NameTagHeight(npc) * tagScale - gap - height;
            float aboveHat = double.IsFinite(lifted.Y) && lifted.Z >= 0 ? api.Render.FrameHeight - (float)lifted.Y - height : aboveTag;
            float y = Math.Min(aboveTag, aboveHat);
            if (x + width < 0 || y + height < 0 || x > api.Render.FrameWidth || y > api.Render.FrameHeight) continue;
            api.Render.Render2DTexture(texture.TextureId, x, y, width, height, 20);
        }
        if (visibility.Count > 128)
            foreach (var id in visibility.Keys.Where(id => !markers.ContainsKey(id)).ToArray()) visibility.Remove(id);
    }

    /// <summary>World-space lift above the nametag anchor, so the marker clears tall hats at any distance.</summary>
    const double HatClearance = 0.45;
    static readonly System.Reflection.FieldInfo? NameTagTextureField =
        typeof(EntityBehaviorNameTag).GetField("nameTagTexture", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

    /// <summary>Same distance scaling the game uses for nametags (EntityBehaviorNameTag.OnRenderFrame).</summary>
    public static float NameTagScale(double depth)
    {
        float s = Math.Min(1f, 4f / Math.Max(1f, (float)depth));
        return s > 0.75f ? 0.75f + (s - 0.75f) / 2f : s;
    }

    float NameTagHeight(Vintagestory.API.Common.Entities.Entity npc)
    {
        try
        {
            if (npc.GetBehavior<EntityBehaviorNameTag>() is { } tag && NameTagTextureField?.GetValue(tag) is LoadedTexture t && t.Height > 0) return t.Height;
        }
        catch { }
        return 40 * (float)RuntimeEnv.GUIScale;
    }

    LoadedTexture Texture(double[] color) => api.Gui.TextTexture.GenUnscaledTextTexture("!",
        CairoFont.WhiteMediumText().WithFontSize(54).WithColor(color),
        new TextBackground { FillColor = new[] { 0.0, 0.0, 0.0, 0.6 }, Padding = 6, Radius = 9, Shade = false });

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        foreach (var texture in labels.Values) texture.Dispose();
        labels.Clear();
        activeTexture?.Dispose(); readyTexture?.Dispose();
        Clear();
    }
}
