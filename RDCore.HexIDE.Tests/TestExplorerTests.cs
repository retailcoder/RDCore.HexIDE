using System.Text.Json;
using HexIDE.Addins;
using RDCore.HexIDE.Resources;
using RDCore.HexIDE.Server;
using RDCore.HexIDE.Testing;
using RDCore.UnitTesting.Protocol;

namespace RDCore.HexIDE.Tests;

/// <summary>
/// The Test Explorer against a language server that answers the test protocol as RDCore's relays the unit testing extension: discovery
/// answers the tree, and a run sends each result through the method the add-in claimed (<see cref="TestRequests.Result"/>) before its
/// summary.
/// </summary>
[TestClass]
public sealed class TestExplorerTests
{
    private const string Project = "file:///c:/work/Tests.rdproj";
    private const string MathTests = "file:///c:/work/MathTests.bas";
    private const string Calculator = "file:///c:/work/Calculator.bas";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly ConnectionChannel channel = new();
    private readonly FakeServer server;

    public TestExplorerTests()
    {
        server = new FakeServer(channel);
        channel.Connect(server);
    }

    public TestContext TestContext { get; set; } = null!;

    // Adds passes, Divides fails in Calculator, Names has two rows that pass, Later is ignored.
    private static TestDiscoveryResult Discovery => new()
    {
        Projects =
        [
            new TestProjectInfo
            {
                Name = "Tests",
                ProjectFile = Project,
                Modules =
                [
                    new TestModuleInfo
                    {
                        Name = "MathTests",
                        Uri = MathTests,
                        Tests =
                        [
                            new TestInfo { Name = "Adds", Range = new TestRange { StartLine = 3, StartCharacter = 11, EndLine = 3, EndCharacter = 15 } },
                            new TestInfo { Name = "Divides", Category = "Math", Range = new TestRange { StartLine = 7, StartCharacter = 11 } },
                            new TestInfo
                            {
                                Name = "Names",
                                Range = new TestRange { StartLine = 12, StartCharacter = 11 },
                                Rows = [new TestRowInfo { Row = 0, DisplayName = "Names(1)" }, new TestRowInfo { Row = 1, DisplayName = "Names(2)" }],
                            },
                            new TestInfo { Name = "Later", IsIgnored = true, Range = new TestRange { StartLine = 16, StartCharacter = 11 } },
                        ],
                    },
                ],
            },
        ],
    };

    private static TestResultParams Result(string test, TestOutcome outcome, int? row = null, string? display = null) => new()
    {
        ProjectFile = Project,
        Module = "MathTests",
        ModuleUri = MathTests,
        Test = test,
        Row = row,
        DisplayName = display ?? test,
        Outcome = outcome,
        Failure = outcome is TestOutcome.Failed ? FailureKind.Assert : FailureKind.None,
        Message = outcome is TestOutcome.Failed ? "expected 3, actual 4" : null,
        Location = outcome is TestOutcome.Failed ? new TestLocation { Module = "Calculator", Uri = Calculator, Line = 9 } : null,
        DurationMilliseconds = 2,
    };

    // each test of Discovery, as the extension runs them in order.
    private static readonly TestResultParams[] Everything =
    [
        Result("Adds", TestOutcome.Passed),
        Result("Divides", TestOutcome.Failed),
        Result("Names", TestOutcome.Passed, 0, "Names(1)"),
        Result("Names", TestOutcome.Passed, 1, "Names(2)"),
        Result("Later", TestOutcome.Ignored),
    ];

    // the explorer of one connection, which has one client of the test protocol.
    private TestExplorerViewModel Explorer()
    {
        var tests = new TestClient(channel);
        return new(() => tests, change => change());
    }

    private static TestNode Node(TestExplorerViewModel explorer, string name) =>
        explorer.Projects.SelectMany(project => project.All()).Single(node => node.Name == name);

