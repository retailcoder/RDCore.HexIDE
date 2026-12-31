using Avalonia.Automation;
using Avalonia.Controls;
using System.Text;
using System.Text.Json;
using HexIDE.Addins;
using Nerdbank.Streams;
using NSubstitute;
using RDCore.HexIDE.Resources;
using RDCore.HexIDE.Server;
using RDCore.HexIDE.Testing;
using RDCore.UnitTesting.Protocol;
using StreamJsonRpc;

namespace RDCore.HexIDE.Tests;

/// <summary>
/// The Test Explorer against a language server that answers the test protocol as RDCore's relays the unit testing extension: discovery
/// answers the tree, and a run sends each result through the method the add-in claimed (<see cref="TestRequests.Result"/>) before its
/// summary.
/// </summary>
[TestClass]
public sealed class TestExplorerTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "Work");
    private static readonly string ProjectPath = Path.Combine(Root, ".rdproj");
    private static readonly string CalculatorPath = Path.Combine(Root, "Calculator.bas");
    private static readonly string Project = new Uri(ProjectPath).AbsoluteUri;
    private static readonly string MathTests = new Uri(Path.Combine(Root, "MathTests.bas")).AbsoluteUri;
    private static readonly string Calculator = new Uri(CalculatorPath).AbsoluteUri;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly ConnectionChannel channel = new();
    private readonly FakeServer server;
    private readonly IHexIdeHost host = Substitute.For<IHexIdeHost>();
    // The files, and what HexIDE holds of each module by its name.
    private readonly Dictionary<string, string> files = [];
    private readonly Dictionary<string, string> held = [];
    private int texts;

    public TestExplorerTests()
    {
        server = new FakeServer(channel);
        channel.Connect(server);
        host.Project.GetProjects().Returns([new AddinProjectInfo("Work", ProjectPath,
            [new AddinFileInfo("Calculator", CalculatorPath, AddinDocumentKind.Module, "Work")])]);
        host.Editor.TryGetDocument(Arg.Any<string>(), Arg.Any<string?>()).Returns(call =>
        {
            texts++;
            var name = call.ArgAt<string>(0);
            return new AddinDocumentResult(new AddinDocument(name, "", held[name], AddinDocumentKind.Module, "Work"));
        });
        held["Calculator"] = files[CalculatorPath] = "Sub Divide()\r\nEnd Sub\r\n";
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

    [TestMethod]
    public async Task Unsaved_files_refuse_a_run_and_are_named()
    {
        held["Calculator"] += "' typed";
        var explorer = Explorer();

        await explorer.RunAllAsync();

        Assert.AreEqual(Strings.TestsUnsaved("Calculator.bas"), explorer.Status);
        Assert.IsEmpty(server.Runs);
        Assert.IsNull(Node(explorer, "Adds").Outcome);
    }

    [TestMethod]
    public async Task An_edit_makes_every_result_old_and_nothing_is_compared_after_that()
    {
        server.Results = _ => Everything;
        var explorer = Explorer();
        await explorer.RunAllAsync();
        await explorer.LookAsync();
        Assert.IsFalse(Node(explorer, "Adds").IsOld, "nothing changed yet");
        Assert.IsNotNull(Node(explorer, "Adds").DurationMilliseconds);

        held["Calculator"] += "' typed";
        await explorer.LookAsync();

        var adds = Node(explorer, "Adds");
        Assert.AreEqual((TestOutcome.Passed, true, (long?)null), (adds.Outcome, adds.IsOld, adds.DurationMilliseconds));
        Assert.IsTrue(Node(explorer, "MathTests").IsOld, "a module is old when a result of it is");
        Assert.AreEqual(Strings.TestsOld, explorer.Status);
        var read = texts;
        await explorer.LookAsync();
        Assert.AreEqual(read, texts, "no result is current, so there is nothing to compare");
    }

    // The workspace's other projects may not be open in HexIDE, which then holds none of their text.
    [TestMethod]
    public async Task A_written_file_of_a_project_that_HexIDE_does_not_have_open_makes_the_results_old()
    {
        var library = Path.Combine(Path.GetTempPath(), "Library");
        var module = Path.Combine(library, "Rates.bas");
        files[Path.Combine(library, ".rdproj")] =
            """{ "Version": "0.1", "Configuration": [], "ProjectInfo": { "Name": "Library", "References": [], "Modules": ["Rates.bas"], "OtherFiles": [], "Folders": [] } }""";
        files[module] = "' as run";
        server.Discovery = Discovery with
        {
            Projects = [.. Discovery.Projects, new TestProjectInfo { Name = "Library", ProjectFile = new Uri(Path.Combine(library, ".rdproj")).AbsoluteUri }],
        };
        server.Results = _ => Everything;
        var explorer = Explorer();
        await explorer.RunAllAsync();
        await explorer.LookAsync();
        Assert.IsFalse(Node(explorer, "Adds").IsOld, "nothing changed yet");

        files[module] = "' written since";
        await explorer.LookAsync();

        Assert.IsTrue(Node(explorer, "Adds").IsOld);
    }

    // The RDForms Designer writes the .xaml beside the form's module, and nothing else.
    [TestMethod]
    public async Task A_change_to_a_form_s_document_makes_the_results_old()
    {
        var document = Path.Combine(Root, "Options.xaml");
        files[ProjectPath] =
            """{ "Version": "0.1", "Configuration": [], "ProjectInfo": { "Name": "Work", "References": [], "Modules": ["Options.rdform"], "OtherFiles": [], "Folders": [] } }""";
        files[document] = "<Form />";
        server.Results = _ => Everything;
        var explorer = Explorer();
        await explorer.RunAllAsync();
        await explorer.LookAsync();
        Assert.IsFalse(Node(explorer, "Adds").IsOld, "nothing changed yet");

        files[document] = "<Form><Label Name=\"Label1\" /></Form>";
        await explorer.LookAsync();

        Assert.IsTrue(Node(explorer, "Adds").IsOld);
    }

    [TestMethod]
    public async Task A_run_after_an_edit_is_current_and_the_results_it_does_not_give_are_old_even_once_found_again()
    {
        server.Results = _ => Everything;
        var explorer = Explorer();
        await explorer.RunAllAsync();
        held["Calculator"] = files[CalculatorPath] += "' saved";
        server.Results = _ => [Result("Divides", TestOutcome.Passed)];

        await explorer.RunAsync([Node(explorer, "Divides")]);
        await explorer.RefreshAsync();

        Assert.IsFalse(Node(explorer, "Divides").IsOld);
        Assert.IsTrue(Node(explorer, "Adds").IsOld);
    }

    [TestMethod]
    public async Task An_edit_during_a_run_makes_the_results_before_and_after_it_old()
    {
        server.Results = _ => Everything[..1];
        server.HoldUntilCancelled = true;
        var explorer = Explorer();
        var run = explorer.RunAllAsync();
        await server.Held.Task.WaitAsync(TestContext.CancellationToken);

        held["Calculator"] += "' typed";
        await explorer.LookAsync();
        await server.SendAsync(Everything[1], server.Runs.Single().RunId, TestContext.CancellationToken);

        Assert.IsTrue(Node(explorer, "Adds").IsOld);
        Assert.AreEqual((TestOutcome.Failed, true), (Node(explorer, "Divides").Outcome, Node(explorer, "Divides").IsOld));
        explorer.Cancel();
        await run;
    }

    [TestMethod]
    public async Task The_window_finds_the_tests_once_the_server_runs_and_asks_a_platform_without_the_extension_once()
    {
        TestClient? running = null;
        var explorer = Explorer(() => running);
        await explorer.LookAsync();
        Assert.AreEqual((Strings.TestsNotConnected, 0), (explorer.Status, server.Discoveries));

        using var tests = new TestClient(channel);
        running = tests;
        server.Failure = await MethodNotFoundAsync();
        await explorer.LookAsync();
        await explorer.LookAsync();

        Assert.AreEqual((Strings.TestsNoExtension, 1), (explorer.Status, server.Discoveries));
        server.Failure = null;
        await explorer.RefreshAsync();
        Assert.AreEqual(Strings.TestsFound(4), explorer.Status);
    }

    public static IEnumerable<object[]> Failures =>
    [
        [new RemoteInvocationException("the project file:///c:/other/.rdproj is not the one the host has loaded", -32000, (object?)null),
            Strings.TestsFailed("the project file:///c:/other/.rdproj is not the one the host has loaded")],
        [new ConnectionLostException(), Strings.TestsServerStopped],
        [new RemoteInvocationException("a program is running", -31003, (object?)null), Strings.TestsFailed("a program is running")],
    ];

    [TestMethod]
    [DynamicData(nameof(Failures))]
    public async Task A_run_that_fails_midway_says_why_keeps_its_results_and_another_can_start(Exception failure, string status)
    {
        server.Results = _ => Everything[..1];
        var explorer = Explorer();
        await explorer.RefreshAsync();
        server.Failure = failure;

        await explorer.RunAsync([.. explorer.Projects]);

        Assert.AreEqual(status, explorer.Status);
        Assert.AreEqual(TestOutcome.Passed, Node(explorer, "Adds").Outcome);
        Assert.IsFalse(explorer.Projects.SelectMany(project => project.All()).Any(node => node.IsRunning));
        server.Failure = null;
        server.Results = _ => Everything;
        await explorer.RunAllAsync();
        Assert.AreEqual(Strings.TestsRan(3, 1, 0, 1), explorer.Status);
    }

    [TestMethod]
    public async Task Closing_the_project_during_a_run_ends_it_and_empties_the_window()
    {
        server.HoldUntilCancelled = true;
        using var tests = new TestClient(channel);
        var running = tests;
        var explorer = Explorer(() => running);
        var run = explorer.RunAllAsync();
        await server.Held.Task.WaitAsync(TestContext.CancellationToken);

        running = null;
        explorer.Close();
        await run;

        Assert.IsEmpty(explorer.Projects);
        Assert.AreEqual((Strings.TestsNotConnected, false), (explorer.Status, explorer.IsBusy));
    }

    // HexIDE names a document by its module and its project.
    [TestMethod]
    public async Task Going_to_a_test_opens_its_module_by_name_and_one_that_is_not_open_is_named()
    {
        server.Results = _ => Everything;
        host.Editor.TryNavigateTo("Calculator", 10, 1, "Work").Returns(new AddinEditResult(true));
        var explorer = Explorer();
        await explorer.RunAllAsync();
        var ran = explorer.Status;

        await explorer.GoToAsync(Node(explorer, "Divides"));

        await host.Editor.Received(1).TryNavigateTo("Calculator", 10, 1, "Work");
        Assert.AreEqual(ran, explorer.Status);
        await explorer.GoToAsync(Node(explorer, "Adds"));
        Assert.AreEqual(Strings.TestsCannotGoTo("MathTests.bas", 4), explorer.Status);
    }

    [TestMethod]
    [DoNotParallelize]
    public void The_window_s_buttons_are_icons_alone_named_by_their_tooltips_while_disabled_too()
    {
        FormDesignerTests.TakeUiThread();
        using var view = new TestExplorerView(Explorer());

        var buttons = ButtonsOf(view);

        string[] names = [Strings.TestsRunAll, Strings.TestsRunFailed, Strings.TestsRunSelected, Strings.TestsRefresh, Strings.TestsCancel];
        CollectionAssert.AreEqual(names, buttons.Select(AutomationProperties.GetName).ToArray());
        CollectionAssert.AreEqual(names, buttons.Select(button => ToolTip.GetTip(button) as string).ToArray());
        Assert.IsTrue(buttons.All(button => button.Content is Avalonia.Controls.Shapes.Path && ToolTip.GetShowOnDisabled(button)));
    }

    [TestMethod]
    [DoNotParallelize]
    public void With_nothing_under_way_every_button_but_Cancel_is_enabled()
    {
        FormDesignerTests.TakeUiThread();
        using var view = new TestExplorerView(Explorer());

        CollectionAssert.AreEqual(new[] { true, true, true, true, false }, ButtonsOf(view).Select(button => button.IsEnabled).ToArray());
    }

    [TestMethod]
    [DoNotParallelize]
    public async Task While_the_tests_run_only_Cancel_is_enabled()
    {
        server.HoldUntilCancelled = true;
        var explorer = Explorer();
        var run = explorer.RunAllAsync();
        await server.Held.Task.WaitAsync(TestContext.CancellationToken);

        // no await from here to the assert: the window's controls are of the thread that makes them.
        FormDesignerTests.TakeUiThread();
        using (var view = new TestExplorerView(explorer))
        {
            CollectionAssert.AreEqual(new[] { false, false, false, false, true }, ButtonsOf(view).Select(button => button.IsEnabled).ToArray());
        }

        explorer.Cancel();
        await run;
    }

    private static Button[] ButtonsOf(TestExplorerView view)
    {
        static IEnumerable<Button> In(Control control) =>
            control is Button button ? [button] : control is Panel panel ? panel.Children.SelectMany(In) : [];
        return [.. In(view.Children.OfType<WrapPanel>().Single())];
    }

    // the explorer of one connection, which has one client of the test protocol, over the files a test holds in memory.
    private TestExplorerViewModel Explorer(Func<TestClient?>? client = null)
    {
        var tests = new TestClient(channel);
        var sources = new WorkspaceSources(host,
            path => files.TryGetValue(path, out var text) ? Encoding.UTF8.GetBytes(text) : throw new FileNotFoundException(null, path),
            path => files.GetValueOrDefault(path, ""));
        return new(client ?? (() => tests), sources, change => change());
    }

    // What a request ends with when the other end of a JSON-RPC connection has no such method.
    private static async Task<Exception> MethodNotFoundAsync()
    {
        var (one, other) = FullDuplexStream.CreatePair();
        using var server = JsonRpc.Attach(one, new object());
        using var client = JsonRpc.Attach(other);
        return await Assert.ThrowsAsync<RemoteRpcException>(() => client.InvokeAsync(TestRequests.Discover));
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
        var explorer = Explorer(() => null);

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

        /// <summary>
        /// What a request ends with, a run once it sent its results; null when each is answered.
        /// </summary>
        public Exception? Failure { get; set; }

        public int Discoveries { get; private set; }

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
                    Discoveries++;
                    if (Failure is not null)
                    {
                        throw Failure;
                    }

                    return JsonSerializer.SerializeToElement(Discovery, Json);
                case TestRequests.Run:
                    var run = parameters!.Value.Deserialize<TestRunParams>(Json)!;
                    Runs.Add(run);
                    var results = Results(run);
                    foreach (var result in results)
                    {
                        await SendAsync(result, run.RunId, cancellationToken);
                    }

                    if (Failure is not null)
                    {
                        throw Failure;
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
