using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using RDCore.HexIDE.Platform;
using RDCore.HexIDE.Resources;
using RDCore.SDK.Platform.Protocol;

namespace RDCore.HexIDE.Designer;

/// <summary>
/// The dialog behind the <c>[...]</c> of a collection: a row for each item, a cell for each column the language server lists, and a last row
/// that becomes an item when something is typed in it.
/// </summary>
internal sealed class ItemsDialog : RDCoreDialog
{
    private const double NumberWidth = 32;
    private const double CellPadding = 4;

    private readonly ItemTable table;
    private readonly Func<IReadOnlyList<DesignerItem>, Task<string?>> apply;
    private readonly ItemsControl list;
    private readonly ScrollViewer scroll;
    private readonly Grid header = new();
    private readonly Button up;
    private readonly Button down;
    private readonly Button delete;
    private readonly Button copy = Answer(new() { Content = Strings.DesignerItemsCopy, IsVisible = false, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom });
    private readonly Button ok = new() { Content = Strings.Ok, IsDefault = true };
    private readonly Button cancel = new() { Content = Strings.DesignerCancel, IsCancel = true };
    private readonly TextBlock problem = new() { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.SemiBold, IsVisible = false, Margin = new(0, 4) };
    private readonly Control body;

    // The row and column that had the keyboard last: a button that takes it acts on them.
    private TableRow current;
    private int column;
    private bool applying;

    /// <param name="title">The window's title.</param>
    /// <param name="items">The items, which <see cref="ItemTable.CanEdit"/> says a dialog can change.</param>
    /// <param name="apply">Saves the items: null when it did, else why it did not, and the dialog stays.</param>
    public ItemsDialog(string title, DesignerItems items, Func<IReadOnlyList<DesignerItem>, Task<string?>> apply) : base(title)
    {
        table = new ItemTable(items);
        this.apply = apply;
        current = table.Rows[0];
        column = table.FirstWritable;
        Width = 560;
        Height = 380;
        MinWidth = 380;
        MinHeight = 240;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        header.ColumnDefinitions = Columns();
        header.Children.Add(Line(Heading("#", HorizontalAlignment.Center), new(1)));
        for (var index = 0; index < table.Columns.Count; index++)
        {
            var of = table.Columns[index];
            var name = Heading(of.Name, HorizontalAlignment.Left);
            ToolTip.SetTip(name, of.Description.Length > 0 ? of.Description : of.Name);
            var cell = Line(name, new(0, 1, 1, 1));
            Grid.SetColumn(cell, index + 1);
            header.Children.Add(cell);
        }

        list = new ItemsControl
        {
            ItemsSource = table.Rows,
            ItemTemplate = new FuncDataTemplate<TableRow>((row, _) => row is null ? null : new ItemRow(this, row), supportsRecycling: false),
            ItemsPanel = new FuncTemplate<Panel?>(() => new VirtualizingStackPanel()),
        };
        list.ContainerPrepared += (_, _) => Dispatcher.UIThread.Post(Refresh);
        // The list keeps the row that has the keyboard while it is out of sight, and with it the caret: its panel keeps the container named
        // here. The list names the box itself when it gets the keyboard, so this comes after.
        list.AddHandler(GotFocusEvent, (_, _) => KeepRow(), handledEventsToo: true);
        scroll = new ScrollViewer { Content = list, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        // The headings stay over their columns whatever a scroll bar takes.
        scroll.LayoutUpdated += (_, _) =>
        {
            var margin = new Thickness(0, 0, Math.Max(0, scroll.Bounds.Width - scroll.Viewport.Width), 0);
            if (header.Margin != margin)
            {
                header.Margin = margin;
            }
        };

        // A screen reader says a refusal when it comes.
        AutomationProperties.SetLiveSetting(problem, AutomationLiveSetting.Assertive);

        up = Command(BarIcons.MoveUp, Strings.DesignerItemsUp, Key.Up, KeyModifiers.Alt);
        down = Command(BarIcons.MoveDown, Strings.DesignerItemsDown, Key.Down, KeyModifiers.Alt);
        delete = Command(BarIcons.Delete, Strings.DesignerItemsDelete, Key.Delete, KeyModifiers.Control);
        copy.Click += (_, _) => _ = CopyAsync();
        ok.Click += (_, _) => _ = AcceptAsync();
        cancel.Click += (_, _) => Close();

        var bar = new WrapPanel { Margin = new(0, 0, 0, 4), Children = { Bar.Group(up, down), delete } };
        var rows = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top);
        DockPanel.SetDock(header, Dock.Top);
        rows.Children.AddRange([bar, header, scroll]);
        body = rows;

        var answers = Answers(ok, cancel);
        Grid.SetColumn(answers, 1);
        var buttons = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new(0, 8, 0, 0), Children = { copy, answers } };

