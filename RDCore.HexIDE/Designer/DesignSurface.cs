using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using RDCore.HexIDE.Platform;
using RDCore.SDK.Platform.Protocol;

namespace RDCore.HexIDE.Designer;

/// <summary>
/// The form's picture, with a frame around each selected control and outlines of what the mouse or the arrow keys are moving
/// (<see cref="DesignPointer"/>).
/// </summary>
/// <remarks>
/// Ctrl or Shift with a click adds a control to the selection or takes it out; Alt drags off the grid. The arrow keys move by the grid, with
/// Shift they resize, and with Ctrl they go by one pixel.
/// </remarks>
internal sealed class DesignSurface : Control
{
    // Room around the picture, so a frame on the form's edge is seen.
    private const double Edge = 8;

    private const double HandleSize = 6;

    // How long the arrow keys rest before what they moved is saved.
    private static readonly TimeSpan Rest = TimeSpan.FromMilliseconds(500);

    private static readonly Pen Frame = new(Brushes.DodgerBlue, 1);
    private static readonly Pen Outline = new(Brushes.DodgerBlue, 1, DashStyle.Dash);

    private static readonly Cursor Cross = new(StandardCursorType.Cross);
    private static readonly Dictionary<DragSides, Cursor> Cursors = [];

    private readonly FormDesignerViewModel designer;
    private readonly DispatcherTimer rest;
    private DesignerPicture? shown;
    private Bitmap? bitmap;
    private Size size;
    private IReadOnlyList<DesignerControl>? gridsOf;
    private IReadOnlyList<DesignGrid> grids = [];
    private IBrush? ink;
    private IBrush? dots;

    /// <summary>
    /// The surface of <paramref name="designer"/>'s form.
    /// </summary>
    /// <param name="designer">The designer.</param>
    public DesignSurface(FormDesignerViewModel designer)
    {
        this.designer = designer;
        Focusable = true;
        ClipToBounds = true;
        Pointer = new DesignPointer(designer);
        rest = new DispatcherTimer(Rest, DispatcherPriority.Background, (_, _) => SaveNudge()) { IsEnabled = false };
        LostFocus += (_, _) => SaveNudge();
        DetachedFromVisualTree += (_, _) => SaveNudge();
    }

    /// <summary>
    /// What the mouse and the arrow keys are doing.
    /// </summary>
    public DesignPointer Pointer { get; }

    /// <summary>
    /// Whether the points controls snap to show.
    /// </summary>
    public bool ShowsGrid
    {
        get;
        set
        {
            field = value;
            InvalidateVisual();
        }
    }

    /// <summary>
    /// The class of the toolbox that was drawn is no longer the one to draw.
    /// </summary>
    public event Action? ToolUsed;

    /// <summary>
    /// A point of the window in the form's picture; null when it is outside what is shown of it.
    /// </summary>
    /// <param name="e">Where the mouse is.</param>
    public Point? PointOver(PointerEventArgs e) =>
        Parent is Visual shownIn && new Rect(shownIn.Bounds.Size).Contains(e.GetPosition(shownIn)) ? PointOf(e) : null;

    /// <summary>
    /// The control under the mouse a menu is asked for; null where there is none, or the menu is asked by the keyboard.
    /// </summary>
    /// <param name="e">The request.</param>
    public DesignerControl? Under(ContextRequestedEventArgs e) =>
        e.TryGetPosition(this, out var at) ? designer.ControlAt(at - new Point(Edge, Edge)) : null;

    /// <summary>
    /// Shows the designer's form as it is now.
    /// </summary>
    public void Update()
    {
        if (!ReferenceEquals(designer.Picture, shown))
        {
            shown = designer.Picture;
            _ = DecodeAsync(shown);
        }

        InvalidateVisual();
    }

    // A large form's picture takes a while to decode: not on HexIDE's thread.
    private async Task DecodeAsync(DesignerPicture? picture)
    {
        Bitmap? decoded = null;
        try
        {
            decoded = picture is null ? null : await Task.Run(() => new Bitmap(new MemoryStream(picture.Png, writable: false)));
        }
        catch (Exception ex)
        {
            Failures.Record(ex);
        }

        // A newer picture came first; a picture that can't be read leaves the last one.
        if (!ReferenceEquals(picture, shown) || (decoded is null && picture is not null))
        {
            decoded?.Dispose();
            return;
        }

        bitmap?.Dispose();
        bitmap = decoded;
        size = picture is { Scale: > 0 } ? new Size(picture.Width / picture.Scale, picture.Height / picture.Scale) : default;
        InvalidateMeasure();
        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize) => size + new Size(2 * Edge, 2 * Edge);

