using Avalonia.Controls;

namespace RDCore.HexIDE.Platform;

/// <summary>
/// A window the add-in opens itself. Every one of them is one of these: it has RDCore's icon and says RDCore in its title, so that the user
/// knows whose it is, whatever HexIDE's own windows show.
/// </summary>
internal class RDCoreDialog : Window
{
    private const string Brand = "RDCore";

    /// <summary>The name of the icon in the add-in's assembly.</summary>
    internal const string IconResource = "RDCore.HexIDE.logo.ico";

    private static WindowIcon? logo;

    /// <param name="title">What the window is of.</param>
    public RDCoreDialog(string title)
    {
        Title = TitleOf(title);
        Icon = logo ??= Logo();
    }

    /// <summary>
    /// The title of a window of the add-in: <paramref name="title"/>, with RDCore after it where it doesn't say RDCore already.
    /// </summary>
    internal static string TitleOf(string title) =>
        $" {title} ".Contains($" {Brand} ", StringComparison.Ordinal) ? title : $"{title} - {Brand}";

    private static WindowIcon Logo()
    {
        using var icon = typeof(RDCoreDialog).Assembly.GetManifestResourceStream(IconResource)!;
        return new WindowIcon(icon);
    }
}
