using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Styling;
using RDCore.HexIDE.Designer;

namespace RDCore.HexIDE;

/// <summary>
/// The highlight of a row of a list: faint under the pointer, stronger where the row is chosen, so that the first never reads as the second.
/// It is the theme's text color, mostly transparent, which shows on a light theme, a dark one and a high contrast one; it changes a row's
/// background alone.
/// </summary>
internal static class RowHighlight
{
    private const string Row = "row";
    private const string Edge = "edge";

    // The outline of a row under the pointer is fainter than the chosen one's.
    private const double HoverEdge = 0.5;

    /// <summary>The strength under the pointer.</summary>
    public const double Hover = 0.08;

    /// <summary>The strength of the row chosen.</summary>
    public const double Chosen = 0.18;

    /// <summary>The strength of the row chosen, under the pointer.</summary>
    public const double ChosenHover = 0.22;

    /// <summary>
    /// A row of the add-in's own: it is chosen while the keyboard is in it.
    /// </summary>
    /// <param name="row">The row, whose background is this style's to set.</param>
    public static void OfRow(Panel row)
    {
        // Its class is the row's alone: a panel inside it is one too, and would be highlighted on top of it.
        row.Classes.Add(Row);
        row.Styles.Add(new Style(on => on.Is<Panel>().Class(Row)) { Setters = { new Setter(Panel.BackgroundProperty, Brushes.Transparent) } });
        Add(row, on => on.Is<Panel>().Class(Row).Class(":pointerover"), Panel.BackgroundProperty, Hover);
        Add(row, on => on.Is<Panel>().Class(Row).Class(":focus-within"), Panel.BackgroundProperty, Chosen);
        Add(row, on => on.Is<Panel>().Class(Row).Class(":focus-within").Class(":pointerover"), Panel.BackgroundProperty, ChosenHover);

        // A panel has no edge of its own to draw an outline on: a border over it, which the pointer passes through.
        var edge = new Border { BorderThickness = new(1), IsHitTestVisible = false };
        edge.Classes.Add(Edge);
        Grid.SetColumnSpan(edge, int.MaxValue);
        row.Children.Add(edge);
        Outline(row, on => on.Is<Panel>().Class(Row).Class(":pointerover").Child().OfType<Border>().Class(Edge), Border.BorderBrushProperty, HoverEdge, Edged);
        Outline(row, on => on.Is<Panel>().Class(Row).Class(":focus-within").Child().OfType<Border>().Class(Edge), Border.BorderBrushProperty, 1, Edged);
    }

    /// <summary>
    /// A row of a list box.
    /// </summary>
    /// <param name="row">The row.</param>
    public static void OfItem(ListBoxItem row)
    {
        Add(row, on => on.Is<ListBoxItem>().Class(":pointerover").Template().OfType<ContentPresenter>(), ContentPresenter.BackgroundProperty, Hover);
        Add(row, on => on.Is<ListBoxItem>().Class(":selected").Template().OfType<ContentPresenter>(), ContentPresenter.BackgroundProperty, Chosen);
        Add(row, on => on.Is<ListBoxItem>().Class(":selected").Class(":pointerover").Template().OfType<ContentPresenter>(), ContentPresenter.BackgroundProperty, ChosenHover);
        Outline(row, on => on.Is<ListBoxItem>().Class(":pointerover").Template().OfType<ContentPresenter>(), ContentPresenter.BoxShadowProperty, HoverEdge, Inside);
        Outline(row, on => on.Is<ListBoxItem>().Class(":selected").Template().OfType<ContentPresenter>(), ContentPresenter.BoxShadowProperty, 1, Inside);
    }

    /// <summary>
    /// A tool of the toolbox: it is chosen while it is checked.
    /// </summary>
    /// <param name="tool">The tool's button.</param>
    public static void OfTool(ToggleButton tool)
    {
        // No face of the theme's at rest: a highlight, which lets what is behind show, would be darker than it on a dark theme.
        tool.Styles.Add(new Style(on => on.Is<ToggleButton>().Template().OfType<ContentPresenter>())
        {
            Setters = { new Setter(ContentPresenter.BackgroundProperty, Brushes.Transparent) },
        });
        Add(tool, on => on.Is<ToggleButton>().Class(":pointerover").Template().OfType<ContentPresenter>(), ContentPresenter.BackgroundProperty, Hover);
        Add(tool, on => on.Is<ToggleButton>().Class(":checked").Template().OfType<ContentPresenter>(), ContentPresenter.BackgroundProperty, Chosen);
        Add(tool, on => on.Is<ToggleButton>().Class(":checked").Class(":pointerover").Template().OfType<ContentPresenter>(), ContentPresenter.BackgroundProperty, ChosenHover);
        Outline(tool, on => on.Is<ToggleButton>().Class(":pointerover").Template().OfType<ContentPresenter>(), ContentPresenter.BoxShadowProperty, HoverEdge, Inside);
        Outline(tool, on => on.Is<ToggleButton>().Class(":checked").Template().OfType<ContentPresenter>(), ContentPresenter.BoxShadowProperty, 1, Inside);
    }

