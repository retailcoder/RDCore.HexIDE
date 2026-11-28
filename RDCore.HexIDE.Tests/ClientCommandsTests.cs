using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using HexIDE.Addins;
using HexIDE.Lsp.Messages;
using LspRange = HexIDE.Lsp.Messages.Range;
using NSubstitute;
using RDCore.HexIDE.Resources;
using RDCore.HexIDE.Server;
using RDCore.SDK.Semantics.Refactoring;

namespace RDCore.HexIDE.Tests;

[TestClass]
public sealed class ClientCommandsTests
{
    private const string Uri = "file:///C:/Ledger/Module1.bas";

    private readonly IAddinServerConnection connection = Substitute.For<IAddinServerConnection>();

    public TestContext TestContext { get; set; } = null!;

    private ClientCommands Commands(bool connected = true) => new(() => connected ? connection : null);

    // The arguments as the language server sends them, read back from their JSON.
    private static JsonElement[] Arguments(string json) => JsonDocument.Parse(json).RootElement.EnumerateArray().ToArray();

    private Task Run(string command, string arguments, bool connected = true) =>
        Commands(connected).Handlers[command](Arguments(arguments), TestContext.CancellationToken);

    // What RDCore.SDK finds wrong with the arguments, which the refusal writes to the trace log.
    private static string SdkFailure(string command, JsonElement[]? arguments)
    {
        var failure = command switch
        {
            RefactoringCommands.Rename => RenameCommandArguments.TryRead(arguments, out _, out var renameFailure) ? null : renameFailure,
            RefactoringCommands.GoToLocation => GoToLocationCommandArguments.TryRead(arguments, out _, out var locationFailure) ? null : locationFailure,
            RefactoringCommands.ShowReferences =>
                ShowReferencesCommandArguments.TryRead(arguments, out _, out var referencesFailure) ? null : referencesFailure,
            _ => throw new AssertFailedException($"no reader for {command}"),
        };
        Assert.IsFalse(string.IsNullOrWhiteSpace(failure), "RDCore.SDK reads the arguments, or doesn't say what is wrong");
        return failure!;
    }

    // The refusal of a command, and what was written to the trace log while it ran (other tests' lines among them).
    private static async Task<(AddinCommandException Failure, string[] Traced)> Refusal(Func<Task> command)
    {
        var listener = new CapturingListener();
        Trace.Listeners.Add(listener);
        try
        {
            var failure = await Assert.ThrowsExactlyAsync<AddinCommandException>(command);
            return (failure, listener.Lines.ToArray());
        }
        finally
        {
            Trace.Listeners.Remove(listener);
        }
    }

    private sealed class CapturingListener : TraceListener
    {
        public ConcurrentQueue<string> Lines { get; } = new();

        public override void TraceEvent(TraceEventCache? eventCache, string source, TraceEventType eventType, int id, string? message) =>
            Lines.Enqueue(message ?? string.Empty);

        public override void TraceEvent(TraceEventCache? eventCache, string source, TraceEventType eventType, int id, string? format, params object?[]? args) =>
            Lines.Enqueue(args is null ? format ?? string.Empty : string.Format(CultureInfo.InvariantCulture, format ?? string.Empty, args));

        public override void Write(string? message) { }

        public override void WriteLine(string? message) => Lines.Enqueue(message ?? string.Empty);
    }

    [TestMethod]
    public void The_add_in_claims_RDCore_s_three_client_commands_under_its_prefix()
    {
        var claimed = Commands().Handlers.Keys.ToArray();

        CollectionAssert.AreEquivalent(new[] { RefactoringCommands.Rename, RefactoringCommands.GoToLocation, RefactoringCommands.ShowReferences }, claimed);
        Assert.IsTrue(claimed.All(name => name.StartsWith(ClientCommands.Prefix, StringComparison.Ordinal) && name.Length > ClientCommands.Prefix.Length),
            "HexIDE refuses a command that isn't under the prefix");
    }

    [TestMethod]
    public async Task Rename_starts_HexIDE_s_rename_at_the_position_of_the_document_it_names()
    {
        connection.StartRenameAsync(default!, default!, default).ReturnsForAnyArgs(true);

        await Run(RefactoringCommands.Rename, $$"""["{{Uri}}", { "line": 4, "character": 12 }]""");

        await connection.Received(1).StartRenameAsync(Uri, new Position(4, 12), Arg.Any<CancellationToken>());
    }