    /// <inheritdoc/>
    public override void Render(DrawingContext context)
    {
        // Something to click everywhere.
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        using var moved = context.PushTransform(Matrix.CreateTranslation(Edge, Edge));
        if (bitmap is not null)
        {
            context.DrawImage(bitmap, new Rect(size));
            DrawGrids(context);
        }

        foreach (var control in designer.Selected.Where(control => control.IsShown))
        {
            context.DrawRectangle(Frame, FormDesignerViewModel.BoundsOf(control));
        }

        // Its own colours, so the numbers read over any form and in either theme.
        foreach (var control in designer.TabStops)
        {
            var number = new FormattedText(control.TabIndex!.Value.ToString(CultureInfo.CurrentCulture), CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight, Typeface.Default, 11, Brushes.White);
            var at = FormDesignerViewModel.BoundsOf(control).TopLeft;
            context.DrawRectangle(Brushes.MediumBlue, null, new Rect(at, new Size(number.Width + 6, number.Height + 2)));
            context.DrawText(number, at + new Vector(3, 1));
        }

        if (Pointer.Resizable is { } resizable)
        {
            foreach (var (_, middle) in DesignGesture.Handles(FormDesignerViewModel.BoundsOf(resizable))
                .Where(handle => DesignPointer.HasHandle(resizable, handle.Sides)))
            {
                context.DrawRectangle(Brushes.White, Frame, new Rect(middle.X - HandleSize / 2, middle.Y - HandleSize / 2, HandleSize, HandleSize));
            }
        }

        foreach (var (_, box) in Pointer.Moving)
        {
            context.DrawRectangle(Outline, box);
        }

        if (Pointer.Band is { } band)
        {
            context.DrawRectangle(Outline, band);
        }
    }

    private void DrawGrids(DrawingContext context)
    {
        if (!ShowsGrid || !designer.CanEdit)
        {
            return;
        }

        if (!ReferenceEquals(gridsOf, designer.Controls))
        {
            gridsOf = designer.Controls;
            grids = DesignGrid.Of(gridsOf);
        }

        // Windows' high contrast. A high contrast theme picked in HexIDE alone isn't something an add-in can see.
        var strong = Application.Current?.PlatformSettings?.GetColorValues().ContrastPreference is ColorContrastPreference.High;
        var wanted = strong ? GetValue(TextElement.ForegroundProperty) ?? DesignGrid.Subtle : DesignGrid.Subtle;
        if (dots is null || ink != wanted)
        {
            ink = wanted;
            dots = DesignGrid.Dots(wanted);
        }

        foreach (var grid in grids)
        {
            grid.Draw(context, dots);
        }
    }

    /// <inheritdoc/>
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        // First, so a property being typed is saved to the controls it is of.
        Focus();
        SaveNudge();
        var at = PointOf(e);
        e.Handled = true;
        if (e.ClickCount == 2 && Pointer.Tool is null)
        {
            Pointer.Cancel();
            _ = designer.GoToHandlerAsync(designer.ControlAt(at));
            return;
        }

        Pointer.Press(at, (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Shift)) != 0);
        e.Pointer.Capture(this);
        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var at = PointOf(e);
        Pointer.Move(at, snaps: !e.KeyModifiers.HasFlag(KeyModifiers.Alt));
        Cursor = Pointer.Tool is not null ? Cross : Pointer.HandleAt(at) is { } handle ? CursorOf(handle) : Cursor.Default;
        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _ = Pointer.ReleaseAsync();
        ToolUsed?.Invoke();
        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        // Released first when the user let go; anything else took the mouse away.
        Pointer.Cancel();
        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        var step = e.KeyModifiers.HasFlag(KeyModifiers.Control) ? 1 : DesignGesture.Grid;
        Vector? by = e.Key switch
        {
            Key.Left => new Vector(-step, 0),
            Key.Right => new Vector(step, 0),
            Key.Up => new Vector(0, -step),
            Key.Down => new Vector(0, step),
            _ => null,
        };
        if (by is { } way)
        {
            if (Pointer.Nudge(way, e.KeyModifiers.HasFlag(KeyModifiers.Shift)))
            {
                rest.Stop();
                rest.Start();
                e.Handled = true;
                InvalidateVisual();
            }

            return;
        }

        switch (e.Key)
        {
            case Key.Escape:
                Pointer.Cancel();
                Pointer.Tool = null;
                ToolUsed?.Invoke();
                InvalidateVisual();
                break;
            case Key.Delete:
                SaveNudge();
                _ = designer.DeleteAsync();
                break;
            case Key.Z when e.KeyModifiers is KeyModifiers.Control:
                SaveNudge();
                _ = designer.UndoAsync();
                break;
            case Key.Y when e.KeyModifiers is KeyModifiers.Control:
            case Key.Z when e.KeyModifiers is (KeyModifiers.Control | KeyModifiers.Shift):
                SaveNudge();
                _ = designer.RedoAsync();
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    private void SaveNudge()
    {
        rest.Stop();
        _ = Pointer.RestAsync();
    }

    private static Cursor CursorOf(DragSides handle)
    {
        if (!Cursors.TryGetValue(handle, out var cursor))
        {
            Cursors[handle] = cursor = new Cursor(handle switch
            {
                DragSides.Left or DragSides.Right => StandardCursorType.SizeWestEast,
                DragSides.Top or DragSides.Bottom => StandardCursorType.SizeNorthSouth,
                DragSides.Left | DragSides.Top or DragSides.Right | DragSides.Bottom => StandardCursorType.TopLeftCorner,
                _ => StandardCursorType.TopRightCorner,
            });
        }

        return cursor;
    }

    private Point PointOf(PointerEventArgs e) => e.GetPosition(this) - new Point(Edge, Edge);
}
