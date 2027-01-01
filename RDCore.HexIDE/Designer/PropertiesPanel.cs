using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using RDCore.HexIDE.Resources;
using Path = Avalonia.Controls.Shapes.Path;

namespace RDCore.HexIDE.Designer;

/// <summary>
/// The Properties panel: the control list, over the properties by category, the same from A to Z, and the events. Only the tab shown is kept
/// up to date.
/// </summary>
internal sealed class PropertiesPanel : DockPanel
{
    private readonly FormDesignerViewModel designer;
    private readonly PanelLayout layout;
    private readonly TabControl tabs;
    private readonly PropertyList byCategory;
    private readonly PropertyList byName;
    private readonly EventList events;

    /// <param name="designer">The designer.</param>
    /// <param name="folds">The folded groups.</param>
    /// <param name="layout">What keeps the tab.</param>
    /// <param name="controls">The control list.</param>
    public PropertiesPanel(FormDesignerViewModel designer, FoldedGroups folds, PanelLayout layout, Control controls)
    {
        this.designer = designer;
        this.layout = layout;
        byCategory = new PropertyList(designer, folds);
        byName = new PropertyList(designer, folds: null);
        events = new EventList(designer);
        var names = new TabNames();
        tabs = new TabControl
        {
            Padding = new(0),
            // The theme's panel would wrap the tabs.
            ItemsPanel = new FuncTemplate<Panel?>(() => new TabRow(names)),
            ItemsSource = new[]
            {
                Tab(names, ByCategoryIcon, Strings.DesignerByCategory, new ScrollViewer { Content = byCategory }),
                Tab(names, AToZIcon, Strings.DesignerAToZ, new ScrollViewer { Content = byName }),
                Tab(names, EventsIcon(), Strings.DesignerEvents, events),
            },
            SelectedIndex = (int)layout.Tab,
        };
        tabs.SelectionChanged += (_, e) =>
        {
            // A list inside a tab raises it too.
            if (ReferenceEquals(e.Source, tabs) && tabs.SelectedIndex >= 0)
            {
                layout.Tab = (PropertiesTab)tabs.SelectedIndex;
                Update();
            }
        };
        tabs.AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        SetDock(controls, Dock.Top);
        Children.AddRange([controls, tabs]);
    }

    /// <summary>
    /// The tab a key goes to from another; null for a key that goes to none. The arrows go round.
    /// </summary>
    /// <param name="key">The key.</param>
    /// <param name="from">The tab it is pressed on.</param>
    public static PropertiesTab? TabAfter(Key key, PropertiesTab from)
    {
        var count = Enum.GetValues<PropertiesTab>().Length;
        return key switch
        {
            Key.Left => (PropertiesTab)(((int)from + count - 1) % count),
            Key.Right => (PropertiesTab)(((int)from + 1) % count),
            Key.Home => PropertiesTab.ByCategory,
            Key.End => PropertiesTab.Events,
            _ => null,
        };
    }

    /// <summary>
    /// Whether the user is typing a property's text, or has its list or picker open.
    /// </summary>
    public bool IsTyping => byCategory.IsTyping || byName.IsTyping;

    /// <summary>
    /// Shows the designer's selection as it is now.
    /// </summary>
    public void Update()
    {
        designer.FollowsCode = layout.Tab is PropertiesTab.Events;
        switch (layout.Tab)
        {
            case PropertiesTab.ByCategory:
                byCategory.Update();
                break;
            case PropertiesTab.AToZ:
                byName.Update();
                break;
            default:
                events.Update();
                break;
        }
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.Source is TabItem && e.KeyModifiers is KeyModifiers.None && TabAfter(e.Key, layout.Tab) is { } next)
        {
            e.Handled = true;
            tabs.SelectedIndex = (int)next;
            (tabs.SelectedItem as TabItem)?.Focus(NavigationMethod.Directional);
        }
    }

    private static Geometry? ByCategoryIcon => Shape("M1.5 2H10V3.5H1.5ZM5 5H14.5V6.5H5ZM1.5 9H10V10.5H1.5ZM5 12H14.5V13.5H5Z");

    // A over Z, and an arrow down.
    private static Geometry? AToZIcon => Shape("M3.3 1H4.7L7 7H5.5L5 5.6H3L2.5 7H1ZM4 2.7L3.4 4.4H4.6ZM1.5 9H6.5V10.2L3.4 13.7H6.5V15H1.5V13.8L4.6 10.3H1.5Z"
        + "M10.85 2H12.15V11.6L13.9 9.9L14.8 10.8L11.5 14.1L8.2 10.8L9.1 9.9L10.85 11.6Z");

    // HexIDE's own lightning bolt. In a HexIDE that has none, the tab shows its name.
    private static Geometry? EventsIcon() =>
        Application.Current?.TryGetResource("Geo.Event", null, out var bolt) is true ? bolt as Geometry : null;

    private static Geometry? Shape(string data) => ToolIcon.Read(data, StreamGeometry.Parse);

    internal static TabItem Tab(TabNames names, Geometry? shape, string name, Control content)
    {
        Path? icon = null;
        if (shape is not null)
        {
            icon = new Path { Data = shape, Width = ToolIcon.Size, Height = ToolIcon.Size, VerticalAlignment = VerticalAlignment.Center };
            icon.Bind(Avalonia.Controls.Shapes.Shape.FillProperty, icon.GetObservable(TextElement.ForegroundProperty));
            AutomationProperties.SetAccessibilityView(icon, AccessibilityView.Raw);
        }

        var text = new TextBlock { Text = name, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        var header = new TabHeader(names, icon, text);
        var tab = new TabItem { Header = header, Content = content, Padding = new(3, 4), MinWidth = 0, FontSize = 12, HorizontalContentAlignment = HorizontalAlignment.Center };
        // The header is a control: the tab's name is its text still.
        AutomationProperties.SetName(tab, name);
        ToolTip.SetTip(tab, name);
        // A theme greys a tab's text: it has HexIDE's own.
        tab.Bind(TemplatedControl.ForegroundProperty, tab.GetResourceObservable("ThemeForegroundBrush"));
        Underline(tab);
        return tab;
    }

    // The chosen tab is semibold with a line under it, on no background; the others are a little faded. The template is the add-in's own: a theme's
    // filled tab reads as a disabled one.
    private static void Underline(TabItem tab)
    {
        var line = new Border { Background = Brushes.Transparent, BorderThickness = new(0, 0, 0, 2) };
        tab.Template = new FuncControlTemplate<TabItem>((of, _) =>
        {
            var header = new ContentPresenter { HorizontalContentAlignment = HorizontalAlignment.Center };
            header.Bind(ContentPresenter.ContentProperty, of.GetObservable(HeaderedContentControl.HeaderProperty));
            header.Bind(ContentPresenter.PaddingProperty, of.GetObservable(TemplatedControl.PaddingProperty));
            line.Child = header;
            return line;
        });
        void Mark()
        {
            tab.FontWeight = tab.IsSelected ? FontWeight.SemiBold : FontWeight.Normal;
            line.BorderBrush = tab.IsSelected ? Accent.Line : Brushes.Transparent;
            line.Opacity = tab.IsSelected ? 1 : 0.75;
        }

        tab.PropertyChanged += (_, e) =>
        {
            if (e.Property == TabItem.IsSelectedProperty)
            {
                Mark();
            }
        };
        Mark();
    }
}