    [TestMethod]
    public async Task A_rename_HexIDE_can_t_start_says_so()
    {
        connection.StartRenameAsync(default!, default!, default).ReturnsForAnyArgs(false);

        var failure = await Assert.ThrowsExactlyAsync<AddinCommandException>(
            () => Run(RefactoringCommands.Rename, $$"""["{{Uri}}", { "line": 400, "character": 0 }]"""));

        Assert.AreEqual(Strings.RenameNotStarted, failure.Message);
    }

    [TestMethod]
    public async Task Go_to_location_selects_the_range_in_the_document_it_names()
    {
        connection.GoToLocationAsync(default!, default!, default).ReturnsForAnyArgs(true);

        await Run(RefactoringCommands.GoToLocation, $$"""["{{Uri}}", { "start": { "line": 9, "character": 4 }, "end": { "line": 11, "character": 7 } }]""");

        await connection.Received(1).GoToLocationAsync(Uri, new LspRange(new Position(9, 4), new Position(11, 7)), Arg.Any<CancellationToken>());
    }

    [TestMethod]
    public async Task A_location_HexIDE_can_t_go_to_says_so()
    {
        connection.GoToLocationAsync(default!, default!, default).ReturnsForAnyArgs(false);

        var failure = await Assert.ThrowsExactlyAsync<AddinCommandException>(() => Run(RefactoringCommands.GoToLocation,
            $$"""["{{Uri}}", { "start": { "line": 400, "character": 0 }, "end": { "line": 400, "character": 4 } }]"""));

        Assert.AreEqual(Strings.LocationNotShown, failure.Message);
    }

    [TestMethod]
    public async Task Show_references_shows_the_locations_it_is_given_in_Find_References()
    {
        await Run(RefactoringCommands.ShowReferences, $$"""
            ["{{Uri}}", { "line": 4, "character": 12 },
             [{ "uri": "{{Uri}}", "range": { "start": { "line": 9, "character": 4 }, "end": { "line": 9, "character": 8 } } },
              { "uri": "file:///C:/Ledger/Shapes.cls", "range": { "start": { "line": 2, "character": 0 }, "end": { "line": 2, "character": 4 } } }]]
            """);

        await connection.Received(1).ShowReferencesAsync(
            Arg.Is<IReadOnlyList<Location>>(locations => locations.SequenceEqual(new[]
            {
                new Location(Uri, new LspRange(new Position(9, 4), new Position(9, 8))),
                new Location("file:///C:/Ledger/Shapes.cls", new LspRange(new Position(2, 0), new Position(2, 4))),
            })),
            Arg.Any<CancellationToken>());
    }

    [TestMethod]
    public async Task No_references_shows_an_empty_Find_References()
    {
        await Run(RefactoringCommands.ShowReferences, $$"""["{{Uri}}", { "line": 4, "character": 12 }, []]""");

        await connection.Received(1).ShowReferencesAsync(Arg.Is<IReadOnlyList<Location>>(locations => locations.Count == 0), Arg.Any<CancellationToken>());
    }

