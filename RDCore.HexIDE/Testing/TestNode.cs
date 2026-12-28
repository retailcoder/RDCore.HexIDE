using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using RDCore.UnitTesting.Protocol;

namespace RDCore.HexIDE.Testing;

/// <summary>
/// What a node of the Test Explorer's tree stands for.
/// </summary>
internal enum TestNodeKind
{
    /// <summary>
    /// An RDCore project of the workspace.
    /// </summary>
    Project,

    /// <summary>
    /// A test module of a project.
    /// </summary>
    Module,

    /// <summary>
    /// A test: a procedure of a test module.
    /// </summary>
    Test,

    /// <summary>
    /// A row of a test (<c>'@TestCase</c>), which runs it once with its values.
    /// </summary>
    Row,
}

/// <summary>
/// A node of the Test Explorer's tree: a project, a test module, a test or a row of one, and the outcome of its last run. A test with
/// rows has its outcome from them, and a project or a module from its tests: failed when one failed, inconclusive when one was, passed
/// when each that ran passed.
/// </summary>
internal sealed class TestNode : INotifyPropertyChanged
{
    private TestOutcome? outcome;
    private bool isRunning;
    private bool isOld;
    private string? message;
    private long? durationMilliseconds;
    private TestLocation? location;
    private IReadOnlyList<string> output = [];

    /// <summary>
    /// A node, under <paramref name="parent"/> unless it is a project.
    /// </summary>
    /// <param name="kind">What it stands for.</param>
    /// <param name="name">How the tree shows it: a project's or a module's name, a test's, or a row's display name.</param>
    /// <param name="selection">What a run of it selects.</param>
    /// <param name="parent">The node it is under; null for a project.</param>
    public TestNode(TestNodeKind kind, string name, TestSelection selection, TestNode? parent)
    {
        Kind = kind;
        Name = name;
        Selection = selection;
        Parent = parent;
        parent?.Children.Add(this);
    }

    /// <inheritdoc/>
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>
    /// What the node stands for.
    /// </summary>
    public TestNodeKind Kind { get; }

    /// <summary>
    /// How the tree shows it.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// What a run of it selects.
    /// </summary>
    public TestSelection Selection { get; }

    /// <summary>
    /// The node it is under; null for a project.
    /// </summary>
    public TestNode? Parent { get; }

    /// <summary>
    /// The nodes under it, in the order the workspace has them.
    /// </summary>
    public ObservableCollection<TestNode> Children { get; } = [];

    /// <summary>
    /// The document of the module it is in; null for a project.
    /// </summary>
    public string? ModuleUri { get; init; }

    /// <summary>
    /// Where a test's procedure is named in its module; null for a project or a module.
    /// </summary>
    public TestRange? Range { get; init; }

    /// <summary>
    /// The test's category (<c>'@TestMethod "Category"</c>), if it has one.
    /// </summary>
    public string? Category { get; init; }

    /// <summary>
    /// Whether the test is ignored (<c>'@IgnoreTest</c>): a run reports it ignored without running it.
    /// </summary>
    public bool IsIgnored { get; init; }

    /// <summary>
    /// Whether it is a test that runs once, or a row: a node a result is for.
    /// </summary>
    public bool IsRun => Kind is TestNodeKind.Row || (Kind is TestNodeKind.Test && Children.Count == 0);

    /// <summary>
    /// The outcome of its last run; null when it has not run, or is running.
    /// </summary>
    public TestOutcome? Outcome
    {
        get => outcome;
        private set => Set(ref outcome, value);
    }

    /// <summary>
    /// Whether a run that includes it has not given its result yet.
    /// </summary>
    public bool IsRunning
    {
        get => isRunning;
        private set => Set(ref isRunning, value);
    }

    /// <summary>
    /// Whether the code changed since its outcome, or since one of those it has its outcome from.
    /// </summary>
    public bool IsOld
    {
        get => isOld;
        private set => Set(ref isOld, value);
    }

    /// <summary>
    /// Why its last run failed or was inconclusive; null otherwise.
    /// </summary>
    public string? Message
    {
        get => message;
        private set => Set(ref message, value);
    }

    /// <summary>
    /// How long its last run took; null when it did not run, or the code changed since.
    /// </summary>
    public long? DurationMilliseconds
    {
        get => durationMilliseconds;
        private set => Set(ref durationMilliseconds, value);
    }

    /// <summary>
    /// Where its last run failed or was inconclusive, if the extension knows it.
    /// </summary>
    public TestLocation? Location
    {
        get => location;
        private set => Set(ref location, value);
    }

    /// <summary>
    /// What its last run printed (<c>Debug.Print</c>).
    /// </summary>
    public IReadOnlyList<string> Output
    {
        get => output;
        private set => Set(ref output, value);
    }

    /// <summary>
    /// The node and every node under it.
    /// </summary>
    public IEnumerable<TestNode> All() => Children.SelectMany(child => child.All()).Prepend(this);

    /// <summary>
    /// A run that includes the node started: its last result is cleared until the run gives one.
    /// </summary>
    internal void Start()
    {
        Clear();
        IsRunning = true;
        Parent?.Recount();
    }

    /// <summary>
    /// The result of the node's run.
    /// </summary>
    /// <param name="result">The result the extension sent.</param>
    internal void Apply(TestResultParams result)
    {
        Outcome = result.Outcome;
        Message = result.Message;
        DurationMilliseconds = result.DurationMilliseconds;
        Location = result.Location;
        Output = result.Output;
        IsRunning = false;
        Parent?.Recount();
    }

    /// <summary>
    /// The run ended without a result for the node, cancelled say: it has not run.
    /// </summary>
    internal void Stop()
    {
        if (IsRunning)
        {
            IsRunning = false;
            Parent?.Recount();
        }
    }

    /// <summary>
    /// The result of an earlier tree's node of the same test, kept when the tests are found again.
    /// </summary>
    /// <param name="earlier">The node of the same test in the earlier tree.</param>
    internal void Keep(TestNode earlier)
    {
        Outcome = earlier.Outcome;
        Message = earlier.Message;
        DurationMilliseconds = earlier.DurationMilliseconds;
        Location = earlier.Location;
        Output = earlier.Output;
        IsOld = earlier.IsOld;
    }

    /// <summary>
    /// The code changed since the node's result, if it has one: its outcome stays, marked old, and its duration goes.
    /// </summary>
    internal void MarkOld()
    {
        if (Outcome is not null)
        {
            IsOld = true;
            DurationMilliseconds = null;
            Parent?.Recount();
        }
    }

    /// <summary>
    /// A node above runs has its outcome from them.
    /// </summary>
    internal void Recount()
    {
        var outcomes = Children.Select(child => child.Outcome).ToList();
        Outcome = outcomes.Contains(TestOutcome.Failed) ? TestOutcome.Failed
            : outcomes.Contains(TestOutcome.Inconclusive) ? TestOutcome.Inconclusive
            : outcomes.Contains(TestOutcome.Passed) ? TestOutcome.Passed
            : outcomes.Contains(TestOutcome.Ignored) ? TestOutcome.Ignored
            : null;
        IsOld = Children.Any(child => child.IsOld);
        IsRunning = Children.Any(child => child.IsRunning);
        Parent?.Recount();
    }

    private void Clear()
    {
        Outcome = null;
        IsOld = false;
        Message = null;
        DurationMilliseconds = null;
        Location = null;
        Output = [];
    }

    private void Set<T>(ref T field, T value, [CallerMemberName] string property = "")
    {
        if (!EqualityComparer<T>.Default.Equals(field, value))
        {
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
        }
    }
}
