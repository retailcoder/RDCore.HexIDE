namespace RDCore.HexIDE.Designer;

/// <summary>
/// The panels beside the form.
/// </summary>
internal enum DesignerPanel
{
    /// <summary>
    /// The toolbox, at the left.
    /// </summary>
    Toolbox,

    /// <summary>
    /// The control list, the properties and the events, at the right.
    /// </summary>
    Properties,
}

/// <summary>
/// The tabs of the Properties panel, in their order.
/// </summary>
internal enum PropertiesTab
{
    /// <summary>
    /// The properties in the groups the language server gives them.
    /// </summary>
    ByCategory,

    /// <summary>
    /// The properties by name.
    /// </summary>
    AToZ,

    /// <summary>
    /// The events.
    /// </summary>
    Events,
}

/// <summary>
/// What the designer's window is left as, for the next session.
/// </summary>
internal sealed record PanelSettings
{
    /// <summary>
    /// The toolbox's width, in pixels; null before it is changed.
    /// </summary>
    public double? Toolbox { get; init; }

    /// <summary>
    /// The Properties panel's width, in pixels; null before it is changed.
    /// </summary>
    public double? Properties { get; init; }

    /// <summary>
    /// The name of the tab shown, a <see cref="PropertiesTab"/>. Any other text is the first tab.
    /// </summary>
    public string? Tab { get; init; }

    /// <summary>
    /// Whether controls snap to the grid; null before it is changed.
    /// </summary>
    public bool? SnapToGrid { get; init; }

    /// <summary>
    /// Whether the grid shows; null before it is changed.
    /// </summary>
    public bool? ShowGrid { get; init; }

    /// <summary>
    /// The module of the form shown.
    /// </summary>
    public string? Form { get; init; }
}

/// <summary>
/// How wide the designer's panels are, which tab shows, what the grid does, and what is kept of them.
/// </summary>
/// <remarks>
/// The width a panel was given is kept while a narrow window shows it narrower, and comes back with the room.
/// </remarks>
/// <param name="kept">What the last session left.</param>
/// <param name="save">Keeps it for the next one.</param>
internal sealed class PanelLayout(PanelSettings kept, Action<PanelSettings> save)
{
    /// <summary>
    /// The toolbox's least width, which has room for its icons.
    /// </summary>
    public const double ToolboxLeast = 36;

    /// <summary>
    /// The width from which the toolbox shows names beside its icons.
    /// </summary>
    public const double ToolboxNamesFrom = 120;

    /// <summary>
    /// The toolbox's greatest width.
    /// </summary>
    public const double ToolboxMost = 200;

    /// <summary>
    /// The Properties panel's least width.
    /// </summary>
    public const double PropertiesLeast = 200;

    /// <summary>
    /// The Properties panel's greatest width.
    /// </summary>
    public const double PropertiesMost = 480;

    /// <summary>
    /// The width the panels leave the form for as long as they can be narrower.
    /// </summary>
    public const double FormKeeps = 240;

    private const double ToolboxAtFirst = 140;
    private const double PropertiesAtFirst = 260;

    private PanelSettings saved = kept;
    private PanelSettings resized = kept;
    private double toolbox = Math.Clamp(kept.Toolbox ?? ToolboxAtFirst, ToolboxLeast, ToolboxMost);
    private double properties = Math.Clamp(kept.Properties ?? PropertiesAtFirst, PropertiesLeast, PropertiesMost);

    /// <summary>
    /// The width there is for the panels and the form together.
    /// </summary>
    public double Room { get; set; } = double.PositiveInfinity;

    /// <summary>
    /// Whether the toolbox shows.
    /// </summary>
    public bool HasToolbox { get; set; } = true;

    /// <summary>
    /// The width of a panel in the room there is: the Properties panel gives up its width first, then the toolbox, each down to its least.
    /// </summary>
    /// <param name="panel">The panel.</param>
    public double WidthOf(DesignerPanel panel)
    {
        var tools = HasToolbox ? toolbox : 0;
        var over = Math.Max(0, tools + properties + FormKeeps - Room);
        var shown = Math.Max(PropertiesLeast, properties - over);
        return panel is DesignerPanel.Properties ? shown
            : HasToolbox ? Math.Max(ToolboxLeast, toolbox - (over - (properties - shown)))
            : 0;
    }

    /// <summary>
    /// Whether the toolbox has room for names beside its icons.
    /// </summary>
    public bool ShowsNames => WidthOf(DesignerPanel.Toolbox) >= ToolboxNamesFrom;

    /// <summary>
    /// Gives a panel a width, as close to it as its limits and the room allow.
    /// </summary>
    /// <param name="panel">The panel.</param>
    /// <param name="width">The width, in pixels.</param>
    public void Resize(DesignerPanel panel, double width)
    {
        if (panel is DesignerPanel.Toolbox)
        {
            toolbox = Math.Clamp(width, ToolboxLeast, ToolboxMost);
            toolbox = WidthOf(panel);
            resized = resized with { Toolbox = toolbox };
        }
        else
        {
            properties = Math.Clamp(width, PropertiesLeast, PropertiesMost);
            properties = WidthOf(panel);
            resized = resized with { Properties = properties };
        }
    }

    /// <summary>
    /// Keeps the widths that were given: a border was let go.
    /// </summary>
    public void Keep() => Save(saved with { Toolbox = resized.Toolbox, Properties = resized.Properties });

    /// <summary>
    /// The tab shown, which is kept.
    /// </summary>
    public PropertiesTab Tab
    {
        get => Enum.TryParse<PropertiesTab>(saved.Tab, out var tab) && Enum.IsDefined(tab) ? tab : PropertiesTab.ByCategory;
        set => Save(saved with { Tab = value.ToString() });
    }

    /// <summary>
    /// Whether controls snap to the grid, which is kept.
    /// </summary>
    public bool SnapToGrid
    {
        get => saved.SnapToGrid ?? true;
        set => Save(saved with { SnapToGrid = value });
    }

    /// <summary>
    /// Whether the grid shows, which is kept.
    /// </summary>
    public bool ShowGrid
    {
        get => saved.ShowGrid ?? true;
        set => Save(saved with { ShowGrid = value });
    }

    /// <summary>
    /// The module of the form shown last, which is kept; null when none was.
    /// </summary>
    public string? Form
    {
        get => saved.Form;
        set => Save(saved with { Form = value });
    }

    private void Save(PanelSettings now)
    {
        if (now != saved)
        {
            saved = now;
            save(now);
        }
    }
}