    [TestMethod]
    [DataRow(RefactoringCommands.Rename, "[]", DisplayName = "rename: none")]
    [DataRow(RefactoringCommands.Rename, $$"""["{{Uri}}"]""", DisplayName = "rename: no position")]
    [DataRow(RefactoringCommands.Rename, """[42, { "line": 4, "character": 12 }]""", DisplayName = "rename: a uri that isn't a string")]
    [DataRow(RefactoringCommands.Rename, $$"""["{{Uri}}", { "line": 4 }]""", DisplayName = "rename: a position without its character")]
    [DataRow(RefactoringCommands.ShowReferences, $$"""["{{Uri}}", { "line": 4, "character": 12 }]""", DisplayName = "references: no locations")]
    [DataRow(RefactoringCommands.ShowReferences, $$"""["{{Uri}}", { "line": 4, "character": 12 }, { }]""", DisplayName = "references: not an array")]
    [DataRow(RefactoringCommands.ShowReferences, $$"""["{{Uri}}", { "line": 4, "character": 12 }, [{ "uri": "{{Uri}}" }]]""", DisplayName = "references: a location without its range")]
    [DataRow(RefactoringCommands.Rename, """[null, { "line": 4, "character": 12 }]""", DisplayName = "rename: a null uri")]
    [DataRow(RefactoringCommands.ShowReferences, $$"""["{{Uri}}", { "line": 4, "character": 12 }, [null]]""", DisplayName = "references: a null location")]
    [DataRow(RefactoringCommands.GoToLocation, "[]", DisplayName = "location: none")]
    [DataRow(RefactoringCommands.GoToLocation, $$"""["{{Uri}}"]""", DisplayName = "location: no range")]
    [DataRow(RefactoringCommands.GoToLocation, """[42, { "start": { "line": 9, "character": 4 }, "end": { "line": 9, "character": 8 } }]""",
        DisplayName = "location: a uri that isn't a string")]
    [DataRow(RefactoringCommands.GoToLocation, $$"""["{{Uri}}", { "line": 9, "character": 4 }]""", DisplayName = "location: a position, not a range")]
    [DataRow(RefactoringCommands.GoToLocation, $$"""["{{Uri}}", { "start": { "line": 9, "character": 4 } }]""",
        DisplayName = "location: a range without its end")]
    public async Task Arguments_the_command_doesn_t_take_are_refused_and_HexIDE_is_asked_nothing(string command, string arguments)
    {
        var (failure, traced) = await Refusal(() => Run(command, arguments));

        Assert.AreEqual(Strings.CommandArgumentsUnreadable(command), failure.Message);
        CollectionAssert.Contains(traced, $"RDCore for HexIDE: {SdkFailure(command, Arguments(arguments))}");
        await connection.DidNotReceiveWithAnyArgs().StartRenameAsync(default!, default!, default);
        await connection.DidNotReceiveWithAnyArgs().GoToLocationAsync(default!, default!, default);
        await connection.DidNotReceiveWithAnyArgs().ShowReferencesAsync(default!, default);
    }

    [TestMethod]
    public async Task No_arguments_at_all_are_refused_too()
    {
        var (failure, traced) = await Refusal(() => Commands().Handlers[RefactoringCommands.Rename](null, TestContext.CancellationToken));

        Assert.AreEqual(Strings.CommandArgumentsUnreadable(RefactoringCommands.Rename), failure.Message);
        CollectionAssert.Contains(traced, $"RDCore for HexIDE: {SdkFailure(RefactoringCommands.Rename, null)}");
    }

    [TestMethod]
    [DataRow(RefactoringCommands.Rename, $$"""["{{Uri}}", { "line": 4, "character": 12 }]""")]
    [DataRow(RefactoringCommands.ShowReferences, $$"""["{{Uri}}", { "line": 4, "character": 12 }, []]""")]
    [DataRow(RefactoringCommands.GoToLocation, $$"""["{{Uri}}", { "start": { "line": 9, "character": 4 }, "end": { "line": 9, "character": 8 } }]""")]
    public async Task A_command_after_the_server_was_taken_out_says_so(string command, string arguments)
    {
        var failure = await Assert.ThrowsExactlyAsync<AddinCommandException>(() => Run(command, arguments, connected: false));

        Assert.AreEqual(Strings.ServerNotConnected, failure.Message);
    }

    [TestMethod]
    public void The_messages_are_in_English_and_in_French()
    {
        var before = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-CA");
            Assert.AreEqual("RDCore sent rdcore.rename with arguments it doesn't take.", Strings.CommandArgumentsUnreadable("rdcore.rename"));
            var english = (Strings.RenameNotStarted, Strings.LocationNotShown, Strings.ServerNotConnected);

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("fr-CA");
            Assert.AreEqual("RDCore a envoyé rdcore.rename avec des arguments que cette commande ne prend pas.", Strings.CommandArgumentsUnreadable("rdcore.rename"));
            Assert.AreNotEqual(english.RenameNotStarted, Strings.RenameNotStarted);
            Assert.AreNotEqual(english.LocationNotShown, Strings.LocationNotShown);
            Assert.AreNotEqual(english.ServerNotConnected, Strings.ServerNotConnected);
        }
        finally
        {
            CultureInfo.CurrentUICulture = before;
        }
    }
}
