using System.Text;
using HearthAndHold.Villages;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace ProsperQuestMarkers;

/// <summary>Draws the same personal markers on the minimap and the world map, which share their layers.</summary>
public sealed class QuestMarkerMapLayer : MapLayer
{
    public const string Code = "questmarkers";
    const float FontSize = 20, HoverRadius = 11;
    readonly ICoreClientAPI? capi;
    readonly Matrixf matrix = new();
    readonly Dictionary<MarkerState, LoadedTexture> textures = new();
    MeshRef? quad;
    float textureScale;
    Vec2f view = new();
    bool failed;

    public QuestMarkerMapLayer(ICoreAPI api, IWorldMapManager mapSink) : base(api, mapSink) => capi = api as ICoreClientAPI;

    public override string Title => "Quest markers";
    public override string LayerGroupCode => Code;
    public override EnumMapAppSide DataSide => EnumMapAppSide.Client;
    public override bool RequireChunkLoaded => false;

    IEnumerable<(HHVillager npc, MarkerState state)> Visible()
    {
        if (capi?.World.Player?.Entity is not { } player) yield break;
        var markers = capi.ModLoader.GetModSystem<QuestMarkersSystem>()?.CurrentMarkers;
        if (markers == null) yield break;
        // Hand-ins last, so they are drawn on top where villagers stand close together.
        foreach (var pair in markers.OrderBy(m => m.Value))
            if (capi.World.GetEntityById(pair.Key) is HHVillager npc && npc.Alive && npc.Pos.Dimension == player.Pos.Dimension)
                yield return (npc, pair.Value);
    }

    public override void Render(GuiElementMap map, float dt)
    {
        if (!Active || failed || capi == null) return;
        try { Draw(map); }
        catch (Exception e) { Fail(e); }
    }

    /// <summary>A map marker is never worth a crash: after an error the map goes on without them.</summary>
    void Fail(Exception e)
    {
        failed = true;
        capi?.Logger.Error("[QuestMarkers] Map markers switched off until you rejoin: {0}", e);
    }

    void Draw(GuiElementMap map)
    {
        foreach (var (npc, state) in Visible())
        {
            map.TranslateWorldPosToViewPos(npc.Pos.XYZ, ref view);
            if (!MarkerRules.OnMap(view.X, view.Y, map.Bounds.InnerWidth, map.Bounds.InnerHeight)) continue;
            var texture = Texture(state);
            quad ??= capi!.Render.UploadMesh(QuadMeshUtil.GetQuad());
            capi!.Render.GlToggleBlend(true);
            var shader = capi!.Render.GetEngineShader(EnumShaderProgram.Gui);
            shader.Uniform("rgbaIn", ColorUtil.WhiteArgbVec);
            shader.Uniform("applyColor", 0);
            shader.Uniform("extraGlow", 0);
            shader.Uniform("noTexture", 0f);
            shader.BindTexture2D("tex2d", texture.TextureId, 0);
            matrix.Set(capi.Render.CurrentModelviewMatrix)
                .Translate((float)map.Bounds.renderX + view.X, (float)map.Bounds.renderY + view.Y, 61f)
                .Scale(texture.Width, texture.Height, 0f).Scale(0.5f, 0.5f, 0f);
            shader.UniformMatrix("projectionMatrix", capi.Render.CurrentProjectionMatrix);
            shader.UniformMatrix("modelViewMatrix", matrix.Values);
            capi.Render.RenderMesh(quad);
        }
    }

    public override void OnMouseMoveClient(MouseEvent args, GuiElementMap map, StringBuilder hoverText)
    {
        if (!Active || failed || capi == null) return;
        double radius = HoverRadius * RuntimeEnv.GUIScale;
        var at = new Vec2f();
        foreach (var (npc, state) in Visible())
        {
            map.TranslateWorldPosToViewPos(npc.Pos.XYZ, ref at);
            if (Math.Abs(args.X - map.Bounds.renderX - at.X) < radius && Math.Abs(args.Y - map.Bounds.renderY - at.Y) < radius)
                hoverText.AppendLine(Lang.Get(state == MarkerState.Ready ? "prosperquestmarkers:map-ready" : "prosperquestmarkers:map-active", npc.GetName()));
        }
    }

    LoadedTexture Texture(MarkerState state)
    {
        float scale = RuntimeEnv.GUIScale;
        if (scale != textureScale) { DisposeTextures(); textureScale = scale; }
        if (textures.TryGetValue(state, out var texture)) return texture;
        return textures[state] = capi!.Gui.TextTexture.GenUnscaledTextTexture("?",
            CairoFont.WhiteMediumText().WithFontSize(FontSize * scale).WithColor(QuestMarkerRenderer.Color(state)),
            new TextBackground { FillColor = new[] {0.0, 0.0, 0.0, 0.75}, Padding = (int)Math.Ceiling(3 * scale), Radius = 6 * scale, Shade = false });
    }

    void DisposeTextures()
    {
        foreach (var texture in textures.Values) texture.Dispose();
        textures.Clear();
    }

    public override void Dispose()
    {
        DisposeTextures();
        quad?.Dispose();
        quad = null;
    }
}
