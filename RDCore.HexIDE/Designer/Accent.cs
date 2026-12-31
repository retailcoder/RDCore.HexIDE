using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace RDCore.HexIDE.Designer;

/// <summary>
/// The accent of what is chosen in the designer, the same in HexIDE's light and dark themes: an add-in is told no accent colour.
/// </summary>
internal static class Accent
{
    private static readonly Color Colour = Color.Parse("#1A8CD8");

    /// <summary>
    /// For a border or a line.
    /// </summary>
    public static readonly IBrush Line = new ImmutableSolidColorBrush(Colour);

    /// <summary>
    /// For a background that the text and the icons stay readable on.
    /// </summary>
    public static readonly IBrush Tint = new ImmutableSolidColorBrush(Colour, 0.25);
}
