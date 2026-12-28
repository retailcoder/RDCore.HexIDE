using System.Text.Json;
using RDCore.SDK.Client;
using RDCore.SDK.Platform.Protocol;

namespace RDCore.HexIDE.Designer;

/// <summary>
/// The form designer's requests (<see cref="RDCorePlatformProtocol.DesignerShow"/> and the others) over the add-in's channel to the language
/// server.
/// </summary>
/// <remarks>
/// HexIDE doesn't give an add-in the server's answer to <c>initialize</c>, where <see cref="DesignerServerCapability"/> is. A server says what it
/// can do by the methods it has: one that doesn't know <see cref="RDCorePlatformProtocol.DesignerShow"/> has no designer, and one that doesn't
/// know <see cref="RDCorePlatformProtocol.DesignerToolbox"/> shows forms only.
/// </remarks>
/// <param name="channel">The add-in's channel to the language server.</param>
internal sealed class DesignerClient(IRDCorePlatformChannel channel)
{
    // The server refuses a request that has no parameters at all.
    private static readonly JsonElement NoParameters = JsonElement.Parse("{}");

    /// <summary>The picture of a form and the places of its controls.</summary>
    /// <param name="document">The form's document.</param>
    /// <param name="scale">The scale to draw at.</param>
    /// <param name="pages">The pages the user chose to look at.</param>
    /// <param name="token">Cancels the request.</param>
    public Task<DesignerShowResult> ShowAsync(FormDocument document, double scale, IReadOnlyList<DesignerPage> pages, CancellationToken token) =>
        channel.SendRequestAsync<DesignerShowParams, DesignerShowResult>(RDCorePlatformProtocol.DesignerShow,
            new DesignerShowParams { Uri = new Uri(document.Path), Text = document.Text, Scale = scale, Pages = pages }, token);

    /// <summary>The properties of controls, or of the form when none is given.</summary>
    /// <param name="document">The form's document.</param>
    /// <param name="controls">The controls.</param>
    /// <param name="token">Cancels the request.</param>
    public Task<DesignerPropertiesResult> PropertiesAsync(FormDocument document, IReadOnlyList<DesignerControlName> controls, CancellationToken token) =>
        channel.SendRequestAsync<DesignerPropertiesParams, DesignerPropertiesResult>(RDCorePlatformProtocol.DesignerProperties,
            new DesignerPropertiesParams { Uri = new Uri(document.Path), Text = document.Text, Controls = controls }, token);

    /// <summary>The controls that can be added.</summary>
    /// <param name="token">Cancels the request.</param>
    public async Task<IReadOnlyList<DesignerClass>> ToolboxAsync(CancellationToken token) =>
        (await channel.SendRequestAsync(RDCorePlatformProtocol.DesignerToolbox, NoParameters, token))?
            .Deserialize<DesignerToolboxResult>(RDCorePlatformJson.Options)?.Classes ?? throw new JsonException("No toolbox.");

    /// <summary>The edits of the document that make a change of the form.</summary>
    /// <param name="document">The form's document.</param>
    /// <param name="action">The change.</param>
    /// <param name="token">Cancels the request.</param>
    public Task<DesignerEditResult> EditAsync(FormDocument document, DesignerAction action, CancellationToken token) =>
        channel.SendRequestAsync<DesignerEditParams, DesignerEditResult>(RDCorePlatformProtocol.DesignerEdit,
            new DesignerEditParams { Uri = new Uri(document.Path), Text = document.Text, Action = action }, token);

    /// <summary>The procedure that handles the default event of a control, or of the form.</summary>
    /// <param name="document">The form's document.</param>
    /// <param name="control">The control; null for the form.</param>
    /// <param name="token">Cancels the request.</param>
    public Task<DesignerHandlerResult> HandlerAsync(FormDocument document, DesignerControlName? control, CancellationToken token) =>
        channel.SendRequestAsync<DesignerHandlerParams, DesignerHandlerResult>(RDCorePlatformProtocol.DesignerHandler,
            new DesignerHandlerParams { Uri = new Uri(document.Path), Text = document.Text, Control = control }, token);
}
