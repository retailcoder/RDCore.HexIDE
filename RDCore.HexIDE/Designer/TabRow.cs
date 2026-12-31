using Avalonia;
using Avalonia.Controls;

namespace RDCore.HexIDE.Designer;

/// <summary>
/// The tabs on one line, which they fill. Each has room for its name while the names all fit whole; otherwise they are equally wide, and each shows
/// its icon alone.
/// </summary>
/// <param name="names">What the tabs' headers read.</param>
internal sealed class TabRow(TabNames names) : Panel
{
    private double[] widths = [];

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize)
    {
        widths = new double[Children.Count];
        for (var i = 0; i < widths.Length; i++)
        {
            // Without a limit a header asks for its name whole.
            Children[i].Measure(Size.Infinity);
            widths[i] = Children[i].DesiredSize.Width;
        }

        var whole = widths.Sum();
        var room = double.IsFinite(availableSize.Width) ? availableSize.Width : whole;
        names.Fit = whole <= room;
        var height = 0d;
        for (var i = 0; i < widths.Length; i++)
        {
            widths[i] = names.Fit ? widths[i] + (room - whole) / widths.Length : room / widths.Length;
            Children[i].Measure(new Size(widths[i], availableSize.Height));
            height = Math.Max(height, Children[i].DesiredSize.Height);
        }

        return new Size(room, height);
    }

    /// <inheritdoc/>
    protected override Size ArrangeOverride(Size finalSize)
    {
        var at = 0d;
        for (var i = 0; i < widths.Length; i++)
        {
            Children[i].Arrange(new Rect(at, 0, widths[i], finalSize.Height));
            at += widths[i];
        }

        return finalSize;
    }
}

/// <summary>
/// Whether the names of a <see cref="TabRow"/> fit.
/// </summary>
internal sealed class TabNames
{
    /// <summary>
    /// Whether each tab has room for its name.
    /// </summary>
    public bool Fit { get; set; } = true;
}

/// <summary>
/// A tab's icon, then its name while <see cref="TabNames.Fit"/>. Without an icon the name stays, cut.
/// </summary>
internal sealed class TabHeader : Panel
{
    private const double Gap = 4;

    private readonly TabNames names;
    private readonly Control? icon;
    private readonly Control name;

    /// <param name="names">Whether the names fit.</param>
    /// <param name="icon">The icon; null for none.</param>
    /// <param name="name">The name.</param>
    public TabHeader(TabNames names, Control? icon, Control name)
    {
        this.names = names;
        this.icon = icon;
        this.name = name;
        Children.AddRange(icon is null ? [name] : [icon, name]);
    }

    private double NameAt => icon is null ? 0 : icon.DesiredSize.Width + Gap;

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize)
    {
        icon?.Measure(Size.Infinity);
        name.Measure(icon is null ? availableSize : Size.Infinity);
        var width = icon is null || names.Fit || double.IsInfinity(availableSize.Width) ? NameAt + name.DesiredSize.Width : icon.DesiredSize.Width;
        return new Size(width, Math.Max(icon?.DesiredSize.Height ?? 0, name.DesiredSize.Height));
    }

    /// <inheritdoc/>
    protected override Size ArrangeOverride(Size finalSize)
    {
        icon?.Arrange(new Rect(0, 0, icon.DesiredSize.Width, finalSize.Height));
        var shown = icon is null || names.Fit;
        name.Arrange(new Rect(NameAt, 0, shown ? Math.Max(0, finalSize.Width - NameAt) : 0, finalSize.Height));
        return finalSize;
    }
}
