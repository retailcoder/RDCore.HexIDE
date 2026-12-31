using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using RDCore.HexIDE.Resources;

namespace RDCore.HexIDE.Designer;

/// <summary>
/// The toolbox, the form and the Properties panel beside each other, as wide as <see cref="PanelLayout"/> says, with a border to drag
/// between them.
/// </summary>
internal sealed class SidePanels : Panel
{
    private readonly PanelLayout layout;
    private readonly Control toolbox;
    private readonly Control form;
    private readonly Control properties;
    private readonly PanelBorder toolboxBorder;
    private readonly PanelBorder propertiesBorder;

    /// <param name="layout">The widths.</param>
    /// <param name="toolbox">The toolbox.</param>
    /// <param name="form">The form.</param>
    /// <param name="properties">The Properties panel.</param>
    public SidePanels(PanelLayout layout, Control toolbox, Control form, Control properties)
    {
        this.layout = layout;
        this.toolbox = toolbox;
        this.form = form;
        this.properties = properties;
        toolboxBorder = new PanelBorder(layout, DesignerPanel.Toolbox, Strings.DesignerToolboxBorder);
        propertiesBorder = new PanelBorder(layout, DesignerPanel.Properties, Strings.DesignerPropertiesBorder);
        toolboxBorder.Moved += InvalidateMeasure;
        propertiesBorder.Moved += InvalidateMeasure;
        // The Tab key goes from left to right.
        Children.AddRange([toolbox, toolboxBorder, form, propertiesBorder, properties]);
        foreach (var child in Children)
        {
            child.ClipToBounds = true;
        }
    }

    /// <summary>
    /// The widths are about to be used: they may differ from the last time.
    /// </summary>
    public event Action? Sizing;

    /// <summary>
    /// Shows the toolbox, or gives its room to the form.
    /// </summary>
    /// <param name="shows">Whether it shows.</param>
    public void ShowToolbox(bool shows)
    {
        layout.HasToolbox = toolbox.IsVisible = toolboxBorder.IsVisible = shows;
        InvalidateMeasure();
    }

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize)
    {
        var borders = (layout.HasToolbox ? 2 : 1) * PanelBorder.Thickness;
        layout.Room = availableSize.Width - borders;
        Sizing?.Invoke();
        var (left, right) = (layout.WidthOf(DesignerPanel.Toolbox), layout.WidthOf(DesignerPanel.Properties));
        var middle = Math.Max(0, layout.Room - left - right);
        var height = 0d;
        foreach (var (child, width) in new[]
        {
            (toolbox, left), (toolboxBorder, PanelBorder.Thickness), (form, middle), (propertiesBorder, PanelBorder.Thickness), (properties, right),
        })
        {
            child.Measure(new Size(width, availableSize.Height));
            height = Math.Max(height, child.DesiredSize.Height);
        }

        return new Size(
            double.IsFinite(availableSize.Width) ? availableSize.Width : left + PanelLayout.FormKeeps + right + borders,
            double.IsFinite(availableSize.Height) ? availableSize.Height : height);
    }

    /// <inheritdoc/>
    protected override Size ArrangeOverride(Size finalSize)
    {
        var (left, right) = (layout.WidthOf(DesignerPanel.Toolbox), layout.WidthOf(DesignerPanel.Properties));
        var first = layout.HasToolbox ? PanelBorder.Thickness : 0;
        var middle = Math.Max(0, finalSize.Width - left - first - PanelBorder.Thickness - right);
        var at = 0d;
        foreach (var (child, width) in new[]
        {
            (toolbox, left), (toolboxBorder, first), (form, middle), (propertiesBorder, PanelBorder.Thickness), (properties, right),
        })
        {
            child.Arrange(new Rect(at, 0, width, finalSize.Height));
            at += width;
        }

        return finalSize;
    }
}

/// <summary>
/// The border of a panel, which the mouse drags and the arrow keys move; Home and End give the panel its least and its greatest width.
/// </summary>
internal sealed class PanelBorder : Border
{
    /// <summary>
    /// Its width, in pixels.
    /// </summary>
    public const double Thickness = 5;

    private const double Step = 8;

    private readonly PanelLayout layout;
    private readonly DesignerPanel panel;
    private (double At, double Width)? dragged;

    /// <param name="layout">The widths.</param>
    /// <param name="panel">The panel it is the border of.</param>
    /// <param name="name">Its name, for a screen reader.</param>
    public PanelBorder(PanelLayout layout, DesignerPanel panel, string name)
    {
        this.layout = layout;
        this.panel = panel;
        // All of it can be dragged; the line in its middle is what shows.
        Background = Brushes.Transparent;
        Child = new Border { Width = 1, Background = Brushes.Gray, HorizontalAlignment = HorizontalAlignment.Center };
        Focusable = true;
        Cursor = PanelCursor.Value;
        AutomationProperties.SetName(this, name);
        AutomationProperties.SetControlTypeOverride(this, AutomationControlType.Thumb);
        GotFocus += (_, _) => Background = Brushes.DodgerBlue;
        LostFocus += (_, _) =>
        {
            Background = Brushes.Transparent;
            layout.Keep();
        };
    }

    // A cursor needs a window system, which a test has none of.
    private static readonly Lazy<Cursor?> PanelCursor = new(() => Application.Current is null ? null : new Cursor(StandardCursorType.SizeWestEast));

    /// <summary>
    /// The panel has another width.
    /// </summary>
    public event Action? Moved;

    /// <summary>
    /// The width a key gives a panel; null for a key that gives none.
    /// </summary>
    /// <param name="panel">The panel.</param>
    /// <param name="key">The key.</param>
    /// <param name="width">The width it has.</param>
    public static double? WidthAfter(DesignerPanel panel, Key key, double width)
    {
        // The toolbox is at the left of its border, the Properties panel at the right of its own.
        var wider = panel is DesignerPanel.Toolbox ? Step : -Step;
        return key switch
        {
            Key.Left => width - wider,
            Key.Right => width + wider,
            Key.Home => 0,
            Key.End => double.MaxValue,
            _ => null,
        };
    }

    /// <inheritdoc/>
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && Parent is Visual fixedPoint)
        {
            dragged = (e.GetPosition(fixedPoint).X, layout.WidthOf(panel));
            e.Pointer.Capture(this);
            e.Handled = true;
        }
    }

    /// <inheritdoc/>
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (dragged is var (at, width) && Parent is Visual fixedPoint)
        {
            var by = e.GetPosition(fixedPoint).X - at;
            Give(panel is DesignerPanel.Toolbox ? width + by : width - by);
            e.Handled = true;
        }
    }

    /// <inheritdoc/>
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        EndDrag();
    }

    /// <inheritdoc/>
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        EndDrag();
    }

    /// <inheritdoc/>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyModifiers is KeyModifiers.None && WidthAfter(panel, e.Key, layout.WidthOf(panel)) is { } width)
        {
            Give(width);
            e.Handled = true;
        }
    }

    /// <inheritdoc/>
    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        // A key held down moves it many times: the width is kept once.
        layout.Keep();
    }

    private void Give(double width)
    {
        layout.Resize(panel, width);
        Moved?.Invoke();
    }

    private void EndDrag()
    {
        if (dragged is not null)
        {
            dragged = null;
            layout.Keep();
        }
    }
}
