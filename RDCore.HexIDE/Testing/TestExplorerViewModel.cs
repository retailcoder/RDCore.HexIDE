using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using RDCore.HexIDE.Resources;
using RDCore.UnitTesting.Protocol;

namespace RDCore.HexIDE.Testing;

/// <summary>
/// The Test Explorer: the tests of the workspace as a tree of projects, test modules, tests and rows, the outcome of each one's last
/// run, and runs of all of them, of the ones picked, or of the ones that failed. One run at a time; a cancel ends it, and the results it
/// gave stand.
/// </summary>
/// <remarks>
/// The tree changes only through <c>post</c>, which the window gives as its UI thread's dispatcher: results come on the thread they
/// arrive on.
/// </remarks>
/// <param name="client">The test protocol's client of the language server's current connection; null while there is none.</param>
/// <param name="post">Runs a change of the tree on the thread that shows it.</param>
internal sealed class TestExplorerViewModel(Func<TestClient?> client, Action<Action> post) : INotifyPropertyChanged
{
    private CancellationTokenSource? running;
    private bool isBusy;
    private string status = Strings.TestsNotFound;

    /// <inheritdoc/>
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>The workspace's projects that have tests, and their tests under them.</summary>
    public ObservableCollection<TestNode> Projects { get; } = [];

    /// <summary>Whether the tests are being found or run: nothing else starts until it ends.</summary>
    public bool IsBusy
    {
        get => isBusy;
        private set => Set(ref isBusy, value);
    }

    /// <summary>What the explorer last did: the tests it found, its last run's summary, or why it could not.</summary>
    public string Status
    {
        get => status;
        private set => Set(ref status, value);
    }

    /// <summary>Finds the workspace's tests again. A test that is still there keeps its last result.</summary>
    public Task RefreshAsync() => WhileBusyAsync(async (tests, token) =>
    {
        Status = Strings.TestsFinding;
        await RefreshAsync(tests, token);
    });

    /// <summary>Finds the tests again, then runs each one.</summary>
    public Task RunAllAsync() => WhileBusyAsync(async (tests, token) =>
    {
        await RefreshAsync(tests, token);
        await RunAsync(tests, [.. Projects], token);
    });

    /// <summary>Runs the tests under <paramref name="nodes"/>: a project's, a module's, a test, or a row.</summary>
    /// <param name="nodes">The nodes picked in the tree.</param>
    public Task RunAsync(IReadOnlyList<TestNode> nodes) => WhileBusyAsync((tests, token) => RunAsync(tests, nodes, token));

    /// <summary>Runs the tests and rows whose last run failed.</summary>
    public Task RunFailedAsync() => WhileBusyAsync((tests, token) =>
        RunAsync(tests, [.. Projects.SelectMany(project => project.All()).Where(node => node.IsRun && node.Outcome is TestOutcome.Failed)], token));

    /// <summary>Cancels the run under way, if any.</summary>
    public void Cancel() => running?.Cancel();

    /// <summary>
    /// Where the editor goes for <paramref name="node"/>: where its last run failed or was inconclusive, if that is a module of the
    /// project, otherwise where its test is named. Lines and columns are 1-based, as the editor counts them.
    /// </summary>
    /// <param name="node">The node picked in the tree.</param>
    /// <returns>The document's address, its line and column; null for a node with nowhere to go, a project say.</returns>
    public static (Uri Document, int Line, int Column)? LocationOf(TestNode node)
    {
        if (node.Location is { Uri: { } failed } at && Uri.TryCreate(failed, UriKind.Absolute, out var failedIn))
        {
            return (failedIn, at.Line + 1, 1);
        }

        var test = node.Kind is TestNodeKind.Row ? node.Parent : node;
        return test is { Range: { } range, ModuleUri: { } module } && Uri.TryCreate(module, UriKind.Absolute, out var document)
            ? (document, range.StartLine + 1, range.StartCharacter + 1)
            : null;
    }

    private async Task WhileBusyAsync(Func<TestClient, CancellationToken, Task> work)
    {
        if (IsBusy)
        {
            return;
        }

        if (client() is not { } tests)
        {
            Status = Strings.TestsNotConnected;
            return;
        }

        using var cancel = running = new CancellationTokenSource();
        IsBusy = true;
        try
        {
            await work(tests, cancel.Token);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            Status = Strings.TestsCancelled;
        }
        catch (Exception ex)
        {
            Status = Strings.TestsFailed(ex.Message);
        }
        finally
        {
            running = null;
            IsBusy = false;
        }
    }

