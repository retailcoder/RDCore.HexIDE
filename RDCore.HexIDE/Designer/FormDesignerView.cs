using System.Windows.Input;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using RDCore.HexIDE.Platform;
using RDCore.HexIDE.Resources;
using RDCore.SDK.Platform.Protocol;

namespace RDCore.HexIDE.Designer;

/// <summary>
/// The form designer's window: the project's forms to pick from, the picture of the one shown, the pages of the control selected, and at the
/// right a list of the controls with the properties and the events of the selection. With a language server that makes changes, a toolbox, Undo,
/// Redo and Delete too, and the properties can be edited.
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
    private readonly ToggleButton snapToGrid = BarButton(new ToggleButton(), BarIcons.SnapToGrid, Strings.DesignerSnapToGrid);
    private readonly ToggleButton showGrid = BarButton(new ToggleButton(), BarIcons.ShowGrid, Strings.DesignerShowGrid);
    private readonly ToggleButton tabOrder = BarButton(new ToggleButton(), BarIcons.TabOrder, Strings.DesignerTabOrder);
    // Between what acts and what stays on or off.
    private readonly Border separator = new() { Width = 1, Height = 16, Background = Brushes.Gray, Margin = new(4, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock newNameLabel = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new(6, 2) };
    private readonly TextBox newName = new() { MinWidth = 160, MinHeight = ControlSize.Height, Margin = new(2, 1) };
    private readonly DockPanel renaming = new() { IsVisible = false };
    private DesignerControl? renamed;
    private FormItem? renamedOn;
    private readonly DesignSurface surface;
    private readonly ComboBox forms = new() { MinWidth = 140, MinHeight = ControlSize.Height, Margin = new(2, 1) };
    private readonly ComboBox controls = new() { HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = ControlSize.Height, Margin = new(2) };
    private readonly ComboBox pages = new() { MinWidth = 80, MinHeight = ControlSize.Height, Margin = new(2, 1) };
    private readonly PropertiesPanel properties;
    private readonly PanelLayout layout;
    private readonly SidePanels panels;
    private readonly TextBlock status = new() { Margin = new(6, 2), TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel toolbox = new();
    private readonly ScrollViewer tools;
    private readonly Button undo;
    private readonly Button redo;
    private readonly Button delete;
    private readonly StackPanel history;
    private readonly StackPanel grid;
    private readonly Dictionary<string, ToggleButton> classes = [];
    private IReadOnlyList<DesignerClass> offered = [];
    private bool names;

    // The lists are being filled: what they select then isn't the user's choice.
    private bool filling;

    /// <summary>
    /// The window of <paramref name="designer"/>.
    /// </summary>
    /// <param name="designer">The designer it shows.</param>
    /// <param name="folds">The folded groups.</param>
    /// <param name="layout">The widths of the panels and the tab shown.</param>
    /// <param name="makesForms">Whether the server makes new forms.</param>
    /// <param name="newForm">The New Form command.</param>
    public FormDesignerView(FormDesignerViewModel designer, FoldedGroups folds, PanelLayout layout, Func<bool> makesForms, Action newForm)
    {
        this.makesForms = makesForms;
        newFormButton = BarButton(new Button(), BarIcons.NewForm, Strings.NewFormMenuText);
        newFormButton.IsVisible = makesForms();
        newFormButton.Click += (_, _) => newForm();
        this.designer = designer;
        this.folds = folds;
        this.layout = layout;
        names = layout.ShowsNames;
        surface = new DesignSurface(designer);
        properties = new PropertiesPanel(designer, folds, layout, controls);
        controls.ItemTemplate = new FuncDataTemplate<DesignerControl>((control, _) =>
        {
            var text = new TextBlock { Text = control is null ? "" : NameOf(control), TextTrimming = TextTrimming.CharacterEllipsis };
            ToolTip.SetTip(text, text.Text);
            return text;
        });
        AutomationProperties.SetName(controls, Strings.DesignerControls);
        ToolTip.SetTip(forms, Strings.DesignerForms);
        ToolTip.SetTip(controls, Strings.DesignerControls);
        ToolTip.SetTip(pages, Strings.DesignerPages);
        forms.SelectionChanged += (_, _) => Chosen(forms, (FormItem form) => designer.ShowAsync(form));
        controls.SelectionChanged += (_, _) => Chosen(controls, (DesignerControl control) => designer.SelectAsync(control.Control is null ? [] : [control]));
        pages.SelectionChanged += (_, _) => Chosen(pages, (string _) =>
            designer.Selected is [var control] ? designer.SelectPageAsync(control, pages.SelectedIndex) : Task.CompletedTask);

        undo = Command(BarIcons.Undo, Strings.DesignerUndo, () => designer.UndoAsync());
        redo = Command(BarIcons.Redo, Strings.DesignerRedo, () => designer.RedoAsync());
        delete = Command(BarIcons.Delete, Strings.DesignerDelete, () => designer.DeleteAsync());
        surface.ToolUsed += ShowTool;
        tabOrder.IsCheckedChanged += (_, _) => designer.ShowsTabOrder = tabOrder.IsChecked is true;
        snapToGrid.IsChecked = surface.Pointer.SnapsToGrid = layout.SnapToGrid;
        showGrid.IsChecked = surface.ShowsGrid = layout.ShowGrid;
        snapToGrid.IsCheckedChanged += (_, _) => layout.SnapToGrid = surface.Pointer.SnapsToGrid = snapToGrid.IsChecked is true;
        showGrid.IsCheckedChanged += (_, _) => layout.ShowGrid = surface.ShowsGrid = showGrid.IsChecked is true;
        surface.ContextRequested += OnContextRequested;
        newName.KeyDown += OnNewNameKey;
        DockPanel.SetDock(newNameLabel, Dock.Left);
        renaming.Children.AddRange([newNameLabel, newName]);
        // HexIDE's window has F2 for its Object Browser: a binding nearer the keyboard is taken first.
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.F2), Command = new OnTheForm(surface, () => Rename()) });
        tools = new ScrollViewer { Content = toolbox };
        // The page list comes and goes with the selection: at the end, it moves no button.
        history = Pair(undo, redo);
        grid = Pair(snapToGrid, showGrid);
        var bar = new WrapPanel { Orientation = Orientation.Horizontal, Children = { forms, newFormButton, history, delete, separator, tabOrder, grid, pages } };
        DockPanel.SetDock(renaming, Dock.Top);
        var middle = new DockPanel
        {
            Children = { renaming, new ScrollViewer { Content = surface, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto } },
        };
        panels = new SidePanels(layout, tools, middle, properties);
        panels.Sizing += ShowNames;
        SetDock(bar, Dock.Top);
        SetDock(status, Dock.Bottom);
        Children.AddRange([bar, status, panels]);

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

        status.Text = designer.UnderWay is { } underWay ? underWay : designer.Status.Length > 0
            ? designer.Status
            : designer.Selected.Select(control => control.StandIn).FirstOrDefault(why => why is not null) ?? string.Empty;
        undo.IsVisible = redo.IsVisible = delete.IsVisible = separator.IsVisible = snapToGrid.IsVisible = showGrid.IsVisible = designer.CanEdit;
        history.IsVisible = grid.IsVisible = designer.CanEdit;
        if (tools.IsVisible != designer.ShowsToolbox)
        {
            panels.ShowToolbox(designer.ShowsToolbox);
        }

        tabOrder.IsVisible = designer.CanReachCode;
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

        foreach (var tool in classes.Values)
        {
            tool.IsEnabled = designer.CanEdit;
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

    private static Button Command(string shape, string name, Func<Task> invoke)
    {
        var button = BarButton(new Button(), shape, name);
        button.Click += (_, _) => _ = invoke();
        return button;
    }

    /// <summary>
    /// A square button of the bar with an icon alone. <paramref name="name"/> is its tooltip, shown while it is disabled too, and the name a screen
    /// reader says. A toggle that is on has a border in the accent colour around a tinted background, whatever HexIDE's theme paints a checked button.
    /// </summary>
    /// <param name="button">The button to fill.</param>
    /// <param name="shape">The path data of the icon.</param>
    /// <param name="name">What the button does, with its shortcut.</param>
    internal static T BarButton<T>(T button, string shape, string name) where T : ContentControl
    {
        var icon = Icon(ToolIcon.Read(shape, StreamGeometry.Parse));
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        button.Margin = new(2, 1);
        button.Width = button.MinHeight = ControlSize.Height;
        // A list beside it that the system's text size makes taller has it as tall.
        button.VerticalAlignment = VerticalAlignment.Stretch;
        button.Padding = new(0);
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.VerticalContentAlignment = VerticalAlignment.Stretch;
        button.Content = icon;
        if (button is ToggleButton)
        {
            button.Styles.Add(Checked(button));
        }

        AutomationProperties.SetName(button, name);
        ToolTip.SetTip(button, name);
        ToolTip.SetShowOnDisabled(button, true);
        return button;
    }

    /// <summary>
    /// Two buttons of the bar that touch, as one group, with one line between them. A toggle that is on is drawn over its neighbour.
    /// </summary>
    /// <param name="first">The button at the left.</param>
    /// <param name="second">The button at the right.</param>
    internal static StackPanel Pair(Button first, Button second)
    {
        foreach (var button in new[] { first, second })
        {
            button.Margin = default;
            // A theme may show no edge at all, and two such buttons that touch would look like one.
            button.Styles.Add(new Style(one => one.Is<Button>().Template().OfType<ContentPresenter>())
            {
                Setters =
                {
                    new Setter(ContentPresenter.BorderBrushProperty, button.GetResourceObservable("ThemeBorderMidBrush").ToBinding()),
                    new Setter(ContentPresenter.BorderThicknessProperty, new Thickness(1)),
                },
            });
            if (button is ToggleButton toggle)
            {
                toggle.IsCheckedChanged += (_, _) => toggle.ZIndex = toggle.IsChecked is true ? 1 : 0;
            }
        }

        // The two borders that meet are drawn one over the other.
        return new StackPanel { Orientation = Orientation.Horizontal, Spacing = -1, Margin = new(2, 1), Children = { first, second } };
    }

    // A toggle that is on. The style is the button's own and sets the part HexIDE's theme paints, so neither the theme's look of a checked button
    // nor the pointer over it shows instead.
    private static Style Checked(ContentControl button) => new(on => on.OfType<ToggleButton>().Class(":checked").Template().OfType<ContentPresenter>())
    {
        Setters =
        {
            new Setter(ContentPresenter.BackgroundProperty, Accent.Tint),
            new Setter(ContentPresenter.BorderBrushProperty, Accent.Line),
            new Setter(ContentPresenter.BorderThicknessProperty, new Thickness(1)),
            new Setter(ContentPresenter.ForegroundProperty, button.GetResourceObservable("ThemeForegroundBrush").ToBinding()),
        },
    };

    // An icon takes the text's color, in a box of the icons' own size: it is not stretched, so a line stays thin. A screen reader passes over it.
    private static Avalonia.Controls.Shapes.Path Icon(Geometry? shape)
    {
        var icon = new Avalonia.Controls.Shapes.Path { Data = shape, Width = ToolIcon.Size, Height = ToolIcon.Size, VerticalAlignment = VerticalAlignment.Center };
        icon.Bind(Shape.FillProperty, icon.GetObservable(TextElement.ForegroundProperty));
        AutomationProperties.SetAccessibilityView(icon, AccessibilityView.Raw);
        return icon;
    }

    // The toolbox crossed the width from which it shows names.
    private void ShowNames()
    {
        if (names != layout.ShowsNames)
        {
            names = layout.ShowsNames;
            ShowToolbox();
        }
    }

    private void ShowToolbox()
    {
        // A scroll bar would hide half of an icon: the wheel and the keyboard still scroll.
        tools.VerticalScrollBarVisibility = names ? ScrollBarVisibility.Auto : ScrollBarVisibility.Hidden;
        toolbox.Children.Clear();
        classes.Clear();
        if (!names)
        {
            // Without room for a group's heading, every tool shows: nothing could open a folded group.
            foreach (var offer in offered)
            {
                toolbox.Children.Add(classes[offer.ClassName] = Tool(offer));
            }

            ShowTool();
            return;
        }

        foreach (var group in offered.GroupBy(offer => offer.Group))
        {
            var classesOf = new FoldingGroup(folds, "toolbox/" + group.Key, group.Key);
            toolbox.Children.Add(classesOf);
            foreach (var offer in group)
            {
                classesOf.Rows.Children.Add(classes[offer.ClassName] = Tool(offer));
            }
        }

        ShowTool();
    }

    // A class of the toolbox: a click has the next press on the form draw it, and it can be dragged onto the form.
    private ToggleButton Tool(DesignerClass offer)
    {
        var button = new ToggleButton
        {
            Content = ToolContent(offer, names),
            Padding = new(names ? 6 : 0, 4),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = names ? HorizontalAlignment.Stretch : HorizontalAlignment.Center,
            IsEnabled = designer.CanEdit,
            MinHeight = ControlSize.Height,
        };
        // What is shown is a panel: the button's name is its class's label still.
        AutomationProperties.SetName(button, offer.Label);
        ToolTip.SetTip(button, $"{offer.Label}\n{Strings.DesignerToolTip}");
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

    // A class's icon, and its label where there is room or no icon.
    private static DockPanel ToolContent(DesignerClass offer, bool named)
    {
        var icon = Icon(ToolIcon.Read(offer.Icon, StreamGeometry.Parse));
        icon.IsVisible = icon.Data is not null || named;
        var label = new TextBlock
        {
            Text = offer.Label,
            Margin = new(named ? 6 : 0, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            IsVisible = named || icon.Data is null,
        };
        DockPanel.SetDock(icon, Dock.Left);
        return new DockPanel { Children = { icon, label } };
    }

    private static bool Snaps(PointerEventArgs e) => !e.KeyModifiers.HasFlag(KeyModifiers.Alt);

    private void ShowTool()
    {
        foreach (var (name, button) in classes)
        {
            button.IsChecked = name == surface.Pointer.Tool;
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
}
