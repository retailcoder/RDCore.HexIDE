using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using RDCore.HexIDE.Platform;
using RDCore.HexIDE.Resources;
using RDCore.UnitTesting.Protocol;
using StreamJsonRpc;

namespace RDCore.HexIDE.Testing;

/// <summary>
/// The Test Explorer: the tests of the workspace as a tree of projects, test modules, tests and rows, the outcome of each one's last
/// run, and runs of all of them, of the ones picked, or of the ones that failed. One run at a time; a cancel ends it, and the results it
/// gave stand.
/// </summary>
/// <remarks>
/// The tree changes only through <c>post</c>, which the window gives as its UI thread's dispatcher: results come on the thread they
/// arrive on.
/// <para>
/// A result is current while the code is what it was when its run started (<see cref="WorkspaceSources.DigestAsync"/>). The window has it
/// compared while it is shown (<see cref="LookAsync"/>), and only while a result is current: nothing is compared for a hidden window.
/// </para>
/// </remarks>
/// <param name="client">The test protocol's client while the language server runs; null while it doesn't.</param>
/// <param name="sources">The code the tests run.</param>
/// <param name="post">Runs a change of the tree on the thread that shows it.</param>
internal sealed class TestExplorerViewModel(Func<TestClient?> client, WorkspaceSources sources, Action<Action> post) : INotifyPropertyChanged
{
    // RDCore's answer for a project its environment host didn't load: the host loads the workspace's first one.
    private const int ProjectNotLoaded = -31002;

    private CancellationTokenSource? running;
    private bool isBusy;
    private string status = Strings.TestsNotConnected;

    // The client whose server last said which tests there are, or that it can't.
    private TestClient? asked;

    // The digest of the code the current results are of; null when none is current.
    private string? current;
    private bool comparing;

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
        await CompareAsync();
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

    /// <summary>
    /// The window is shown: finds the tests when the language server hasn't been asked for them yet, and otherwise marks the results old when
    /// the code changed since.
    /// </summary>
    public async Task LookAsync()
    {
        if (!IsBusy && client() is { } tests && !ReferenceEquals(tests, asked))
        {
            await RefreshAsync();
            return;
        }

        if (await CompareAsync() && !IsBusy)
        {
            Status = Strings.TestsOld;
        }
    }

    /// <summary>Shows <paramref name="node"/>'s code (<see cref="LocationOf"/>), or says that HexIDE can't.</summary>
    /// <param name="node">The node picked in the tree.</param>
    public async Task GoToAsync(TestNode node)
    {
        if (LocationOf(node) is var (document, line, column) && !await sources.GoToAsync(document, line, column))
        {
            Status = Strings.TestsCannotGoTo(Path.GetFileName(document.LocalPath), line);
        }
    }

    /// <summary>Cancels the run under way, if any.</summary>
    public void Cancel() => running?.Cancel();

    /// <summary>The workspace closed: a run under way ends, and its tests go.</summary>
    public void Close()
    {
        Cancel();
        asked = null;
        current = null;
        post(() =>
        {
            Projects.Clear();
            Status = Strings.TestsNotConnected;
        });
    }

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
        asked = tests;
        IsBusy = true;
        try
        {
            await work(tests, cancel.Token);
        }
        catch (Exception ex)
        {
            Status = cancel.IsCancellationRequested
                ? client() is null ? Strings.TestsNotConnected : Strings.TestsCancelled
                : ReasonOf(ex);
            if (ex is InvalidOperationException or ConnectionLostException)
            {
                // The server isn't there to ask: the window asks again once it is.
                asked = null;
            }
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
            try
            {
                // Cancelled, or the workspace closed, before the window's thread came to it.
                if (!token.IsCancellationRequested)
                {
                    Show(found);
                }

                tcs.SetResult();
            }
            catch (Exception ex)
            {
                tcs.SetException(ex);
            }
        });
        await tcs.Task;
        token.ThrowIfCancellationRequested();
    }

    // The tree of the tests found, each run of them with the result it had.
    private void Show(TestDiscoveryResult found)
    {
        var earlier = ByKey(Projects.SelectMany(project => project.All()).Where(node => node.IsRun));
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
    }

    private async Task RunAsync(TestClient tests, IReadOnlyList<TestNode> nodes, CancellationToken token)
    {
        var runs = nodes.SelectMany(node => node.All()).Where(node => node.IsRun).Distinct().ToList();
        if (runs.Count == 0)
        {
            return;
        }

        // The digest comes first: a change made after it, during the run too, makes the run's results old.
        var digest = await sources.DigestAsync(ProjectFiles);
        if (await sources.UnsavedAsync() is { Count: > 0 } unsaved)
        {
            Status = Strings.TestsUnsaved(string.Join(", ", unsaved));
            return;
        }

        token.ThrowIfCancellationRequested();
        if (digest != current)
        {
            post(MarkOld);
        }

        current = digest;
        var byKey = ByKey(runs);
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
                    if (current != digest)
                    {
                        node.MarkOld();
                    }
                }
            }), token);
            post(() => Status = Strings.TestsRan(summary.Passed, summary.Failed, summary.Inconclusive, summary.Ignored));
        }
        finally
        {
            post(() => runs.ForEach(node => node.Stop()));
        }
    }

    // The paths of the workspace's project files.
    private List<string> ProjectFiles =>
        [.. Projects.Select(project => Uri.TryCreate(project.Selection.ProjectFile, UriKind.Absolute, out var file) ? file.LocalPath : null).OfType<string>()];

    // Marks the current results old when the code isn't what they are of any more, or can't be compared. Whether it did.
    private async Task<bool> CompareAsync()
    {
        if (current is not { } ran || comparing)
        {
            return false;
        }

        comparing = true;
        try
        {
            string? now = null;
            try
            {
                now = await sources.DigestAsync(ProjectFiles);
            }
            catch (Exception ex)
            {
                Failures.Record(ex);
            }

            // A run that started meanwhile has its own digest.
            if (now == ran || current != ran)
            {
                return false;
            }

            current = null;
            post(MarkOld);
            return true;
        }
        finally
        {
            comparing = false;
        }
    }

    private void MarkOld()
    {
        foreach (var node in Projects.SelectMany(project => project.All()).Where(node => node.IsRun))
        {
            node.MarkOld();
        }
    }

    // Why the tests couldn't be found or run, as the user is told it.
    private static string ReasonOf(Exception failure) => failure switch
    {
        RemoteMethodNotFoundException => Strings.TestsNoExtension,
        RemoteInvocationException { ErrorCode: ProjectNotLoaded } => Strings.TestsOtherProject,
        // The server says why, in the user's language.
        RemoteInvocationException refused => Strings.TestsFailed(refused.Message),
        ConnectionLostException or ObjectDisposedException or OperationCanceledException => Strings.TestsServerStopped,
        InvalidOperationException => Strings.TestsNotConnected,
        _ => Strings.TestsFailed(Failures.Describe(failure)),
    };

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

    // The first run of each key: code under #If can declare a test twice.
    private static Dictionary<string, TestNode> ByKey(IEnumerable<TestNode> runs) =>
        runs.DistinctBy(node => KeyOf(node.Selection)).ToDictionary(node => KeyOf(node.Selection));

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
