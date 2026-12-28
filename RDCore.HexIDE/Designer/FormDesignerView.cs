using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using RDCore.HexIDE.Platform;
using RDCore.HexIDE.Resources;
using RDCore.SDK.Platform.Protocol;

namespace RDCore.HexIDE.Designer;

/// <summary>
/// The form designer's window: the project's forms to pick from, the picture of the one shown, a list of its controls, the pages of the
/// selected one, and the properties of the selection. With a language server that makes changes, a toolbox, Undo, Redo and Delete too, and
/// the properties can be edited.
/// </summary>
internal sealed class FormDesignerView : DockPanel, IDisposable
{
    // HexIDE raises no event for a file that changed, nor for the code window that came to the front.
    private static readonly TimeSpan LookEvery = TimeSpan.FromSeconds(1);

    private readonly FormDesignerViewModel designer;
    private readonly DispatcherTimer look;
    private readonly DesignSurface surface;
    private readonly ComboBox forms = new() { MinWidth = 140, Margin = new(2) };
    private readonly ComboBox controls = new() { HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new(2) };
    private readonly ComboBox pages = new() { MinWidth = 80, Margin = new(2) };
    private readonly StackPanel properties = new() { Margin = new(2) };
    private readonly TextBlock status = new() { Margin = new(6, 2), TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel toolbox = new() { Margin = new(2) };
    private readonly ScrollViewer tools;
    private readonly Button undo;
    private readonly Button redo;
    private readonly Button delete;
    private readonly Dictionary<string, ToggleButton> classes = [];
    private IReadOnlyList<DesignerProperty> listed = [];
    private IReadOnlyList<DesignerClass> offered = [];
    private bool editable;

    // A property's text the user is typing: the list isn't filled again until it is saved.
    private TextBox? typing;

    // The lists are being filled: what they select then isn't the user's choice.
    private bool filling;

    /// <summary>
    /// The window of <paramref name="designer"/>.
    /// </summary>
    /// <param name="designer">The designer it shows.</param>
    public FormDesignerView(FormDesignerViewModel designer)
    {
        this.designer = designer;
        surface = new DesignSurface(designer);
        controls.ItemTemplate = new FuncDataTemplate<DesignerControl>((control, _) => new TextBlock { Text = control is null ? "" : NameOf(control) });
        ToolTip.SetTip(forms, Strings.DesignerForms);
        ToolTip.SetTip(controls, Strings.DesignerControls);
        ToolTip.SetTip(pages, Strings.DesignerPages);
        forms.SelectionChanged += (_, _) => Chosen(forms, (FormItem form) => designer.ShowAsync(form));
        controls.SelectionChanged += (_, _) => Chosen(controls, (DesignerControl control) => designer.SelectAsync(control.Control is null ? [] : [control]));
        pages.SelectionChanged += (_, _) => Chosen(pages, (string _) =>
            designer.Selected is [var control] ? designer.SelectPageAsync(control, pages.SelectedIndex) : Task.CompletedTask);

        undo = Command(Strings.DesignerUndo, () => designer.UndoAsync());
        redo = Command(Strings.DesignerRedo, () => designer.RedoAsync());
        delete = Command(Strings.DesignerDelete, () => designer.DeleteAsync());
        surface.ToolUsed += ShowTool;
        tools = new ScrollViewer { Content = toolbox };
        var bar = new WrapPanel { Orientation = Orientation.Horizontal, Children = { forms, pages, undo, redo, delete } };
        var side = new DockPanel { Children = { controls, new ScrollViewer { Content = properties } } };
        SetDock(controls, Dock.Top);
        var body = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,4,220"),
            Children =
            {
                tools,
                new ScrollViewer
                {
                    Content = surface,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                },
                new GridSplitter { ResizeDirection = GridResizeDirection.Columns },
                side,
            },
        };
        for (var column = 0; column < body.Children.Count; column++)
        {
            Grid.SetColumn(body.Children[column], column);
        }

        SetDock(bar, Dock.Top);
        SetDock(status, Dock.Bottom);
        Children.AddRange([bar, status, body]);

        look = new DispatcherTimer(LookEvery, DispatcherPriority.Background, (_, _) => Look()) { IsEnabled = false };
        AttachedToVisualTree += (_, _) =>
        {
            look.Start();
            Look();
        };
        DetachedFromVisualTree += (_, _) => look.Stop();
        designer.Changed += Show;
        Show();
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        look.Stop();
        designer.Changed -= Show;
    }

    private async void Look()
    {
        if (!IsEffectivelyVisible)
        {
            return;
        }

        try
        {
            // The window may have been dragged to another screen.
            await designer.ScaleAsync(TopLevel.GetTopLevel(this)?.RenderScaling ?? 1);
            await designer.LookAsync();
        }
        catch (Exception ex)
        {
            // Nothing awaits a timer: a failure here would end HexIDE.
            Failures.Record(ex);
        }
    }