    /// <summary>
    /// A group's heading, which is never chosen: it has the highlight of the pointer alone.
    /// </summary>
    /// <param name="group">The group.</param>
    public static void OfHeading(FoldingGroup group) => Add(group,
        // The theme's heading paints no background of its own: the grid in it is what shows one.
        on => on.Is<Expander>().Template().OfType<ToggleButton>().Class(":pointerover").Template().OfType<Grid>(), Panel.BackgroundProperty, Hover);

    /// <summary>
    /// The rows of a tree, each one the whole width of the tree's line.
    /// </summary>
    /// <param name="tree">The tree.</param>
    public static void OfTree(TreeView tree)
    {
        Add(tree, on => on.OfType<TreeViewItem>().Template().OfType<Border>().Name("SelectionBorder").Class(":pointerover"), Border.BackgroundProperty, Hover);
        Add(tree, on => on.OfType<TreeViewItem>().Class(":selected").Template().OfType<Border>().Name("SelectionBorder"), Border.BackgroundProperty, Chosen);
        Add(tree, on => on.OfType<TreeViewItem>().Class(":selected").Template().OfType<Border>().Name("SelectionBorder").Class(":pointerover"), Border.BackgroundProperty, ChosenHover);
        Outline(tree, on => on.OfType<TreeViewItem>().Template().OfType<Border>().Name("SelectionBorder").Class(":pointerover"), Border.BoxShadowProperty, HoverEdge, Inside);
        Outline(tree, on => on.OfType<TreeViewItem>().Class(":selected").Template().OfType<Border>().Name("SelectionBorder"), Border.BoxShadowProperty, 1, Inside);
        // The theme paints the name of a chosen row too, which would be one highlight on another.
        tree.Styles.Add(new Style(on => on.OfType<TreeViewItem>().Template().OfType<ContentPresenter>().Name("PART_HeaderPresenter"))
        {
            Setters = { new Setter(ContentPresenter.BackgroundProperty, Brushes.Transparent) },
        });
    }

    /// <summary>
    /// The brush of a highlight of one strength, from the theme's text brush.
    /// </summary>
    /// <param name="text">The theme's text brush.</param>
    /// <param name="strength">The strength, from 0 to 1.</param>
    internal static object? Of(object? text, double strength) => text is ISolidColorBrush brush ? new ImmutableSolidColorBrush(brush.Color, strength) : text;

    /// <summary>
    /// The colour of a row's outline, on a high contrast theme alone, where a tint is too faint to see. An add-in isn't told that the theme is
    /// one: it is where the theme's highlight of a control is pure black or white, and the outline is then the other of the two.
    /// </summary>
    /// <param name="highlight">The theme's brush for a highlighted control.</param>
    /// <param name="strength">The strength of the outline, from 0 to 1.</param>
    internal static Color? OutlineOf(object? highlight, double strength) => highlight is ISolidColorBrush { Color: var colour }
        && (colour == Colors.Black || colour == Colors.White)
            ? Color.FromArgb((byte)(255 * strength), (byte)(255 - colour.R), (byte)(255 - colour.G), (byte)(255 - colour.B))
            : null;

    private static object Edged(Color? colour) => colour is { } edge ? new ImmutableSolidColorBrush(edge) : Brushes.Transparent;

    private static object Inside(Color? colour) =>
        colour is { } edge ? new BoxShadows(new BoxShadow { IsInset = true, Spread = 1, Color = edge }) : default(BoxShadows);

    private static void Outline(Control control, Func<Selector?, Selector> selector, AvaloniaProperty property, double strength, Func<Color?, object> paint) =>
        control.Styles.Add(new Style(selector)
        {
            Setters =
            {
                new Setter(property, control.GetResourceObservable("ThemeControlHighlightMidBrush", highlight => paint(OutlineOf(highlight, strength))).ToBinding()),
            },
        });

    private static void Add(Control control, Func<Selector?, Selector> selector, AvaloniaProperty property, double strength) =>
        control.Styles.Add(new Style(selector)
        {
            Setters = { new Setter(property, control.GetResourceObservable("ThemeForegroundBrush", text => Of(text, strength)).ToBinding()) },
        });
}
