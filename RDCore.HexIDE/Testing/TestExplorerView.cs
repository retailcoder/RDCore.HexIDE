using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using RDCore.HexIDE.Resources;
using RDCore.UnitTesting.Protocol;

namespace RDCore.HexIDE.Testing;

/// <summary>
/// The Test Explorer's tool window: its buttons, the tree of the workspace's tests with each one's outcome, and the message and output
/// of the test picked. A double-click or Enter goes to where the test is, or to where its last run failed.
/// </summary>
internal sealed class TestExplorerView : DockPanel, IDisposable
{
    // HexIDE raises no event when code changes, so it is compared while the window shows.
    private static readonly TimeSpan LookEvery = TimeSpan.FromSeconds(5);

    // HexIDE's own colours of run, stop and break (its icons'), which read on a light background and on a dark one.
    private static readonly IBrush Passed = new ImmutableSolidColorBrush(Color.Parse("#2FA24B"));
    private static readonly IBrush Failed = new ImmutableSolidColorBrush(Color.Parse("#D6473F"));
    private static readonly IBrush Inconclusive = new ImmutableSolidColorBrush(Color.Parse("#E0A22E"));

    private readonly TestExplorerViewModel explorer;
    private readonly DispatcherTimer look;
    private readonly TreeView tree;
    private readonly TextBlock status = new() { Margin = new(6, 2), TextWrapping = TextWrapping.Wrap };
    private readonly TextBox details = new() { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, MinHeight = 60, MaxHeight = 160 };
    private readonly Button[] runs;
    private readonly Button cancel;

