using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using RDCore.HexIDE.Resources;

namespace RDCore.HexIDE.Designer;

/// <summary>
/// The small square of a color beside its value, and the color picker that opens from it.
/// </summary>
internal static class ColorSwatch
{
    // HexIDE has the control and not its styles: each of its views that shows one brings them, and so does this one.
    private static readonly Uri PickerStyles = new("avares://Avalonia.Controls.ColorPicker/Themes/Simple/Simple.xaml");

    // Between the color and its value.
    private static readonly Thickness Beside = new(0, 0, 4, 0);

    /// <summary>
    /// The color of a value that can't be changed.
    /// </summary>
    /// <param name="value">The value.</param>
    public static Control Shown(string value)
    {
        var square = Square(value);
        square.Margin = Beside;
        Name(square, Strings.DesignerColorOf(value));
        AutomationProperties.SetAccessibilityView(square, AccessibilityView.Content);
        AutomationProperties.SetControlTypeOverride(square, AutomationControlType.Image);
        return square;
    }

    /// <summary>
    /// The color of a value, as a button that opens the picker.
    /// </summary>
    /// <param name="property">The property's name.</param>
    /// <param name="value">The value as it is when the button is clicked.</param>
    /// <param name="began">The picker opens: the button stays where it is until <paramref name="done"/>.</param>
    /// <param name="done">The picker is closed, with a value to set or null.</param>
    public static Button Picker(string property, Func<string> value, Action began, Action<string?> done)
    {
        var button = new Button
        {
            Content = Square(value()),
            // The color alone shows, as big as the toolbox's icons; the row's whole height takes the click.
            Background = Brushes.Transparent,
            BorderThickness = new(0),
            Margin = Beside,
            MinHeight = ControlSize.Row,
            Padding = new(0),
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        Name(button, Strings.DesignerPickColor(property, value()));
        button.Click += (_, _) =>
        {
            began();
            Pick(button, value(), done);
        };
        return button;
    }

    /// <summary>
    /// Shows another value on a swatch that stays.
    /// </summary>
    /// <param name="swatch">What <see cref="Shown"/> or <see cref="Picker"/> made.</param>
    /// <param name="property">The property's name.</param>
    /// <param name="value">The value.</param>
    public static void Show(Control swatch, string property, string value)
    {
        Paint((Border)(swatch is Button button ? button.Content! : swatch), value);
        Name(swatch, swatch is Button ? Strings.DesignerPickColor(property, value) : Strings.DesignerColorOf(value));
    }

    private static void Name(Control swatch, string name)
    {
        AutomationProperties.SetName(swatch, name);
        ToolTip.SetTip(swatch, name);
    }

    private static void Pick(Button from, string value, Action<string?> done)
    {
        var view = new ColorView { Color = ColorText.Of(value) ?? Colors.White, IsAlphaEnabled = false, IsAlphaVisible = false };
        var ok = new Button { Content = Strings.Ok, MinWidth = 80, Margin = new(8), HorizontalAlignment = HorizontalAlignment.Right };
        var content = new StackPanel { Children = { view, ok } };
        content.Styles.Add(new StyleInclude((Uri?)null) { Source = PickerStyles });
        var flyout = new Flyout { Content = content, Placement = PlacementMode.BottomEdgeAlignedLeft };
        var closing = PickerClosing.Away;
        void Close(PickerClosing by)
        {
            closing = by;
            flyout.Hide();
        }

        ok.Click += (_, _) => Close(PickerClosing.Confirmed);
        // After the picker's own fields, which read what is typed in them at Enter.
        content.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (e.Key is Key.Enter or Key.Escape)
            {
                Close(e.Key is Key.Enter ? PickerClosing.Confirmed : PickerClosing.Cancelled);
                e.Handled = true;
            }
        }, RoutingStrategies.Bubble, handledEventsToo: true);
        flyout.Closed += (_, _) => done(ColorText.Chosen(value, view.Color, closing));
        flyout.ShowAt(from);
    }

    // A color the platform names and doesn't say is empty, with a line across: the editor doesn't guess it.
    private static Border Square(string value)
    {
        var square = new Border { Width = 16, Height = 16, BorderThickness = new(1), VerticalAlignment = VerticalAlignment.Center };
        square.Bind(Border.BorderBrushProperty, square.GetObservable(TextElement.ForegroundProperty));
        Paint(square, value);
        return square;
    }

    private static void Paint(Border square, string value)
    {
        if (ColorText.Of(value) is { } color)
        {
            square.Background = new SolidColorBrush(color);
            square.Child = null;
        }
        else if (square.Child is null)
        {
            square.Background = null;
            var line = new Line { StartPoint = new Point(0, 0), EndPoint = new Point(14, 14), StrokeThickness = 1 };
            line.Bind(Shape.StrokeProperty, line.GetObservable(TextElement.ForegroundProperty));
            square.Child = line;
        }
    }
}

/// <summary>
/// How a color picker was closed.
/// </summary>
internal enum PickerClosing
{
    /// <summary>By a click elsewhere.</summary>
    Away,

    /// <summary>By OK or Enter.</summary>
    Confirmed,

    /// <summary>By Escape.</summary>
    Cancelled,
}

/// <summary>
/// A color as a form's document writes it, <c>#RRGGBB</c>.
/// </summary>
internal static class ColorText
{
    /// <summary>
    /// The color a value is, or null for one the platform names, such as a system color.
    /// </summary>
    /// <param name="value">The value.</param>
    public static Color? Of(string value) =>
        value.Length == 7 && value[0] == '#' && uint.TryParse(value.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var rgb)
            ? Color.FromUInt32(0xFF000000 | rgb)
            : null;

    /// <summary>
    /// What a picker that is closed sets: null when it was given up, or is on the color it began with. For a named color it began on white, which it
    /// sets once the user confirms it.
    /// </summary>
    /// <param name="value">The value the picker opened with.</param>
    /// <param name="color">The color it is on.</param>
    /// <param name="closing">How it was closed.</param>
    public static string? Chosen(string value, Color color, PickerClosing closing)
    {
        var from = Of(value);
        var isSame = from is null ? closing is PickerClosing.Away && IsRgb(color, Colors.White) : IsRgb(color, from.Value);
        return closing is PickerClosing.Cancelled || isSame ? null : $"#{color.R:X2}{color.G:X2}{color.B:X2}";
    }

    private static bool IsRgb(Color color, Color other) => (color.R, color.G, color.B) == (other.R, other.G, other.B);
}
