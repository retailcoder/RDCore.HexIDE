using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using RDCore.HexIDE.Platform;
using RDCore.SDK.Platform.Protocol;

namespace RDCore.HexIDE.Designer;

/// <summary>
/// The form's picture, with a frame around each selected control: a click selects the control under it, and Ctrl or Shift adds it to the
/// selection or takes it out.
/// </summary>
internal sealed class DesignSurface : Control
{
    // Room around the picture, so a frame on the form's edge is seen.
    private const double Edge = 8;

    private static readonly Pen Frame = new(Brushes.DodgerBlue, 1);

    private readonly FormDesignerViewModel designer;
    private DesignerPicture? shown;
    private Bitmap? bitmap;
    private Size size;

    /// <summary>
    /// The surface of <paramref name="designer"/>'s form.
    /// </summary>
    /// <param name="designer">The designer.</param>
    public DesignSurface(FormDesignerViewModel designer)
    {
        this.designer = designer;
        Focusable = true;
        ClipToBounds = true;
    }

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
        }

        foreach (var control in designer.Selected.Where(control => control.IsShown))
        {
            context.DrawRectangle(Frame, FormDesignerViewModel.BoundsOf(control));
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

        Focus();
        var adds = (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Shift)) != 0;
        _ = designer.SelectAsync(designer.SelectionAfterClick(PointOf(e), adds));
        e.Handled = true;
    }

    private Point PointOf(PointerEventArgs e) => e.GetPosition(this) - new Point(Edge, Edge);
}
