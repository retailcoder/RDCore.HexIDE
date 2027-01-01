using System.Text.Json;
using HexIDE.Addins;
using NSubstitute;
using RDCore.HexIDE.Server;
using RDCore.SDK.Client;
using RDCore.SDK.Platform.Protocol;
using StreamJsonRpc;
using StreamJsonRpc.Protocol;

namespace RDCore.HexIDE.Tests;

[TestClass]
public class ConnectionChannelTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public async Task A_method_claimed_at_registration_is_answered_by_the_handler_set_later_and_refused_before_and_after()
    {
        var channel = new ConnectionChannel();
        var claimed = channel.ServerMethods[RDCorePlatformProtocol.SessionMessageBox];
        var answer = JsonDocument.Parse("""{ "result": 1 }""").RootElement;

        await RefusedAsMethodNotFound(() => claimed(null, TestContext.CancellationToken));
        using (channel.OnRequest(RDCorePlatformProtocol.SessionMessageBox, (_, _) => Task.FromResult<JsonElement?>(answer)))
        {
            Assert.AreEqual(answer, await claimed(null, TestContext.CancellationToken));
        }

        await RefusedAsMethodNotFound(() => claimed(null, TestContext.CancellationToken));
    }

    // HexIDE passes a LocalRpcException on to the server as it is; anything else it answers as an invocation error.
    private static async Task RefusedAsMethodNotFound(Func<Task> answer)
    {
        var refusal = await Assert.ThrowsExactlyAsync<LocalRpcException>(answer);
        Assert.AreEqual((int)JsonRpcErrorCode.MethodNotFound, refusal.ErrorCode);
    }

    [TestMethod]
    public void A_handler_for_a_method_that_wasn_t_claimed_is_refused_as_it_could_never_be_called()
    {
        var channel = new ConnectionChannel();

        Assert.ThrowsExactly<ArgumentException>(() =>
            channel.OnRequest("rdcore/something/else", (_, _) => Task.FromResult<JsonElement?>(null)));
    }

    // Every method of the designer the protocol has, whatever they come to be: a request that says no version is answered as an old editor's.
    [TestMethod]
    public async Task Every_request_of_the_designer_says_the_version_the_add_in_was_made_for()
    {
        var channel = new ConnectionChannel();
        var said = new List<(string Method, int? Version)>();
        var server = Substitute.For<IAddinServerConnection>();
        server.RequestAsync(default!).ReturnsForAnyArgs(call =>
        {
            var version = call.ArgAt<JsonElement?>(1) is { } sent && sent.TryGetProperty("designerVersion", out var found) ? found.GetInt32() : (int?)null;
            said.Add((call.ArgAt<string>(0), version));
            return Task.FromResult<JsonElement?>(null);
        });
        channel.Connect(server);
        var methods = typeof(RDCorePlatformProtocol).GetFields().Where(field => field.Name.StartsWith("Designer", StringComparison.Ordinal))
            .Select(field => (string)field.GetRawConstantValue()!)
            // The capability's name is one of these constants too, and isn't a method.
            .Where(value => value.Contains('/')).ToList();
        var parameters = JsonDocument.Parse("""{ "text": "<Form/>" }""").RootElement;

        foreach (var method in methods)
        {
            await channel.SendRequestAsync(method, parameters, TestContext.CancellationToken);
        }

        await channel.SendRequestAsync(RDCorePlatformProtocol.SessionStatus, parameters, TestContext.CancellationToken);

        Assert.Contains(RDCorePlatformProtocol.DesignerProperties, methods);
        CollectionAssert.AreEqual(
            methods.Select(method => (method, (int?)DesignerServerCapability.Format)).Append((RDCorePlatformProtocol.SessionStatus, null)).ToList(),
            said);
    }

    [TestMethod]
    public async Task Nothing_is_sent_before_the_server_is_connected()
    {
        var channel = new ConnectionChannel();

        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            channel.SendRequestAsync(RDCorePlatformProtocol.SessionStatus, null, TestContext.CancellationToken));
    }
}
