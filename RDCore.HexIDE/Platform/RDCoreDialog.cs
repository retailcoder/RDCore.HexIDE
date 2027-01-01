using Avalonia.Controls;

namespace RDCore.HexIDE.Platform;

/// <summary>
/// A window the add-in opens itself. Every one of them is one of these: it has RDCore's icon, so that the user knows whose it is, whatever
/// HexIDE's own windows show.
/// </summary>
internal class RDCoreDialog : Window
{
    /// <summary>The name of the icon in the add-in's assembly.</summary>
    internal const string IconResource = "RDCore.HexIDE.logo.ico";

    private static WindowIcon? logo;

    /// <param name="title">What the window is of.</param>
    public RDCoreDialog(string title)
    {
        Title = title;
        Icon = logo ??= Logo();
    }

    private static WindowIcon Logo()
    {
        using var icon = typeof(RDCoreDialog).Assembly.GetManifestResourceStream(IconResource)!;
        return new WindowIcon(icon);
    }
}