    private void Chosen<T>(ComboBox list, Func<T, Task> act)
    {
        if (!filling && list.SelectedItem is T item)
        {
            _ = act(item);
        }
    }

    private static string NameOf(DesignerControl control) => control.Control switch
    {
        null => control.ClassName,
        { Index: { } index } name => $"{name.Name}({index}) {control.ClassName}",
        var name => $"{name.Name} {control.ClassName}",
    };

    private void Show()
    {
        filling = true;
        try
        {
            Fill(forms, designer.Forms, designer.Form);
            Fill(controls, designer.Controls, designer.Selected switch
            {
                [] => designer.FormControl,
                [var control] => control,
                _ => null,
            });
            var paged = designer.Selected is [{ Pages.Count: > 0 } one] ? one : null;
            Fill(pages, paged?.Pages ?? [], null);
            pages.SelectedIndex = paged?.SelectedPage ?? -1;
            pages.IsVisible = paged is not null;
        }
        finally
        {
            filling = false;
        }

        status.Text = designer.Status.Length > 0
            ? designer.Status
            : designer.Selected.Select(control => control.StandIn).FirstOrDefault(why => why is not null) ?? string.Empty;
        undo.IsVisible = redo.IsVisible = delete.IsVisible = tools.IsVisible = designer.CanEdit;
        undo.IsEnabled = designer.CanUndo;
        redo.IsEnabled = designer.CanRedo;
        delete.IsEnabled = designer.Selected.Count > 0;
        if (!ReferenceEquals(offered, designer.Toolbox))
        {
            offered = designer.Toolbox;
            ShowToolbox();
        }

        ShowProperties();

        surface.Update();
    }

    private static void Fill<T>(ComboBox list, IReadOnlyList<T> items, T? selected)
    {
        if (list.ItemsSource is not IReadOnlyList<T> shown || !shown.SequenceEqual(items))
        {
            list.ItemsSource = items;
        }

        list.SelectedItem = selected;
    }

    private static Button Command(string label, Func<Task> invoke)
    {
        var button = new Button { Content = label, Margin = new(2) };
        button.Click += (_, _) => _ = invoke();
        return button;
    }

    private void ShowToolbox()
    {
        toolbox.Children.Clear();
        classes.Clear();
        foreach (var group in offered.GroupBy(offer => offer.Group))
        {
            toolbox.Children.Add(Heading(group.Key));
            foreach (var offer in group)
            {
                toolbox.Children.Add(classes[offer.ClassName] = Tool(offer));
            }
        }
    }

    // A class of the toolbox: a click has the next press on the form draw it, and it can be dragged onto the form.
    private ToggleButton Tool(DesignerClass offer)
    {
        var button = new ToggleButton
        {
            Content = offer.Label,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
        };
        ToolTip.SetTip(button, Strings.DesignerToolTip);
        button.Click += (_, _) =>
        {
            surface.Pointer.Tool = button.IsChecked is true ? offer.ClassName : null;
            ShowTool();
        };
        var pressed = false;
        // The button takes these for its own click, so they are seen as handled ones.
        button.AddHandler(PointerPressedEvent, (_, e) => pressed = e.GetCurrentPoint(button).Properties.IsLeftButtonPressed,
            RoutingStrategies.Bubble, handledEventsToo: true);
        button.AddHandler(PointerMovedEvent, (_, e) =>
        {
            if (pressed)
            {
                surface.Pointer.Drag(offer, surface.PointOver(e), Snaps(e));
                surface.InvalidateVisual();
            }
        }, RoutingStrategies.Bubble, handledEventsToo: true);
        button.AddHandler(PointerReleasedEvent, (_, e) =>
        {
            if (pressed && surface.PointOver(e) is { } at)
            {
                _ = surface.Pointer.DropAsync(offer.ClassName, at, Snaps(e));
                surface.InvalidateVisual();
            }

            pressed = false;
        }, RoutingStrategies.Bubble, handledEventsToo: true);
        button.PointerCaptureLost += (_, _) =>
        {
            pressed = false;
            surface.Pointer.Cancel();
            surface.InvalidateVisual();
        };
        return button;
    }

    private static bool Snaps(PointerEventArgs e) => !e.KeyModifiers.HasFlag(KeyModifiers.Alt);

    private void ShowTool()
    {
        foreach (var (name, button) in classes)
        {
            button.IsChecked = name == surface.Pointer.Tool;
        }
    }

    private static TextBlock Heading(string text) => new() { Text = text, FontWeight = FontWeight.Bold, Margin = new(0, 6, 0, 2) };