        var content = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto,Auto"), Margin = new(12) };
        var above = new TextBlock { Text = items.Note, TextWrapping = TextWrapping.Wrap, Margin = new(0, 0, 0, 8), IsVisible = items.Note is { Length: > 0 } };
        Grid.SetRow(body, 1);
        Grid.SetRow(problem, 2);
        Grid.SetRow(buttons, 3);
        content.Children.AddRange([above, body, problem, buttons]);
        Content = content;

        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        AddHandler(TextInputEvent, (_, e) => ShowCellOf(e.Source), RoutingStrategies.Tunnel);
        Opened += (_, _) => Go(new ItemCell(0, table.FirstWritable));
        // What was sent may still be saved: the dialog stays until the answer.
        Closing += (_, e) => e.Cancel |= applying;
        Enable();
    }

    /// <summary>
    /// Takes a text pasted in a cell: one line of one cell goes into the cell, anything more makes items or fills columns
    /// (<see cref="ItemTable.Paste"/>).
    /// </summary>
    /// <param name="box">The cell's box. It need not have the keyboard: its menu's Paste is taken on a right click, which doesn't give it.</param>
    /// <param name="text">The text.</param>
    internal void Paste(TextBox box, string text)
    {
        var lines = ItemTable.Cells(text);
        if (ItemTable.OneCell(lines) is { } one)
        {
            if (!box.IsReadOnly)
            {
                box.SelectedText = one;
            }

            return;
        }

        if (lines.Count == 0)
        {
            return;
        }

        var at = box.Tag is int of ? of : column;
        var row = box.FindAncestorOfType<ItemRow>()?.Row ?? current;
        var last = table.Paste(table.Rows.IndexOf(row), at, lines);
        Go(new ItemCell(last, Math.Max(at, table.FirstWritable)));
    }

    private ColumnDefinitions Columns()
    {
        var columns = new ColumnDefinitions { new ColumnDefinition(new GridLength(NumberWidth)) };
        for (var index = 0; index < table.Columns.Count; index++)
        {
            columns.Add(new ColumnDefinition(new GridLength(index == 0 ? 2 : 1, GridUnitType.Star)) { MinWidth = 48 });
        }

        return columns;
    }

    // A cell of the table, with its share of the lines: each draws its right and bottom one, and the first row and column the others.
    private static Border Line(Control content, Thickness lines)
    {
        var cell = new Border { Child = content, BorderThickness = lines };
        cell.Bind(Border.BorderBrushProperty, cell.GetResourceObservable("ThemeBorderMidBrush").ToBinding());
        return cell;
    }

    private static TextBlock Heading(string text, HorizontalAlignment alignment) => new()
    {
        Text = text,
        Margin = new(CellPadding, 0),
        MinHeight = ControlSize.Row,
        Padding = new(0, 3),
        HorizontalAlignment = alignment,
        FontWeight = FontWeight.SemiBold,
        TextTrimming = TextTrimming.CharacterEllipsis,
    };

    // A button of the dialog's bar, as the designer's are, which does what a key does in the table. The keyboard stays on it: in a cell, the
    // next Space would be typed over the item. So it is disabled only once it loses the keyboard (Enable), and until then may do nothing.
    private Button Command(string shape, string name, Key key, KeyModifiers modifiers)
    {
        var button = Bar.Button(new Button(), shape, name);
        button.Click += (_, _) =>
        {
            button.Focus();
            Press(key, modifiers, onBar: true);
        };
        button.LostFocus += (_, _) => Enable();
        return button;
    }

    // The mouse's wheel can take the cell that has the keyboard out of sight: what is typed or pressed there brings it back.
    private void ShowCellOf(object? source)
    {
        if (source is TextBox { Tag: int } box && table.Rows.IndexOf(current) is >= 0 and var index)
        {
            list.ScrollIntoView(index);
            list.UpdateLayout();
            box.BringIntoView();
        }
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt))
        {
            ShowCellOf(e.Source);
        }

        if (e is { Key: Key.Enter, KeyModifiers: KeyModifiers.Control })
        {
            e.Handled = true;
            _ = AcceptAsync();
        }
        else if (e.Source is TextBox { Tag: int } && Press(e.Key, e.KeyModifiers))
        {
            e.Handled = true;
        }
    }

    // A key of the table, from the cell that had the keyboard last; whether the table took it.
    private bool Press(Key key, KeyModifiers modifiers, bool onBar = false)
    {
        if (applying || table.Press(key, modifiers, new ItemCell(table.Rows.IndexOf(current), column)) is not { } to)
        {
            return false;
        }

        Go(to, onBar);
        return true;
    }

    // The user goes to a cell, scrolled to where need be, and the keyboard with them unless it stays on the bar.
    private void Go(ItemCell cell, bool onBar = false)
    {
        (current, column) = (table.Rows[cell.Row], cell.Column);
        list.ScrollIntoView(cell.Row);
        list.UpdateLayout();
        Refresh();
        if (onBar)
        {
            KeepRow();
        }
        else if ((list.ContainerFromIndex(cell.Row) as ContentPresenter)?.Child is ItemRow row)
        {
            row.Cells[cell.Column].Focus(NavigationMethod.Tab);
        }

        Enable();
    }

    private void KeepRow() => KeyboardNavigation.SetTabOnceActiveElement(list, list.ContainerFromIndex(table.Rows.IndexOf(current)));

    // The rows that are laid out show what the table has: their numbers move with the items.
    private void Refresh()
    {
        foreach (var row in list.GetRealizedContainers().OfType<ContentPresenter>().Select(container => container.Child).OfType<ItemRow>())
        {
            row.Show();
        }
    }

    private void Enable()
    {
        var index = table.Rows.IndexOf(current);
        foreach (var (button, can) in new[] { (up, table.CanMove(index, -1)), (down, table.CanMove(index, 1)), (delete, table.CanDelete(index)) })
        {
            button.IsEnabled = button.IsFocused || (can && !applying);
        }

        ok.IsEnabled = cancel.IsEnabled = body.IsEnabled = !applying;
    }

    private async Task AcceptAsync()
    {
        if (applying)
        {
            return;
        }

        if (!table.IsChanged)
        {
            Close();
            return;
        }

        applying = true;
        problem.IsVisible = false;
        Enable();
        string? why;
        try
        {
            why = await apply(table.Items);
        }
        catch (Exception ex)
        {
            Failures.Record(ex);
            why = FormDesignerViewModel.ReasonOf(ex);
        }

        applying = false;
        Enable();
        if (why is null)
        {
            Close();
            return;
        }

        problem.IsVisible = true;
        problem.Text = why;
        // Whatever the reason, what was typed here may not be saved, and is there to copy.
        copy.IsVisible = true;
        Go(new ItemCell(table.Rows.IndexOf(current), column));
    }

    private async Task CopyAsync()
    {
        if (GetTopLevel(this)?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(table.Copied());
        }
    }

    // One row's cells. A box's Tag is its column, which tells a cell's box from any other.
    private sealed class ItemRow : Grid
    {
        private readonly ItemsDialog dialog;
        private readonly TableRow row;
        private readonly TextBlock number = new() { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };

        public ItemRow(ItemsDialog dialog, TableRow row)
        {
            this.dialog = dialog;
            this.row = row;
            ColumnDefinitions = dialog.Columns();
            MinHeight = ControlSize.Row;
            Children.Add(Line(number, new(1, 0, 1, 1)));
            var cells = Enumerable.Range(0, dialog.table.Columns.Count).Select(Cell).ToList();
            Cells = [.. cells.Select(cell => cell.Box)];
            Children.AddRange(cells.Select(cell => cell.Place));
            RowHighlight.OfRow(this);
            Show();
        }

        public IReadOnlyList<TextBox> Cells { get; }

        public TableRow Row => row;

        public void Show()
        {
            var index = dialog.table.Rows.IndexOf(row);
            if (index < 0)
            {
                return;
            }

            number.Text = row.IsNew ? "*" : (index + 1).ToString(CultureInfo.CurrentCulture);
            for (var cell = 0; cell < Cells.Count; cell++)
            {
                var text = dialog.table.TextOf(index, cell);
                if ((Cells[cell].Text ?? string.Empty) != text)
                {
                    Cells[cell].Text = text;
                }

                AutomationProperties.SetName(Cells[cell], $"{dialog.table.Columns[cell].Name} {number.Text}");
            }
        }

        private (TextBox Box, Control Place) Cell(int column)
        {
            var box = new TextBox
            {
                Tag = column,
                MinHeight = ControlSize.Row,
                MinWidth = 0,
                // The table's lines are the cell's edges: the box has none of its own.
                BorderThickness = default,
                Background = Brushes.Transparent,
                Padding = new(CellPadding, 0),
                VerticalContentAlignment = VerticalAlignment.Center,
                IsReadOnly = !dialog.table.Writable(column),
            };
            // The cell that has the keyboard has a ring inside its lines, which every theme shows.
            var ring = new Border { BorderBrush = Accent.Line, BorderThickness = new(2), IsHitTestVisible = false, IsVisible = false };
            var place = Line(new Panel { Children = { box, ring } }, new(0, 0, 1, 1));
            Grid.SetColumn(place, column + 1);
            box.LostFocus += (_, _) => ring.IsVisible = false;
            box.GotFocus += (_, _) =>
            {
                ring.IsVisible = true;
                (dialog.current, dialog.column) = (row, column);
                dialog.Enable();
            };
            box.PropertyChanged += (_, e) =>
            {
                if (e.Property != TextBox.TextProperty || dialog.table.Rows.IndexOf(row) is not (>= 0 and var index))
                {
                    return;
                }

                var wasNew = row.IsNew;
                dialog.table.Type(index, column, box.Text ?? string.Empty);
                if (wasNew && !row.IsNew)
                {
                    Show();
                    dialog.Enable();
                }
            };
            box.PastingFromClipboard += async (_, e) =>
            {
                e.Handled = true;
                try
                {
                    if (GetTopLevel(box)?.Clipboard is { } clipboard && await clipboard.TryGetTextAsync() is { } text)
                    {
                        dialog.Paste(box, text);
                    }
                }
                catch (Exception ex)
                {
                    Failures.Record(ex);
                }
            };
            return (box, place);
        }
    }
}
