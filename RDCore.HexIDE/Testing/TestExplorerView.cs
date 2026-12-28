using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using RDCore.HexIDE.Resources;
using RDCore.UnitTesting.Protocol;

namespace RDCore.HexIDE.Testing;

/// <summary>
/// The Test Explorer's tool window: its buttons, the tree of the workspace's tests with each one's outcome, and the message and output
/// of the test picked. A double-click goes to where the test is, or to where its last run failed.
/// </summary>
internal sealed class TestExplorerView : DockPanel
{
    private readonly TestExplorerViewModel explorer;
    private readonly Action<Uri, int, int> navigate;
    private readonly TreeView tree;
    private readonly TextBlock status = new() { Margin = new(6, 2), TextWrapping = TextWrapping.Wrap };
    private readonly TextBox details = new() { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, MinHeight = 60, MaxHeight = 160 };
    private readonly Button[] runs;
    private readonly Button cancel;

    /// <summary>The window of <paramref name="explorer"/>.</summary>
    /// <param name="explorer">The explorer it shows.</param>
    /// <param name="navigate">Opens a document at a 1-based line and column.</param>
    public TestExplorerView(TestExplorerViewModel explorer, Action<Uri, int, int> navigate)
    {
        this.explorer = explorer;
        this.navigate = navigate;
        tree = new TreeView
        {
            ItemsSource = explorer.Projects,
            SelectionMode = SelectionMode.Multiple,
            ItemTemplate = new FuncTreeDataTemplate<TestNode>((node, _) => Row(node), node => node.Children),
        };
        tree.SelectionChanged += (_, _) => ShowDetails();
        tree.DoubleTapped += (_, _) => GoTo();
        tree.KeyDown += (_, e) =>
        {
            if (e.Key is Key.Enter)
            {
                GoTo();
            }
        };

        runs =
        [
            Command(Strings.TestsRunAll, () => _ = explorer.RunAllAsync()),
            Command(Strings.TestsRunFailed, () => _ = explorer.RunFailedAsync()),
            Command(Strings.TestsRunSelected, () => _ = explorer.RunAsync([.. Picked])),
            Command(Strings.TestsRefresh, () => _ = explorer.RefreshAsync()),
        ];
        cancel = Command(Strings.TestsCancel, explorer.Cancel);
        var buttons = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new(2) };
        buttons.Children.AddRange([.. runs, cancel]);

        SetDock(buttons, Dock.Top);
        SetDock(status, Dock.Bottom);
        SetDock(details, Dock.Bottom);
        Children.AddRange([buttons, status, details, tree]);

        explorer.PropertyChanged += (_, _) => Dispatcher.UIThread.Post(ShowState);
        ShowState();
    }

    private IEnumerable<TestNode> Picked => tree.SelectedItems?.OfType<TestNode>() ?? [];

    private static Button Command(string label, Action invoke)
    {
        var button = new Button { Content = label, Margin = new(2) };
        button.Click += (_, _) => invoke();
        return button;
    }

    private void ShowState()
    {
        status.Text = explorer.Status;
        foreach (var button in runs)
        {
            button.IsEnabled = !explorer.IsBusy;
        }

        cancel.IsEnabled = explorer.IsBusy;
    }

    private void ShowDetails()
    {
        details.Text = Picked.FirstOrDefault() is { } node
            ? string.Join(Environment.NewLine, new[] { node.Message }.Concat(node.Output).Where(line => !string.IsNullOrEmpty(line)))
            : string.Empty;
    }

    private void GoTo()
    {
        if (Picked.FirstOrDefault() is { } node && TestExplorerViewModel.LocationOf(node) is var (document, line, column))
        {
            navigate(document, line, column);
        }
    }

    // a node of the tree: its outcome's mark, its name, and how long its last run took; kept as the node changes.
    private Control Row(TestNode node)
    {
        var mark = new TextBlock { Width = 16, FontWeight = FontWeight.Bold };
        var name = new TextBlock { Text = node.Name };
        var duration = new TextBlock { Margin = new(8, 0, 0, 0), Opacity = 0.6 };
        void Show()
        {
            (mark.Text, mark.Foreground) = node switch
            {
                { IsRunning: true } => ("…", Brushes.Gray),
                { Outcome: TestOutcome.Passed } => ("✓", Brushes.ForestGreen),
                { Outcome: TestOutcome.Failed } => ("✗", Brushes.Firebrick),
                { Outcome: TestOutcome.Inconclusive } => ("?", Brushes.DarkOrange),
                { Outcome: TestOutcome.Ignored } => ("–", Brushes.Gray),
                _ => ("", Brushes.Gray),
            };
            duration.Text = node.IsRun && node.DurationMilliseconds is { } milliseconds ? Strings.TestsDuration(milliseconds) : string.Empty;
            if (ReferenceEquals(Picked.FirstOrDefault(), node))
            {
                ShowDetails();
            }
        }

        PropertyChangedEventHandler changed = (_, _) => Dispatcher.UIThread.Post(Show);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Children = { mark, name, duration } };
        row.AttachedToVisualTree += (_, _) => node.PropertyChanged += changed;
        row.DetachedFromVisualTree += (_, _) => node.PropertyChanged -= changed;
        Show();
        return row;
    }
}
