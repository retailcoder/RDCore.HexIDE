using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using RDCore.HexIDE.Resources;
using RDCore.SDK.Platform.Protocol;

namespace RDCore.HexIDE.Designer;

/// <summary>
/// The events of the control selected, or of the form, by name, those that have a procedure in bold. The button of a row, a double-click and
/// Enter go to the procedure, written first when there is none.
/// </summary>
internal sealed class EventList : DockPanel
{
    private readonly FormDesignerViewModel designer;
    private readonly TextBlock note = new() { Margin = new(6, 4), TextWrapping = TextWrapping.Wrap };
    private readonly ListBox list = new() { BorderThickness = new(0) };
    // The rows by the event's name, which stay from one answer to the next.
    private Dictionary<string, ListBoxItem> rows = [];
    private IReadOnlyList<DesignerEvent> listed = [];

    /// <param name="designer">The designer.</param>
    public EventList(FormDesignerViewModel designer)
    {
        this.designer = designer;
        AutomationProperties.SetName(list, Strings.DesignerEvents);
        // What is cut has its tooltip: nothing scrolls sideways.
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        list.DoubleTapped += (_, e) =>
        {
            // The button's own clicks are its own.
            if (e.Source is Visual pressed && pressed.FindAncestorOfType<Button>(includeSelf: true) is null)
            {
                GoTo(Picked);
            }
        };
        // Before the row sees the key; on the button of a row, Enter presses the button.
        list.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key is Key.Enter && e.Source is not Button)
            {
                e.Handled = true;
                GoTo(Picked);
            }
        }, RoutingStrategies.Tunnel);
        SetDock(note, Dock.Top);
        Children.AddRange([note, list]);
    }

    private string? Picked => (list.SelectedItem as ListBoxItem)?.Tag as string;

    /// <summary>
    /// What a screen reader says of an event: its name, and in words what the row shows by its weight.
    /// </summary>
    /// <param name="offered">The event.</param>
    public static string NameOf(DesignerEvent offered) => string.Join(", ", new[]
    {
        offered.Name,
        offered.IsDefault ? Strings.DesignerEventIsDefault : null,
        offered.IsHandled ? Strings.DesignerEventIsHandled : null,
    }.OfType<string>());

    /// <summary>
    /// Shows the designer's events as they are now, leaving the row picked and the keyboard where they were.
    /// </summary>
    public void Update()
    {
        note.Text = designer.EventsNote;
        note.IsVisible = note.Text.Length > 0;
        var events = designer.EventsByName;
        if (listed.SequenceEqual(events))
        {
            return;
        }

        listed = events;
        var (picked, focused) = (Picked, list.IsKeyboardFocusWithin);
        var before = rows;
        rows = events.ToDictionary(offered => offered.Name, offered => before.GetValueOrDefault(offered.Name) ?? Row(offered.Name));
        foreach (var offered in events)
        {
            Show(rows[offered.Name], offered);
        }

        Keep.Only(list.Items, [.. events.Select(offered => rows[offered.Name])]);
        list.SelectedItem = picked is null ? null : rows.GetValueOrDefault(picked);
        // The row that had the keyboard is gone.
        if (focused && !list.IsKeyboardFocusWithin)
        {
            list.UpdateLayout();
            (list.SelectedItem as ListBoxItem)?.Focus();
        }
    }

    private ListBoxItem Row(string name)
    {
        var text = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        var go = new Button
        {
            Content = "…",
            Margin = new(2, 0),
            Width = ControlSize.Row,
            MinHeight = ControlSize.Row,
            Padding = new(0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        go.Click += (_, _) => GoTo(name);
        SetDock(go, Dock.Right);
        var row = new ListBoxItem
        {
            Tag = name,
            Padding = new(4, ControlSize.RowGap / 2),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Content = new DockPanel { Children = { go, text } },
        };
        RowHighlight.OfItem(row);
        return row;
    }

    private static void Show(ListBoxItem row, DesignerEvent offered)
    {
        if (row.Content is not DockPanel { Children: [Button go, TextBlock text] })
        {
            return;
        }

        text.Text = offered.IsDefault ? Strings.DesignerDefaultEvent(offered.Name) : offered.Name;
        text.FontWeight = offered.IsHandled ? FontWeight.Bold : FontWeight.Normal;
        var action = offered.IsHandled ? Strings.DesignerGoToEvent(offered.Name) : Strings.DesignerWriteEvent(offered.Name);
        AutomationProperties.SetName(go, action);
        ToolTip.SetTip(go, action);
        AutomationProperties.SetName(row, NameOf(offered));
        ToolTip.SetTip(row, offered.Description.Length > 0 ? $"{NameOf(offered)}\n{offered.Description}" : NameOf(offered));
    }

    private void GoTo(string? name)
    {
        if (name is not null && designer.Selected.Count <= 1)
        {
            _ = designer.GoToHandlerAsync(designer.Selected is [var one] ? one : null, name);
        }
    }
}
