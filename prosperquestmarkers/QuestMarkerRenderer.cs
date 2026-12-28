using HearthAndHold.Villages;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace ProsperQuestMarkers;

public sealed class QuestMarkerRenderer : IRenderer
{
    readonly ICoreClientAPI api;
    readonly ClientOptions options;
    Dictionary<long, MarkerState> markers = new();
    readonly Dictionary<long, (long checkedAt, bool visible)> visibility = new();
    LoadedTexture? activeTexture, readyTexture;
    long receivedAt;
    bool disposed;
    public double RenderOrder => 1.1;
    public int RenderRange => (int)QuestMarkersSystem.Range;

    public QuestMarkerRenderer(ICoreClientAPI api, ClientOptions options) { this.api = api; this.options = options; }

    public void Accept(MarkerPacket packet)
    {
        // Replace, rather than modify, the snapshot while the render loop is reading it.
        markers = packet.ValidMarkers();
        receivedAt = Environment.TickCount64;
    }

    /// <summary>The last snapshot from the server, or nothing if it is off or out of date.</summary>
    public IReadOnlyDictionary<long, MarkerState> Current => disposed || !options.Enabled || Environment.TickCount64 - receivedAt > 12000 ? Nothing : markers;
    static readonly Dictionary<long, MarkerState> Nothing = new();

    /// <summary>Gold for a hand-in, yellow for a quest that is still open.</summary>
    public static double[] Color(MarkerState state) => state == MarkerState.Ready ? new[] {1.0, 0.78, 0.12, 1.0} : new[] {1.0, 0.92, 0.15, 1.0};

    public void Clear() { markers = new(); visibility.Clear(); receivedAt = 0; }

    public void OnRenderFrame(float deltaTime, EnumRenderStage stage)
    {
        if (api.World.Player?.Entity is not { } player) return;
        foreach (var pair in Current)
        {
            if (api.World.GetEntityById(pair.Key) is not HHVillager npc || !npc.Alive
                || npc.Pos.Dimension != player.Pos.Dimension
                || npc.Pos.SquareDistanceTo(player.Pos) > QuestMarkersSystem.Range * QuestMarkersSystem.Range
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
                texture = readyTexture ??= Texture(Color(MarkerState.Ready));
            else texture = activeTexture ??= Texture(Color(MarkerState.Active));
            float tagScale = NameTagScale(screen.Z);
            float scale = (float)RuntimeEnv.GUIScale * Math.Max(0.7f, tagScale);
            float width = texture.Width * scale, height = texture.Height * scale;
            float x = (float)screen.X - width / 2;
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

    LoadedTexture Texture(double[] color) => api.Gui.TextTexture.GenUnscaledTextTexture("?",
        CairoFont.WhiteMediumText().WithFontSize(54).WithColor(color),
        new TextBackground { FillColor = new[] {0.0, 0.0, 0.0, 0.6}, Padding = 6, Radius = 9, Shade = false });

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        activeTexture?.Dispose(); readyTexture?.Dispose();
        Clear();
    }
}
