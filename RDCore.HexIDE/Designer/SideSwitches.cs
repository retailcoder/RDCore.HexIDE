using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using RDCore.HexIDE.Resources;
using RDCore.SDK.Platform.Protocol;
using Path = Avalonia.Controls.Shapes.Path;

namespace RDCore.HexIDE.Designer;

/// <summary>
/// The sides a control holds on to, as its <c>Anchor</c> has them: a switch for each side the language server names
/// (<see cref="DesignerEditor.Sides"/>).
/// </summary>
internal sealed class SideSwitches : WrapPanel
{
    // What the language server calls no side.
    private const string None = "None";

    // A bar on the side, and the line that ties the control to it, by the side's value.
    private static readonly Dictionary<string, string> Icons = new()
    {
        ["Left"] = "M1 2H3V14H1ZM3 7.25H6V8.75H3ZM6 5H12V11H6Z",
        ["Top"] = "M2 1H14V3H2ZM7.25 3H8.75V6H7.25ZM5 6H11V12H5Z",
        ["Right"] = "M13 2H15V14H13ZM10 7.25H13V8.75H10ZM4 5H10V11H4Z",
        ["Bottom"] = "M2 13H14V15H2ZM7.25 10H8.75V13H7.25ZM5 4H11V10H5Z",
    };

    private bool filling;

    /// <param name="property">The property, whose choices are the sides.</param>
    /// <param name="set">Takes the whole value once the user changes a side.</param>
    public SideSwitches(DesignerProperty property, Action<string> set)
    {
        VerticalAlignment = VerticalAlignment.Center;
        var sides = property.Choices.Select(choice => choice.Value).ToList();
        Switches = [.. sides.Select(Switch)];
        Children.AddRange(Switches);
        foreach (var side in Switches)
        {
            side.IsCheckedChanged += (_, _) =>
            {
                Fade(side);
                if (filling)
                {
                    return;
                }

                // Where the controls selected differ, the side turned on is the only one: the others are off from now on.
                Fill(() =>
                {
                    foreach (var other in Switches.Where(other => other.IsChecked is null))
                    {
                        other.IsChecked = false;
                    }
                });
                var on = string.Join(", ", sides.Where((_, index) => Switches[index].IsChecked is true));
                set(on.Length > 0 ? on : None);
            };
        }
    }

    /// <summary>
    /// The switches, in the order of the property's choices.
    /// </summary>
    public IReadOnlyList<ToggleButton> Switches { get; }

    /// <summary>
    /// Shows the property's value as it is now: neither on nor off where the controls selected differ.
    /// </summary>
    /// <param name="property">The property.</param>
    public void Show(DesignerProperty property) => Fill(() =>
    {
        var on = property.Value?.Split(',', StringSplitOptions.TrimEntries);
        foreach (var (side, choice) in Switches.Zip(property.Choices))
        {
            side.IsChecked = on?.Contains(choice.Value);
            Fade(side);
            var name = Strings.DesignerSideOf(property.Name, choice.Label);
            AutomationProperties.SetName(side, name);
            ToolTip.SetTip(side, name);
        }
    });

    private void Fill(Action fill)
    {
        filling = true;
        fill();
        filling = false;
    }

    // A switch that is neither on nor off is fainter than one that is off.
    private static void Fade(ToggleButton side) => side.Opacity = side.IsChecked is null ? 0.5 : 1;

    private static ToggleButton Switch(string side)
    {
        var button = new SideSwitch
        {
            Width = ControlSize.Row,
            MinHeight = ControlSize.Row,
            Padding = new(0),
            Margin = new(0, 0, 1, 0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        RowHighlight.OfTool(button);
        // A side without an icon here shows its first letter.
        if (Icons.TryGetValue(side, out var data) && ToolIcon.Read(data, StreamGeometry.Parse) is { } shape)
        {
            var icon = new Path { Data = shape, Width = ToolIcon.Size, Height = ToolIcon.Size };
            icon.Bind(Shape.FillProperty, icon.GetObservable(TextElement.ForegroundProperty));
            AutomationProperties.SetAccessibilityView(icon, AccessibilityView.Raw);
            button.Content = icon;
        }
        else
        {
            button.Content = side[..Math.Min(1, side.Length)];
        }

        return button;
    }

    // One that is neither on nor off goes on, where Avalonia's toggle button goes off.
    private sealed class SideSwitch : ToggleButton
    {
        protected override Type StyleKeyOverride => typeof(ToggleButton);

        protected override void Toggle() => SetCurrentValue(IsCheckedProperty, IsChecked is not true);
    }
}
