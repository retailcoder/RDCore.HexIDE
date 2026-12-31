using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using RDCore.SDK.Platform.Protocol;

namespace RDCore.HexIDE.Designer;

/// <summary>
/// The grid of the form, or of a container in it: a dot at each point its controls snap to, except where a control is drawn over it.
/// </summary>
/// <param name="Area">The inside of the container, in the picture. Its corner is where the grid starts.</param>
/// <param name="Covered">The boxes of the controls drawn over it. A container among them has a grid of its own.</param>
internal sealed record DesignGrid(Rect Area, IReadOnlyList<Rect> Covered)
{
    /// <summary>
    /// The grids of a form's containers, the form's own first.
    /// </summary>
    /// <param name="controls">The form and its controls, in the order they are drawn: a container before what it holds.</param>
    public static IReadOnlyList<DesignGrid> Of(IReadOnlyList<DesignerControl> controls)
    {
        var shown = controls.Where(control => control.IsShown).ToList();
        return [.. shown.Index().Where(each => each.Item.IsContainer).Select(each =>
        {
            var box = FormDesignerViewModel.BoundsOf(each.Item);
            var corner = FormDesignerViewModel.InsideOf(each.Item);
            // A caption or tabs make one of the two larger: the border is the smaller one, and is as thick at the right and at the bottom.
            var border = Math.Max(0, Math.Min(corner.X - box.Left, corner.Y - box.Top));
            var area = new Rect(corner, new Size(Math.Max(0, box.Right - border - corner.X), Math.Max(0, box.Bottom - border - corner.Y)));
            return new DesignGrid(area, [.. shown.Skip(each.Index + 1).Select(FormDesignerViewModel.BoundsOf).Where(area.Intersects)]);
        })];
    }

    /// <summary>
    /// The dots' own colour: low in contrast on a light form and on a dark one.
    /// </summary>
    public static readonly IBrush Subtle = new ImmutableSolidColorBrush(Color.FromRgb(0x80, 0x80, 0x80), 0.5);

    /// <summary>
    /// The pattern <see cref="Draw"/> repeats: a dot of one pixel, on the pixel a control's corner snaps to.
    /// </summary>
    /// <param name="ink">The dot's colour.</param>
    public static DrawingBrush Dots(IBrush ink) => new()
    {
        TileMode = TileMode.Tile,
        Stretch = Stretch.None,
        SourceRect = new RelativeRect(0, 0, DesignGesture.Grid, DesignGesture.Grid, RelativeUnit.Absolute),
        DestinationRect = new RelativeRect(0, 0, DesignGesture.Grid, DesignGesture.Grid, RelativeUnit.Absolute),
        Drawing = new DrawingGroup
        {
            Children =
            [
                // The tile's own size, which the dot alone wouldn't give it.
                new GeometryDrawing { Brush = Brushes.Transparent, Geometry = new RectangleGeometry(new Rect(0, 0, DesignGesture.Grid, DesignGesture.Grid)) },
                new GeometryDrawing { Brush = ink, Geometry = new RectangleGeometry(new Rect(0, 0, 1, 1)) },
            ],
        },
    };

    /// <summary>
    /// Draws the dots: one pattern, repeated over the area.
    /// </summary>
    /// <param name="context">The picture's drawing.</param>
    /// <param name="dots">The pattern (<see cref="Dots"/>).</param>
    public void Draw(DrawingContext context, IBrush dots)
    {
        if (Area.Width <= 0 || Area.Height <= 0)
        {
            return;
        }

        var covered = new GeometryGroup { FillRule = FillRule.NonZero };
        foreach (var box in Covered)
        {
            covered.Children.Add(new RectangleGeometry(box));
        }

        using var clipped = context.PushGeometryClip(new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(Area), covered));
        using var moved = context.PushTransform(Matrix.CreateTranslation(Area.X, Area.Y));
        context.FillRectangle(dots, new Rect(Area.Size));
    }
}
