using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using HexIDE.Addins;
using RDCore.SDK.Client;
using RDCore.SDK.Platform.Protocol;
using RDCore.UnitTesting.Protocol;
using StreamJsonRpc;
using StreamJsonRpc.Protocol;

namespace RDCore.HexIDE.Server;

/// <summary>
/// RDCore's client protocol over HexIDE's own connection to the language server: requests and notifications go out through
/// the add-in's channel on it, and the server's requests to the client come back through the methods the add-in claimed.
/// </summary>
/// <remarks>
/// HexIDE takes the methods an add-in answers when it registers the server, while RDCore's client sets its handlers once it
/// is connected. So every server-to-client method the protocol has is claimed up front (<see cref="ServerMethods"/>) and
/// answered by whichever handler is set by then, or refused while none is, as a method the client doesn't have
/// (<c>MethodNotFound</c>, -32601), which HexIDE passes on as it is.
/// </remarks>
internal sealed class ConnectionChannel : IRDCorePlatformChannel
{
    /// <summary>
    /// The server-to-client requests and notifications RDCore's protocol has, and the unit testing extension's results, which the
    /// language server relays (<see cref="TestRequests.Result"/>).
    /// </summary>
    public static readonly IReadOnlyList<string> ServerToClient =
    [
        RDCorePlatformProtocol.SessionMessageBox,
        RDCorePlatformProtocol.SessionInputBox,
        RDCorePlatformProtocol.RubberduckIndenterSettings,
        RDCorePlatformProtocol.RubberduckIndenterSettingsApply,
        RDCorePlatformProtocol.ListSettingValue,
        TestRequests.Result,
    ];

    /// <summary>
    /// The version of the designer the add-in was made for, which every request of the designer says: a language server answers a request that says none
    /// as it answers an older editor, without the editors of the items of a list and of the sides a control holds on to. The add-in shows no panel without
    /// a name, so it doesn't say <see cref="DesignerServerCapability.Layout"/>.
    /// </summary>
    public const int DesignerVersion = DesignerServerCapability.Format;

    // What the method of each of the designer's requests starts with, those to come too.
    private const string Designer = "rdcore/designer/";

    private readonly ConcurrentDictionary<string, Func<JsonElement?, CancellationToken, Task<JsonElement?>>> handlers = new();
    private IAddinServerConnection? connection;

    /// <summary>The methods to claim when the server is registered, each answered by the handler set for it.</summary>
    public IReadOnlyDictionary<string, AddinServerMethod> ServerMethods => ServerToClient.ToDictionary(
        method => method,
        method => (AddinServerMethod)((parameters, token) => handlers.TryGetValue(method, out var handler)
            ? handler(parameters, token)
            : throw new LocalRpcException($"Nothing in RDCore for HexIDE answers {method} yet.")
            {
                ErrorCode = (int)JsonRpcErrorCode.MethodNotFound,
            }));

    /// <summary>The connection of the server's current process: a restart is a new one.</summary>
    public void Connect(IAddinServerConnection current) => connection = current;

    /// <inheritdoc/>
    public Task<JsonElement?> SendRequestAsync(string method, JsonElement? parameters, CancellationToken token) =>
        Connected.RequestAsync(method, method.StartsWith(Designer, StringComparison.Ordinal) ? SaysVersion(parameters) : parameters,
            Timeout.InfiniteTimeSpan, token);

    /// <inheritdoc/>
    public Task SendNotificationAsync(string method, JsonElement? parameters, CancellationToken token) =>
        Connected.NotifyAsync(method, parameters, token);

    /// <inheritdoc/>
    public IDisposable OnRequest(string method, Func<JsonElement?, CancellationToken, Task<JsonElement?>> handler)
    {
        if (!ServerToClient.Contains(method))
        {
            throw new ArgumentException($"{method} isn't a server-to-client method this channel claims.", nameof(method));
        }

        handlers[method] = handler;
        return new Release(() => handlers.TryRemove(new KeyValuePair<string, Func<JsonElement?, CancellationToken, Task<JsonElement?>>>(method, handler)));
    }

    /// <inheritdoc/>
    public IDisposable OnNotification(string method, Func<JsonElement?, CancellationToken, Task> handler) =>
        OnRequest(method, async (parameters, token) =>
        {
            await handler(parameters, token);
            return null;
        });

    // Said here, on the way out, and not by each caller, so that a new request can't leave it out.
    private static JsonElement SaysVersion(JsonElement? parameters)
    {
        var said = parameters is { } given ? JsonObject.Create(given)! : [];
        said[JsonNamingPolicy.CamelCase.ConvertName(nameof(DesignerShowParams.DesignerVersion))] = DesignerVersion;
        return JsonSerializer.SerializeToElement(said, RDCorePlatformJson.Options);
    }

    private IAddinServerConnection Connected =>
        connection ?? throw new InvalidOperationException("RDCore's language server isn't connected.");

    private sealed class Release(Action release) : IDisposable
    {
        public void Dispose() => release();
    }
}