    [TestMethod]
    public async Task Run_all_finds_the_tests_and_shows_each_result_and_the_summary()
    {
        server.Results = _ => Everything;
        var explorer = Explorer();

        await explorer.RunAllAsync();

        Assert.IsEmpty(server.Runs.Single().Tests, "every test of the workspace is an empty selection");
        Assert.AreEqual(TestOutcome.Passed, Node(explorer, "Adds").Outcome);
        var divides = Node(explorer, "Divides");
        Assert.AreEqual((TestOutcome.Failed, "expected 3, actual 4", 9), (divides.Outcome, divides.Message, divides.Location!.Line));
        Assert.AreEqual(TestOutcome.Passed, Node(explorer, "Names(2)").Outcome);
        Assert.AreEqual(TestOutcome.Passed, Node(explorer, "Names").Outcome, "a test with rows has its outcome from them");
        Assert.AreEqual(TestOutcome.Ignored, Node(explorer, "Later").Outcome);
        Assert.AreEqual(TestOutcome.Failed, Node(explorer, "MathTests").Outcome, "a module failed when a test of it failed");
        Assert.IsFalse(explorer.Projects.SelectMany(project => project.All()).Any(node => node.IsRunning));
        Assert.AreEqual(Strings.TestsRan(3, 1, 0, 1), explorer.Status);
    }

    [TestMethod]
    public async Task A_run_ends_once_each_result_its_summary_counts_has_come_even_after_the_answer()
    {
        var late = Everything[^1];
        server.Results = _ => Everything[..^1];
        server.ResultCount = Everything.Length;
        using var tests = new TestClient(channel);
        var given = new List<TestResultParams>();

        var run = tests.RunAsync([], given.Add, TestContext.CancellationToken);

        Assert.IsFalse(run.IsCompleted, "the summary counts a result that has not come yet");
        await server.SendAsync(late, server.Runs.Single().RunId, TestContext.CancellationToken);
        var summary = await run;
        Assert.AreEqual(Everything.Length, summary.ResultCount);
        CollectionAssert.AreEqual(Everything.Select(result => result.DisplayName).ToArray(), given.Select(result => result.DisplayName).ToArray());
    }

    [TestMethod]
    public async Task A_picked_row_runs_alone_and_the_others_keep_their_results()
    {
        server.Results = _ => Everything;
        var explorer = Explorer();
        await explorer.RunAllAsync();
        server.Results = _ => [Result("Names", TestOutcome.Failed, 1, "Names(2)")];

        await explorer.RunAsync([Node(explorer, "Names(2)")]);

        var selected = server.Runs[^1].Tests.Single();
        Assert.AreEqual((Project, "MathTests", "Names", (int?)1), (selected.ProjectFile, selected.Module, selected.Test, selected.Row));
        Assert.AreEqual(TestOutcome.Failed, Node(explorer, "Names(2)").Outcome);
        Assert.AreEqual(TestOutcome.Passed, Node(explorer, "Names(1)").Outcome);
        Assert.AreEqual(TestOutcome.Passed, Node(explorer, "Adds").Outcome);
    }

    [TestMethod]
    public async Task Run_failed_runs_the_tests_whose_last_run_failed()
    {
        server.Results = _ => Everything;
        var explorer = Explorer();
        await explorer.RunAllAsync();
        server.Results = _ => [Result("Divides", TestOutcome.Passed)];

        await explorer.RunFailedAsync();

        Assert.AreEqual("Divides", server.Runs[^1].Tests.Single().Test);
        Assert.AreEqual(TestOutcome.Passed, Node(explorer, "MathTests").Outcome);
    }

    [TestMethod]
    public async Task Finding_the_tests_again_keeps_the_results_of_the_ones_still_there()
    {
        server.Results = _ => Everything;
        var explorer = Explorer();
        await explorer.RunAllAsync();
        var project = Discovery.Projects[0];
        var module = project.Modules[0];
        server.Discovery = Discovery with { Projects = [project with { Modules = [module with { Tests = [.. module.Tests.Skip(1)] }] }] };

        await explorer.RefreshAsync();

        Assert.IsFalse(explorer.Projects.SelectMany(project => project.All()).Any(node => node.Name == "Adds"));
        Assert.AreEqual(TestOutcome.Failed, Node(explorer, "Divides").Outcome);
        Assert.AreEqual(TestOutcome.Failed, Node(explorer, "MathTests").Outcome);
        Assert.AreEqual(Strings.TestsFound(3), explorer.Status);
    }

    [TestMethod]
    public async Task A_cancelled_run_stops_and_the_results_it_gave_stand()
    {
        server.Results = _ => Everything[..1];
        server.HoldUntilCancelled = true;
        var explorer = Explorer();
        await explorer.RefreshAsync();

        var run = explorer.RunAsync([.. explorer.Projects]);
        await server.Held.Task.WaitAsync(TestContext.CancellationToken);
        explorer.Cancel();
        await run;

        Assert.AreEqual(Strings.TestsCancelled, explorer.Status);
        Assert.AreEqual(TestOutcome.Passed, Node(explorer, "Adds").Outcome);
        Assert.IsNull(Node(explorer, "Divides").Outcome);
        Assert.IsFalse(explorer.Projects.SelectMany(project => project.All()).Any(node => node.IsRunning));
        Assert.IsFalse(explorer.IsBusy);
    }