    private void ShowProperties()
    {
        if (typing is not null || (ReferenceEquals(listed, designer.Properties) && editable == designer.CanEdit))
        {
            return;
        }

        listed = designer.Properties;
        editable = designer.CanEdit;
        // The keyboard stays on the property it was on, whose editor is a new one.
        var focused = properties.Children.OfType<Grid>().FirstOrDefault(row => row.IsKeyboardFocusWithin)?.Tag as string;
        properties.Children.Clear();
        foreach (var category in listed.GroupBy(property => property.Category))
        {
            properties.Children.Add(Heading(category.Key));
            foreach (var property in category)
            {
                var row = Row(property);
                properties.Children.Add(row);
                if (property.Name == focused)
                {
                    row.Children[1].Focus();
                }
            }
        }
    }

    private Grid Row(DesignerProperty property)
    {
        var name = new TextBlock { Text = property.Name, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        var value = editable && !property.IsReadOnly ? Editor(property) : new TextBlock { Text = Label(property), TextTrimming = TextTrimming.CharacterEllipsis };
        name.FontWeight = property.IsDefault ? FontWeight.Normal : FontWeight.Bold;
        var row = new Grid { Tag = property.Name, ColumnDefinitions = new ColumnDefinitions("*,*,Auto"), Background = Brushes.Transparent, Children = { name, value } };
        Grid.SetColumn(value, 1);
        if (editable && property is { IsReadOnly: false, IsDefault: false, Editor: not DesignerEditor.None })
        {
            var (form, of) = (designer.Form, designer.PropertiesOf);
            var reset = Command("↺", () => SetAsync(form, of, property, null));
            ToolTip.SetTip(reset, Strings.DesignerReset);
            row.Children.Add(reset);
            Grid.SetColumn(reset, 2);
        }

        if (property.Description.Length > 0)
        {
            ToolTip.SetTip(name, property.Description);
        }

        return row;
    }

    private Control Editor(DesignerProperty property)
    {
        var (form, of) = (designer.Form, designer.PropertiesOf);
        switch (property.Editor)
        {
            case DesignerEditor.None:
                return new TextBlock { Text = Label(property), TextTrimming = TextTrimming.CharacterEllipsis };
            case DesignerEditor.YesNo:
                // Neither yes nor no while the selected controls differ.
                var check = new CheckBox { IsChecked = bool.TryParse(property.Value, out var yes) ? yes : null };
                check.IsCheckedChanged += (_, _) =>
                {
                    if (check.IsChecked is { } value)
                    {
                        _ = SetAsync(form, of, property, value ? bool.TrueString : bool.FalseString);
                    }
                };
                return check;
            case DesignerEditor.Choice:
                var choices = new ComboBox
                {
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    ItemsSource = property.Choices,
                    ItemTemplate = new FuncDataTemplate<DesignerChoice>((choice, _) => new TextBlock { Text = choice?.Label }),
                    SelectedItem = property.Choices.FirstOrDefault(choice => choice.Value == property.Value),
                };
                choices.SelectionChanged += (_, _) =>
                {
                    if (choices.SelectedItem is DesignerChoice choice)
                    {
                        _ = SetAsync(form, of, property, choice.Value);
                    }
                };
                return choices;
            default:
                return TextEditor(form, of, property);
        }
    }

    // Saved by Enter or when the keyboard goes elsewhere; Escape brings the value back.
    private TextBox TextEditor(FormItem? form, IReadOnlyList<DesignerControlName> of, DesignerProperty property)
    {
        var original = property.Value ?? string.Empty;
        var text = new TextBox { Text = original };
        text.TextChanged += (_, _) => typing = text.IsKeyboardFocusWithin && text.Text != original ? text : typing == text ? null : typing;
        void Save()
        {
            if (typing == text)
            {
                typing = null;
                _ = SetAsync(form, of, property, text.Text ?? string.Empty);
                // The list may have waited for this text.
                Dispatcher.UIThread.Post(ShowProperties);
            }
        }

        text.LostFocus += (_, _) => Save();
        text.KeyDown += (_, e) =>
        {
            if (e.Key is Key.Enter)
            {
                Save();
                e.Handled = true;
            }
            else if (e.Key is Key.Escape)
            {
                text.Text = original;
                e.Handled = true;
            }
        };
        return text;
    }

    // What the user began on another form isn't this one's.
    private Task SetAsync(FormItem? form, IReadOnlyList<DesignerControlName> of, DesignerProperty property, string? value) =>
        form == designer.Form ? designer.SetAsync(of, property, value) : Task.CompletedTask;

    // Only ever shown: an editor starts from the value itself.
    private static string Label(DesignerProperty property) =>
        property.Display ?? property.Choices.FirstOrDefault(choice => choice.Value == property.Value)?.Label ?? property.Value ?? string.Empty;
}
