namespace RDCore.HexIDE.Designer;

/// <summary>
/// The heights of the designer window's lists, fields and buttons.
/// </summary>
internal static class ControlSize
{
    /// <summary>The bar, the toolbox and the list of controls. A minimum: a larger text size of the system may need more.</summary>
    public const double Height = 26;

    /// <summary>What is in a row of the properties or the events, and the row itself. A minimum too.</summary>
    public const double Row = 22;

    /// <summary>Between two rows, so that their borders don't touch.</summary>
    public const double RowGap = 2;
}