    private async Task RefreshAsync(TestClient tests, CancellationToken token)
    {
        var found = await tests.DiscoverAsync(token);
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        post(() =>
        {
            var earlier = Projects.SelectMany(project => project.All()).Where(node => node.IsRun).ToDictionary(node => KeyOf(node.Selection));
            Projects.Clear();
            foreach (var project in TreeOf(found))
            {
                foreach (var run in project.All().Where(node => node.IsRun))
                {
                    if (earlier.TryGetValue(KeyOf(run.Selection), out var same))
                    {
                        run.Keep(same);
                    }
                }

                foreach (var node in project.All().Where(node => !node.IsRun).Reverse())
                {
                    node.Recount();
                }

                Projects.Add(project);
            }

            var count = Projects.SelectMany(project => project.All()).Count(node => node.Kind is TestNodeKind.Test);
            Status = count == 0 ? Strings.TestsNotFound : Strings.TestsFound(count);
            tcs.SetResult();
        });
        await tcs.Task;
    }

    private async Task RunAsync(TestClient tests, IReadOnlyList<TestNode> nodes, CancellationToken token)
    {
        var runs = nodes.SelectMany(node => node.All()).Where(node => node.IsRun).Distinct().ToList();
        if (runs.Count == 0)
        {
            return;
        }

        var byKey = runs.ToDictionary(node => KeyOf(node.Selection));
        post(() =>
        {
            Status = Strings.TestsRunning(runs.Count);
            runs.ForEach(node => node.Start());
        });
        try
        {
            // the whole workspace is an empty selection; otherwise each node picked, below none of the others.
            var picked = nodes.Where(node => !nodes.Any(other => !ReferenceEquals(other, node) && IsUnder(node, other))).ToList();
            IReadOnlyList<TestSelection> selection = picked.Count == Projects.Count && Projects.All(picked.Contains)
                ? []
                : [.. picked.Select(node => node.Selection)];
            var summary = await tests.RunAsync(selection, result => post(() =>
            {
                if (byKey.TryGetValue(KeyOf(result), out var node))
                {
                    node.Apply(result);
                }
            }), token);
            post(() => Status = Strings.TestsRan(summary.Passed, summary.Failed, summary.Inconclusive, summary.Ignored));
        }
        finally
        {
            post(() => runs.ForEach(node => node.Stop()));
        }
    }

    // the tree of what the extension found: a test with rows has a node for each, a test without runs once.
    private static IEnumerable<TestNode> TreeOf(TestDiscoveryResult found)
    {
        foreach (var project in found.Projects)
        {
            var projectNode = new TestNode(TestNodeKind.Project, project.Name, new TestSelection { ProjectFile = project.ProjectFile }, null);
            foreach (var module in project.Modules)
            {
                var moduleNode = new TestNode(TestNodeKind.Module, module.Name, projectNode.Selection with { Module = module.Name }, projectNode)
                {
                    ModuleUri = module.Uri,
                };
                foreach (var test in module.Tests)
                {
                    var testNode = new TestNode(TestNodeKind.Test, test.Name, moduleNode.Selection with { Test = test.Name }, moduleNode)
                    {
                        ModuleUri = module.Uri,
                        Range = test.Range,
                        Category = test.Category,
                        IsIgnored = test.IsIgnored,
                    };
                    foreach (var row in test.Rows)
                    {
                        _ = new TestNode(TestNodeKind.Row, row.DisplayName, testNode.Selection with { Row = row.Row }, testNode)
                        {
                            ModuleUri = module.Uri,
                            IsIgnored = test.IsIgnored,
                        };
                    }
                }
            }

            yield return projectNode;
        }
    }

    private static bool IsUnder(TestNode node, TestNode other)
    {
        for (var parent = node.Parent; parent is not null; parent = parent.Parent)
        {
            if (ReferenceEquals(parent, other))
            {
                return true;
            }
        }

        return false;
    }

    // a run's identity: its project, module, test and row, names in any case as RD-VBA has them.
    private static string KeyOf(TestSelection selection) => KeyOf(selection.ProjectFile, selection.Module, selection.Test, selection.Row);

    private static string KeyOf(TestResultParams result) => KeyOf(result.ProjectFile, result.Module, result.Test, result.Row);

    private static string KeyOf(string? project, string? module, string? test, int? row) =>
        $"{project}|{module}|{test}|{row}".ToUpperInvariant();

    private void Set<T>(ref T field, T value, [CallerMemberName] string property = "")
    {
        if (!EqualityComparer<T>.Default.Equals(field, value))
        {
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
        }
    }
}
