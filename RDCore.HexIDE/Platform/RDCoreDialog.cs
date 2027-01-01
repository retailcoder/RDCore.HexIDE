using Avalonia.Controls;
using Avalonia.Layout;

namespace RDCore.HexIDE.Platform;

/// <summary>
/// A window the add-in opens itself. Every one of them is one of these: it has RDCore's icon, so that the user knows whose it is, whatever
/// HexIDE's own windows show. Its answers are buttons of one look: <see cref="Answer"/>.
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
        // HexIDE's look of a dialog's buttons: which one Enter presses shows.
        Classes.Add("ideDialog");
    }

    /// <summary>
    /// Gives a button of a dialog the size they all have: a short text has room round it, and a longer one makes the button wider.
    /// </summary>
    internal static Button Answer(Button button)
    {
        button.MinWidth = 80;
        button.MinHeight = ControlSize.Height;
        button.Padding = new(12, 3);
        button.HorizontalContentAlignment = HorizontalAlignment.Center;
        button.VerticalContentAlignment = VerticalAlignment.Center;
        return button;
    }

    /// <summary>
    /// The row of a dialog's answers, at its right.
    /// </summary>
    internal static StackPanel Answers(params Button[] buttons)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Margin = new(0, 4, 0, 0) };
        row.Children.AddRange(buttons.Select(Answer));
        return row;
    }

    private static WindowIcon Logo()
    {
        using var icon = typeof(RDCoreDialog).Assembly.GetManifestResourceStream(IconResource)!;
        return new WindowIcon(icon);
    }
}
