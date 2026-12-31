using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using RDCore.HexIDE.Resources;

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
        tabs = new TabControl
        {
            Padding = new(0),
            // One line, each tab as wide as the others: the theme's panel would wrap them.
            ItemsPanel = new FuncTemplate<Panel?>(() => new UniformGrid { Rows = 1 }),
            ItemsSource = new[]
            {
                Tab(Strings.DesignerByCategory, new ScrollViewer { Content = byCategory }),
                Tab(Strings.DesignerAToZ, new ScrollViewer { Content = byName }),
                Tab(Strings.DesignerEvents, events),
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

    private static TabItem Tab(string name, Control content)
    {
        var header = new TextBlock { Text = name, TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center };
        var tab = new TabItem { Header = header, Content = content, Padding = new(3, 4), MinWidth = 0 };
        // The header is a control: the tab's name is its text still.
        Avalonia.Automation.AutomationProperties.SetName(tab, name);
        ToolTip.SetTip(tab, name);
        return tab;
    }
}