    /// <summary>
    /// The window of <paramref name="explorer"/>.
    /// </summary>
    /// <param name="explorer">The explorer it shows.</param>
    public TestExplorerView(TestExplorerViewModel explorer)
    {
        this.explorer = explorer;
        tree = new TreeView
        {
            ItemsSource = explorer.Projects,
            SelectionMode = SelectionMode.Multiple,
            ItemTemplate = new FuncTreeDataTemplate<TestNode>((node, _) => Row(node), node => node.Children),
        };
        RowHighlight.OfTree(tree);
        SizeRows(tree);
        tree.SelectionChanged += (_, _) => ShowDetails();
        tree.DoubleTapped += (_, _) => GoTo();
        // before the tree's rows see the key: a row's Enter would fold the module the test is in.
        tree.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key is Key.Enter && Picked.FirstOrDefault() is { Kind: TestNodeKind.Test or TestNodeKind.Row })
            {
                e.Handled = true;
                GoTo();
            }
        }, RoutingStrategies.Tunnel);

        var runAll = Command(BarIcons.Run, Strings.TestsRunAll, () => _ = explorer.RunAllAsync());
        var runFailed = Command(BarIcons.RunFailed, Strings.TestsRunFailed, () => _ = explorer.RunFailedAsync());
        var runSelected = Command(BarIcons.RunSelected, Strings.TestsRunSelected, () => _ = explorer.RunAsync([.. Picked]));
        var refresh = Command(BarIcons.Refresh, Strings.TestsRefresh, () => _ = explorer.RefreshAsync());
        runs = [runAll, runFailed, runSelected, refresh];
        cancel = Command(BarIcons.Stop, Strings.TestsCancel, explorer.Cancel);
        var buttons = new WrapPanel { Orientation = Orientation.Horizontal, Children = { Bar.Group(runAll, runFailed, runSelected), refresh, cancel } };

        SetDock(buttons, Dock.Top);
        SetDock(status, Dock.Bottom);
        SetDock(details, Dock.Bottom);
        Children.AddRange([buttons, status, details, tree]);

        look = new DispatcherTimer(LookEvery, DispatcherPriority.Background, (_, _) => Look()) { IsEnabled = false };
        AttachedToVisualTree += (_, _) =>
        {
            look.Start();
            _ = explorer.LookAsync();
        };
        DetachedFromVisualTree += (_, _) => look.Stop();
        explorer.PropertyChanged += OnExplorerChanged;
        ShowState();
    }

    // A row of the tree is as tall as a row of the properties, with the same gap between two: the theme's own padding above and below a name
    // is taken out. Both heights are minimums, so a larger text makes the row taller.
    private static void SizeRows(TreeView tree)
    {
        tree.Styles.Add(new Style(on => on.OfType<TreeViewItem>().Template().OfType<Border>().Name("SelectionBorder"))
        {
            Setters =
            {
                new Setter(MarginProperty, new Thickness(0, ControlSize.RowGap / 2)),
                new Setter(MinHeightProperty, ControlSize.Row),
                new Setter(Border.PaddingProperty, default(Thickness)),
            },
        });
        tree.Styles.Add(new Style(on => on.OfType<TreeViewItem>().Template().OfType<ContentPresenter>().Name("PART_HeaderPresenter"))
        {
            Setters = { new Setter(ContentPresenter.PaddingProperty, new Thickness(2, 0)) },
        });
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        look.Stop();
        explorer.PropertyChanged -= OnExplorerChanged;
    }

    private void OnExplorerChanged(object? sender, PropertyChangedEventArgs e) => Dispatcher.UIThread.Post(ShowState);

    private void Look()
    {
        if (IsEffectivelyVisible)
        {
            _ = explorer.LookAsync();
        }
    }

    private IEnumerable<TestNode> Picked => tree.SelectedItems?.OfType<TestNode>() ?? [];

    private static Button Command(string shape, string name, Action invoke)
    {
        var button = Bar.Button(new Button(), shape, name);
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
        if (Picked.FirstOrDefault() is { } node)
        {
            _ = explorer.GoToAsync(node);
        }
    }

    // a node of the tree: its outcome's mark, its name, and how long its last run took; kept as the node changes.
    private Control Row(TestNode node)
    {
        var mark = new TextBlock { Width = 16, FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center };
        var name = new TextBlock { Text = node.Name, VerticalAlignment = VerticalAlignment.Center };
        var duration = new TextBlock { Margin = new(8, 0, 0, 0), Opacity = 0.6, VerticalAlignment = VerticalAlignment.Center };
        void Show()
        {
            (mark.Text, mark.Foreground) = node switch
            {
                { IsRunning: true } => ("…", Brushes.Gray),
                { Outcome: TestOutcome.Passed } => ("✓", Passed),
                { Outcome: TestOutcome.Failed } => ("✗", Failed),
                { Outcome: TestOutcome.Inconclusive } => ("?", Inconclusive),
                { Outcome: TestOutcome.Ignored } => ("–", Brushes.Gray),
                _ => ("", Brushes.Gray),
            };
            if (node.IsOld)
            {
                mark.Foreground = Brushes.Gray;
            }

            name.Opacity = node.IsOld ? 0.6 : 1;
            duration.Text = node.IsRun && node.DurationMilliseconds is { } milliseconds ? Strings.TestsDuration(milliseconds) : string.Empty;
            if (ReferenceEquals(Picked.FirstOrDefault(), node))
            {
                ShowDetails();
            }
        }

        PropertyChangedEventHandler changed = (_, _) => Dispatcher.UIThread.Post(Show);
        var row = new StackPanel { Orientation = Orientation.Horizontal, MinHeight = ControlSize.Row, Children = { mark, name, duration } };
        var expanded = false;
        row.AttachedToVisualTree += (_, _) =>
        {
            node.PropertyChanged += changed;
            // What changed while the window was hidden.
            Show();
            if (!expanded && node.Kind is (TestNodeKind.Project or TestNodeKind.Module) && row.FindAncestorOfType<TreeViewItem>() is { } item)
            {
                expanded = item.IsExpanded = true;
            }
        };
        row.DetachedFromVisualTree += (_, _) => node.PropertyChanged -= changed;
        Show();
        return row;
    }
}