    [TestMethod]
    public async Task With_no_connection_the_explorer_says_to_open_a_project()
    {
        var explorer = new TestExplorerViewModel(() => null, change => change());

        await explorer.RunAllAsync();

        Assert.AreEqual(Strings.TestsNotConnected, explorer.Status);
        Assert.IsEmpty(server.Runs);
    }

    [TestMethod]
    public async Task A_failed_test_goes_to_where_it_failed_and_a_row_to_its_test_one_based()
    {
        server.Results = _ => Everything;
        var explorer = Explorer();
        await explorer.RunAllAsync();

        Assert.AreEqual((new Uri(Calculator), 10, 1), TestExplorerViewModel.LocationOf(Node(explorer, "Divides")));
        Assert.AreEqual((new Uri(MathTests), 13, 12), TestExplorerViewModel.LocationOf(Node(explorer, "Names(1)")));
        Assert.IsNull(TestExplorerViewModel.LocationOf(Node(explorer, "Tests")));
    }

    // the language server as the add-in's connection reaches it: the test protocol's requests are answered here, and a run's results
    // come back through the method the channel claimed, as HexIDE calls it.
    private sealed class FakeServer(ConnectionChannel channel) : IAddinServerConnection
    {
        public TestDiscoveryResult Discovery { get; set; } = TestExplorerTests.Discovery;

        public Func<TestRunParams, IReadOnlyList<TestResultParams>> Results { get; set; } = _ => [];

        public int? ResultCount { get; set; }

        public bool HoldUntilCancelled { get; set; }

        public TaskCompletionSource Held { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public List<TestRunParams> Runs { get; } = [];

        public string Id => RDCoreServer.Id;

        public bool IsRunning => true;

        public async Task SendAsync(TestResultParams result, string runId, CancellationToken token) =>
            await channel.ServerMethods[TestRequests.Result](JsonSerializer.SerializeToElement(result with { RunId = runId }, Json), token);

        public async Task<JsonElement?> RequestAsync(string method, JsonElement? parameters = null, TimeSpan? timeout = null,
            CancellationToken cancellationToken = default)
        {
            switch (method)
            {
                case TestRequests.Discover:
                    return JsonSerializer.SerializeToElement(Discovery, Json);
                case TestRequests.Run:
                    var run = parameters!.Value.Deserialize<TestRunParams>(Json)!;
                    Runs.Add(run);
                    var results = Results(run);
                    foreach (var result in results)
                    {
                        await SendAsync(result, run.RunId, cancellationToken);
                    }

                    if (HoldUntilCancelled)
                    {
                        Held.SetResult();
                        await Task.Delay(Timeout.Infinite, cancellationToken);
                    }

                    return JsonSerializer.SerializeToElement(new TestRunSummary
                    {
                        RunId = run.RunId,
                        Passed = results.Count(result => result.Outcome is TestOutcome.Passed),
                        Failed = results.Count(result => result.Outcome is TestOutcome.Failed),
                        Inconclusive = results.Count(result => result.Outcome is TestOutcome.Inconclusive),
                        Ignored = results.Count(result => result.Outcome is TestOutcome.Ignored),
                        ResultCount = ResultCount ?? results.Count,
                    }, Json);
                default:
                    throw new NotSupportedException(method);
            }
        }

        public Task NotifyAsync(string method, JsonElement? parameters = null, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public JsonElement? GetSettings() => null;

        public Task SetSettingsAsync(JsonElement settings, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<global::HexIDE.Lsp.Messages.ApplyWorkspaceEditResult> ApplyEditAsync(global::HexIDE.Lsp.Messages.WorkspaceEdit edit,
            CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<bool> StartRenameAsync(string uri, global::HexIDE.Lsp.Messages.Position position, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<bool> GoToLocationAsync(string uri, global::HexIDE.Lsp.Messages.Range range, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task ShowReferencesAsync(IReadOnlyList<global::HexIDE.Lsp.Messages.Location> locations, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public void Dispose()
        {
        }
    }
}
