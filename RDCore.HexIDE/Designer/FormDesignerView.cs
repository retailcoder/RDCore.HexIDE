using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using RDCore.HexIDE.Resources;
using RDCore.SDK.Platform.Protocol;

namespace RDCore.HexIDE.Designer;

/// <summary>
/// The form designer's window: the project's forms to pick from, the picture of the one shown, a list of its controls, the pages of the
/// selected one, and the properties of the selection.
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
    private IReadOnlyList<DesignerProperty> listed = [];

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

        var bar = new WrapPanel { Orientation = Orientation.Horizontal, Children = { forms, pages } };
        var side = new DockPanel { Children = { controls, new ScrollViewer { Content = properties } } };
        SetDock(controls, Dock.Top);
        var body = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,4,220"),
            Children =
            {
                new ScrollViewer
                {
                    Content = surface,
                    HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                },
                new GridSplitter { ResizeDirection = GridResizeDirection.Columns },
                side,
            },
        };
        Grid.SetColumn(body.Children[1], 1);
        Grid.SetColumn(side, 2);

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
        if (IsEffectivelyVisible)
        {
            // The window may have been dragged to another screen.
            await designer.ScaleAsync(TopLevel.GetTopLevel(this)?.RenderScaling ?? 1);
            await designer.LookAsync();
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
        if (!ReferenceEquals(listed, designer.Properties))
        {
            listed = designer.Properties;
            ShowProperties();
        }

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

    private void ShowProperties()
    {
        properties.Children.Clear();
        foreach (var category in listed.GroupBy(property => property.Category))
        {
            properties.Children.Add(new TextBlock { Text = category.Key, FontWeight = FontWeight.Bold, Margin = new(0, 6, 0, 2) });
            foreach (var property in category)
            {
                properties.Children.Add(Row(property));
            }
        }
    }

    private static Control Row(DesignerProperty property)
    {
        var name = new TextBlock { Text = property.Name, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        Control value = new TextBlock { Text = Label(property), TextTrimming = TextTrimming.CharacterEllipsis };
        value.Opacity = property.IsDefault ? 0.6 : 1;
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), Background = Brushes.Transparent, Children = { name, value } };
        Grid.SetColumn(value, 1);
        if (property.Description.Length > 0)
        {
            ToolTip.SetTip(row, property.Description);
        }

        return row;
    }

    private static string Label(DesignerProperty property) =>
        property.Choices.FirstOrDefault(choice => choice.Value == property.Value)?.Label ?? property.Value ?? string.Empty;
}
