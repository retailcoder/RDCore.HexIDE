namespace RDCore.HexIDE.Designer;

/// <summary>
/// The icon of a class of the toolbox, as the language server gives it: SVG path data in a box of 16 by 16, filled by the nonzero rule.
/// </summary>
internal static class ToolIcon
{
    /// <summary>
    /// The width and the height of the box, in pixels.
    /// </summary>
    public const double Size = 16;

    /// <summary>
    /// The shape of <paramref name="data"/>, or <see langword="null"/> for no icon: none was sent, or it does not parse.
    /// </summary>
    /// <param name="data">The path data.</param>
    /// <param name="parse">Avalonia's parser of path data.</param>
    public static T? Read<T>(string data, Func<string, T> parse) where T : class
    {
        if (string.IsNullOrWhiteSpace(data))
        {
            return null;
        }

        try
        {
            // F1 is Avalonia's word for the nonzero rule: without it, it fills by the even-odd one.
            return parse("F1 " + data);
        }
        catch (Exception)
        {
            // whatever a parser throws on text it can't read: the toolbox shows the class without an icon.
            return null;
        }
    }
}
