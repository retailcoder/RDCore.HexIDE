using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Styling;
using Avalonia.VisualTree;
using RDCore.HexIDE.Resources;
using RDCore.SDK.Platform.Protocol;

namespace RDCore.HexIDE.Designer;

/// <summary>
/// A property's text with the list of its choices under it, which <see cref="ChoiceList"/> keeps.
/// </summary>
internal sealed class ChoiceBox : Grid
{
    private ChoiceList list;
    private readonly Action began;
    private readonly Action<string?> done;
    private readonly Popup popup;
    private readonly ListBox listed = new() { MaxHeight = 240, Focusable = false };
    private bool inUse;

    /// <param name="property">The property.</param>
    /// <param name="began">The user opened the list or typed: the box stays as it is until <paramref name="done"/>.</param>
    /// <param name="done">The user is done, with a value to set or null.</param>
    public ChoiceBox(DesignerProperty property, Action began, Action<string?> done)
    {
        (this.began, this.done) = (began, done);
        list = new(property.Choices, property.Value);
        Field = new TextBox { MinHeight = ControlSize.Row, Padding = new(3, 0, 18, 0), VerticalContentAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(Field, property.Name);
        AutomationProperties.SetName(listed, Strings.DesignerValuesOf(property.Name));
        // The keyboard stays in the text while the mouse is in the list.
        listed.Styles.Add(new Style(any => any.OfType<ListBoxItem>()) { Setters = { new Setter(FocusableProperty, false), new Setter(ListBoxItem.PaddingProperty, new Thickness(6, 2)) } });
        popup = new Popup { PlacementTarget = this, Placement = PlacementMode.BottomEdgeAlignedLeft, IsLightDismissEnabled = true, Child = listed };
        var arrow = new Button
        {
            Content = "▾",
            Width = 16,
            MinHeight = ControlSize.Row,
            Padding = new(0),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Focusable = false,
        };
        AutomationProperties.SetName(arrow, Strings.DesignerValuesOf(property.Name));
        ToolTip.SetTip(arrow, Strings.DesignerValuesOf(property.Name));
        Children.AddRange([Field, arrow, popup]);
        Refresh(property);

        arrow.Click += (_, _) => Open();
        Field.AddHandler(PointerReleasedEvent, (_, _) => Open(), RoutingStrategies.Bubble, handledEventsToo: true);
        Field.AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        Field.TextChanged += (_, _) =>
        {
            if ((Field.Text ?? string.Empty) != list.Text)
            {
                list.Type(Field.Text ?? string.Empty);
                Show(null);
            }
        };
        Field.LostFocus += (_, _) => Show(list.Leave());
        popup.Closed += (_, _) =>
        {
            if (list.IsOpen)
            {
                Show(list.Close());
            }
        };
        listed.AddHandler(PointerReleasedEvent, (_, e) =>
        {
            if ((e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true) is { } item)
            {
                Show(list.Take(listed.IndexFromContainer(item)));
            }
        }, RoutingStrategies.Bubble, handledEventsToo: true);
    }

    /// <summary>
    /// The text, which takes the keyboard.
    /// </summary>
    public TextBox Field { get; }

    /// <summary>
    /// Shows the property's value and choices as they are now; not while the user is at it.
    /// </summary>
    /// <param name="property">The property.</param>
    public void Refresh(DesignerProperty property)
    {
        list = new(property.Choices, property.Value);
        if (Field.Text != list.Text)
        {
            Field.Text = list.Text;
        }

        ToolTip.SetTip(Field, list.Text.Length > 0 ? list.Text : null);
    }

    private void Open()
    {
        if (!list.IsOpen)
        {
            Field.Focus();
            list.Open();
            Show(null);
            // What is typed next takes the place of the value, so that it alone filters.
            Field.SelectAll();
        }
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down when !list.IsOpen:
                Open();
                break;
            case Key.Down or Key.Up when list.IsOpen:
                list.Move(e.Key is Key.Down ? 1 : -1);
                Show(null);
                break;
            case Key.PageDown or Key.PageUp when list.IsOpen:
                list.MovePage(e.Key is Key.PageDown);
                Show(null);
                break;
            case Key.Enter when inUse:
                Show(list.Take());
                break;
            case Key.Escape when inUse:
                list.Cancel();
                Show(null);
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    // Shows the list as it is now, and says whether the user is still at it.
    private void Show(string? set)
    {
        if (Field.Text != list.Text)
        {
            Field.Text = list.Text;
        }

        if (list.IsOpen)
        {
            listed.ItemsSource = list.Listed.Select(choice => choice.Label).ToList();
            listed.SelectedIndex = list.Active;
            listed.MinWidth = Bounds.Width;
        }

        popup.IsOpen = list.IsOpen;
        if (list.IsOpen && list.Active >= 0)
        {
            listed.ScrollIntoView(list.Active);
        }

        var before = inUse;
        inUse = list.IsOpen || list.IsTyped;
        if (inUse)
        {
            began();
        }
        else if (before)
        {
            done(set);
        }
    }
}
