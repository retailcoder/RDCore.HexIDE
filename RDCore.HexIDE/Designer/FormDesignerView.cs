using System.Windows.Input;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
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
    private readonly FoldedGroups folds;
    private readonly Func<bool> makesForms;
    private readonly Button newFormButton;
    private readonly Button events = new() { Content = Strings.DesignerEvents, Margin = new(2) };
    private readonly ToggleButton tabOrder = new() { Content = Strings.DesignerTabOrder, Margin = new(2) };
    private readonly MenuFlyout eventList = new();
    private readonly TextBlock newNameLabel = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new(6, 2) };
    private readonly TextBox newName = new() { MinWidth = 160, Margin = new(2) };
    private readonly DockPanel renaming = new() { IsVisible = false };
    private DesignerControl? renamed;
    private FormItem? renamedOn;
    private (DesignerControlName? Control, IReadOnlyList<DesignerEvent> Events) listedEvents = (null, []);
    private readonly DesignSurface surface;
    private readonly ComboBox forms = new() { MinWidth = 140, Margin = new(2) };
    private readonly ComboBox controls = new() { HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new(2) };
    private readonly ComboBox pages = new() { MinWidth = 80, Margin = new(2) };
    private readonly PropertyList properties;
    private readonly TextBlock status = new() { Margin = new(6, 2), TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel toolbox = new() { Margin = new(2) };
    private readonly ScrollViewer tools;
    private readonly Button undo;
    private readonly Button redo;
    private readonly Button delete;
    private readonly Dictionary<string, ToggleButton> classes = [];
    private IReadOnlyList<DesignerClass> offered = [];

    // The lists are being filled: what they select then isn't the user's choice.
    private bool filling;

    /// <summary>
    /// The window of <paramref name="designer"/>.
    /// </summary>
    /// <param name="designer">The designer it shows.</param>
    /// <param name="folds">The folded groups.</param>
    /// <param name="makesForms">Whether the server makes new forms.</param>
    /// <param name="newForm">The New Form command.</param>
    public FormDesignerView(FormDesignerViewModel designer, FoldedGroups folds, Func<bool> makesForms, Action newForm)
    {
        this.makesForms = makesForms;
        newFormButton = new Button { Content = Strings.NewFormMenuText, Margin = new(2), IsVisible = makesForms() };
        newFormButton.Click += (_, _) => newForm();
        this.designer = designer;
        this.folds = folds;
        surface = new DesignSurface(designer);
        properties = new PropertyList(designer, folds);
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
        eventList.Opening += (_, _) => _ = designer.RefreshEventsAsync();
        events.Flyout = eventList;
        tabOrder.IsCheckedChanged += (_, _) => designer.ShowsTabOrder = tabOrder.IsChecked is true;
        surface.ContextRequested += OnContextRequested;
        newName.KeyDown += OnNewNameKey;
        DockPanel.SetDock(newNameLabel, Dock.Left);
        renaming.Children.AddRange([newNameLabel, newName]);
        // HexIDE's window has F2 for its Object Browser: a binding nearer the keyboard is taken first.
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.F2), Command = new OnTheForm(surface, () => Rename()) });
        tools = new ScrollViewer { Content = toolbox };
        var bar = new WrapPanel { Orientation = Orientation.Horizontal, Children = { forms, newFormButton, pages, undo, redo, delete, tabOrder } };
        var lists = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { controls, events } };
        Grid.SetColumn(events, 1);
        var over = new StackPanel { Children = { lists, renaming } };
        DockPanel.SetDock(over, Dock.Top);
        var middle = new DockPanel
        {
            Children = { over, new ScrollViewer { Content = surface, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto } },
        };
        var side = new ScrollViewer { Content = properties };
        var body = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,4,220"),
            Children =
            {
                tools,
                middle,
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

        // The server may have started, or gone, since the last look.
        newFormButton.IsVisible = makesForms();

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
        events.IsVisible = tabOrder.IsVisible = designer.CanReachCode;
        ShowEvents();
        if (renaming.IsVisible && (designer.Form != renamedOn || !designer.CanReachCode))
        {
            renaming.IsVisible = false;
        }

        undo.IsEnabled = designer.CanUndo;
        redo.IsEnabled = designer.CanRedo;
        delete.IsEnabled = designer.Selected.Count > 0;
        if (!ReferenceEquals(offered, designer.Toolbox))
        {
            offered = designer.Toolbox;
            ShowToolbox();
        }

        properties.Update();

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
            var classesOf = new FoldingGroup(folds, "toolbox/" + group.Key, group.Key);
            toolbox.Children.Add(classesOf);
            foreach (var offer in group)
            {
                classesOf.Rows.Children.Add(classes[offer.ClassName] = Tool(offer));
            }
        }
    }

    // A class of the toolbox: a click has the next press on the form draw it, and it can be dragged onto the form.
    private ToggleButton Tool(DesignerClass offer)
    {
        var button = new ToggleButton
        {
            Content = ToolContent(offer),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
        };
        // What is shown is a panel: the button's name is its class's label still.
        AutomationProperties.SetName(button, offer.Label);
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

    // A class's icon and label. The icon takes the text's color, in a box of the icons' own size: it is not stretched, so a line stays thin.
    private static StackPanel ToolContent(DesignerClass offer)
    {
        var icon = new Avalonia.Controls.Shapes.Path
        {
            Data = ToolIcon.Read(offer.Icon, StreamGeometry.Parse),
            Width = ToolIcon.Size,
            Height = ToolIcon.Size,
            VerticalAlignment = VerticalAlignment.Center,
        };
        icon.Bind(Shape.FillProperty, icon.GetObservable(TextElement.ForegroundProperty));
        AutomationProperties.SetAccessibilityView(icon, AccessibilityView.Raw);
        var label = new TextBlock { Text = offer.Label, VerticalAlignment = VerticalAlignment.Center };
        return new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { icon, label } };
    }

    private static bool Snaps(PointerEventArgs e) => !e.KeyModifiers.HasFlag(KeyModifiers.Alt);

    private void ShowTool()
    {
        foreach (var (name, button) in classes)
        {
            button.IsChecked = name == surface.Pointer.Tool;
        }
    }

    // The events of the control selected, or of the form: choosing one does what a double-click does.
    private void ShowEvents()
    {
        var control = designer.Selected is [var one] ? one : null;
        events.IsEnabled = designer.Events.Count > 0;
        // Left as it is while nothing differs: the menu may be open, the keyboard in it.
        if (listedEvents.Control == control?.Control && listedEvents.Events.SequenceEqual(designer.Events))
        {
            return;
        }

        listedEvents = (control?.Control, designer.Events);
        eventList.Items.Clear();
        foreach (var offered in designer.Events)
        {
            var item = new MenuItem
            {
                Header = new TextBlock
                {
                    Text = offered.IsDefault ? Strings.DesignerDefaultEvent(offered.Name) : offered.Name,
                    FontWeight = offered.IsHandled ? FontWeight.Bold : FontWeight.Normal,
                },
            };
            if (offered.Description.Length > 0)
            {
                ToolTip.SetTip(item, offered.Description);
            }

            item.Click += (_, _) => _ = designer.GoToHandlerAsync(control, offered.Name);
            eventList.Items.Add(item);
        }
    }

    private void Rename()
    {
        if (designer.RenameTarget is not var (control, current))
        {
            return;
        }

        (renamed, renamedOn) = (control, designer.Form);
        newNameLabel.Text = Strings.DesignerNewName(current);
        newName.Text = current;
        renaming.IsVisible = true;
        // Once the menu it may come from is closed.
        Dispatcher.UIThread.Post(() =>
        {
            newName.Focus();
            newName.SelectAll();
        });
    }

    private async void OnNewNameKey(object? sender, KeyEventArgs e)
    {
        if (e.Key is Key.Escape)
        {
            e.Handled = true;
            CloseRename();
        }
        else if (e.Key is Key.Enter && renamed is { } control)
        {
            e.Handled = true;
            try
            {
                // Open while it is refused: the name can be changed and tried again.
                if (await designer.RenameAsync(control.Control, newName.Text ?? string.Empty))
                {
                    CloseRename();
                }
            }
            catch (Exception ex)
            {
                Failures.Record(ex);
            }
        }
    }

    private void CloseRename()
    {
        // Only from the name box: the keyboard may have gone to the property list since the rename was asked.
        var here = renaming.IsKeyboardFocusWithin;
        renaming.IsVisible = false;
        if (here)
        {
            surface.Focus();
        }
    }

    // The right button, Shift+F10 and the Menu key: the control under the mouse is selected first.
    private async void OnContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        e.Handled = true;
        try
        {
            var target = surface.Under(e) ?? (e.TryGetPosition(surface, out _) ? designer.FormControl : designer.RenameTarget?.Control);
            if (target is null || !designer.CanReachCode)
            {
                return;
            }

            surface.Focus();
            if (!designer.Selected.Contains(target))
            {
                await designer.SelectAsync(target.Control is null ? [] : [target]);
            }

            var rename = new MenuItem { Header = Strings.DesignerRename, InputGesture = new KeyGesture(Key.F2) };
            rename.Click += (_, _) => Rename();
            new MenuFlyout { Items = { rename } }.ShowAt(surface, showAtPointer: true);
        }
        catch (Exception ex)
        {
            Failures.Record(ex);
        }
    }

    // A key of the form: it does nothing while the keyboard is elsewhere, in the property list above all.
    private sealed class OnTheForm(Control form, Action invoke) : ICommand
    {
        public event EventHandler? CanExecuteChanged
        {
            add { }
            remove { }
        }

        public bool CanExecute(object? parameter) => form.IsFocused;

        public void Execute(object? parameter) => invoke();
    }

    // What the user began on another form isn't this one's.
    private Task SetAsync(FormItem? form, IReadOnlyList<DesignerControlName> of, DesignerProperty property, string? value) =>
        form == designer.Form ? designer.SetAsync(of, property, value) : Task.CompletedTask;

    // Only ever shown: an editor starts from the value itself.
    private static string Label(DesignerProperty property) =>
        property.Display ?? property.Choices.FirstOrDefault(choice => choice.Value == property.Value)?.Label ?? property.Value ?? string.Empty;
}
