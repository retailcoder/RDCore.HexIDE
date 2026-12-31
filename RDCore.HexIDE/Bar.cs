using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using RDCore.HexIDE.Designer;

namespace RDCore.HexIDE;

/// <summary>
/// The buttons of the add-in's bars, the form designer's and the Test Explorer's: icons alone, one height, one look.
/// </summary>
internal static class Bar
{
    /// <summary>
    /// A square button of a bar with an icon alone. <paramref name="name"/> is its tooltip, shown while it is disabled too, and the name a screen
    /// reader says. A toggle that is on has a border in the accent colour around a tinted background, whatever HexIDE's theme paints a checked button.
    /// </summary>
    /// <param name="button">The button to fill.</param>
    /// <param name="shape">The path data of the icon.</param>
    /// <param name="name">What the button does, with its shortcut.</param>
    internal static T Button<T>(T button, string shape, string name) where T : ContentControl
    {
        var icon = Icon(ToolIcon.Read(shape, StreamGeometry.Parse));
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        button.Margin = new(2, 1);
        button.Width = button.MinHeight = ControlSize.Height;
        // A list beside it that the system's text size makes taller has it as tall.
        button.VerticalAlignment = VerticalAlignment.Stretch;
        button.Padding = new(0);
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.VerticalContentAlignment = VerticalAlignment.Stretch;
        button.Content = icon;
        if (button is ToggleButton)
        {
            button.Styles.Add(Checked(button));
        }

        AutomationProperties.SetName(button, name);
        ToolTip.SetTip(button, name);
        ToolTip.SetShowOnDisabled(button, true);
        return button;
    }

    /// <summary>
    /// Buttons of a bar that touch, as one group, with one line between two. A toggle that is on is drawn over its neighbour.
    /// </summary>
    /// <param name="buttons">The buttons, from left to right.</param>
    internal static StackPanel Group(params Button[] buttons)
    {
        foreach (var button in buttons)
        {
            button.Margin = default;
            // A theme may show no edge at all, and two such buttons that touch would look like one.
            button.Styles.Add(new Style(one => one.Is<Button>().Template().OfType<ContentPresenter>())
            {
                Setters =
                {
                    new Setter(ContentPresenter.BorderBrushProperty, button.GetResourceObservable("ThemeBorderMidBrush").ToBinding()),
                    new Setter(ContentPresenter.BorderThicknessProperty, new Thickness(1)),
                },
            });
            if (button is ToggleButton toggle)
            {
                toggle.IsCheckedChanged += (_, _) => toggle.ZIndex = toggle.IsChecked is true ? 1 : 0;
            }
        }

        // The two borders that meet are drawn one over the other.
        var group = new StackPanel { Orientation = Orientation.Horizontal, Spacing = -1, Margin = new(2, 1) };
        group.Children.AddRange(buttons);
        return group;
    }

    // A toggle that is on. The style is the button's own and sets the part HexIDE's theme paints, so neither the theme's look of a checked button
    // nor the pointer over it shows instead.
    private static Style Checked(ContentControl button) => new(on => on.OfType<ToggleButton>().Class(":checked").Template().OfType<ContentPresenter>())
    {
        Setters =
        {
            new Setter(ContentPresenter.BackgroundProperty, Accent.Tint),
            new Setter(ContentPresenter.BorderBrushProperty, Accent.Line),
            new Setter(ContentPresenter.BorderThicknessProperty, new Thickness(1)),
            new Setter(ContentPresenter.ForegroundProperty, button.GetResourceObservable("ThemeForegroundBrush").ToBinding()),
        },
    };

    // An icon takes the text's color, in a box of the icons' own size: it is not stretched, so a line stays thin. A screen reader passes over it.
    internal static Avalonia.Controls.Shapes.Path Icon(Geometry? shape)
    {
        var icon = new Avalonia.Controls.Shapes.Path { Data = shape, Width = ToolIcon.Size, Height = ToolIcon.Size, VerticalAlignment = VerticalAlignment.Center };
        icon.Bind(Shape.FillProperty, icon.GetObservable(TextElement.ForegroundProperty));
        AutomationProperties.SetAccessibilityView(icon, AccessibilityView.Raw);
        return icon;
    }
}
