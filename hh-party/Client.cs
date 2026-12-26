using Vintagestory.API.Client;
namespace ProsperCraft.HHParty;

public sealed partial class PartySystem
{
    ICoreClientAPI? client;
    PartyRenderer? renderer;
    public override void StartClientSide(ICoreClientAPI api)
    {
        client = api;
        renderer = new PartyRenderer(api);
        api.Network.GetChannel(Channel).SetMessageHandler<Snapshot>(data => renderer?.Accept(data));
        api.Event.RegisterRenderer(renderer, EnumRenderStage.Ortho, Channel);
        api.Event.LeaveWorld += Clear;
        api.ChatCommands.Create("partyhud").WithDescription("Toggle your party roster and shared markers")
            .HandleWith(_ =>
            {
                renderer.Enabled = !renderer.Enabled;
                return Vintagestory.API.Common.TextCommandResult.Success(renderer.Enabled ? "Party display on." : "Party display off.");
            });
    }
    void Clear() => renderer?.Clear();
    void StopDisplay()
    {
        if (client != null && renderer != null)
        {
            client.Event.LeaveWorld -= Clear;
            client.Event.UnregisterRenderer(renderer, EnumRenderStage.Ortho);
            renderer.Dispose();
        }
    }
}
