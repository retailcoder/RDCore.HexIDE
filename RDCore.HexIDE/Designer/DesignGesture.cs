using Avalonia;

namespace RDCore.HexIDE.Designer;

/// <summary>
/// What a drag moves: the whole box, or the sides named.
/// </summary>
[Flags]
internal enum DragSides
{
    /// <summary>
    /// The box itself, at its size.
    /// </summary>
    None = 0,

    /// <summary>
    /// The left side.
    /// </summary>
    Left = 1,

    /// <summary>
    /// The top side.
    /// </summary>
    Top = 2,

    /// <summary>
    /// The right side.
    /// </summary>
    Right = 4,

    /// <summary>
    /// The bottom side.
    /// </summary>
    Bottom = 8,
}

/// <summary>
/// The boxes a mouse drag or an arrow key gives the selected controls, in the picture's pixels: worked out in the window, so a drag never
/// waits for the language server.
/// </summary>
internal static class DesignGesture
{
    /// <summary>
    /// The distance between two lines of the grid.
    /// </summary>
    public const double Grid = 8;

    /// <summary>
    /// The smallest side a drag leaves.
    /// </summary>
    public const double Smallest = 1;

    /// <summary>
    /// The sides whose handle is at a point: a corner's two, a side's middle one; null when no handle is there.
    /// </summary>
    /// <param name="box">The selected control's box.</param>
    /// <param name="at">The point.</param>
    /// <param name="reach">How far from a handle's middle still counts.</param>
    public static DragSides? HandleAt(Rect box, Point at, double reach) =>
        Handles(box).Where(handle => Math.Abs(handle.Middle.X - at.X) <= reach && Math.Abs(handle.Middle.Y - at.Y) <= reach)
            // The bottom right first: a small control's handles overlap, and that one makes it larger.
            .OrderByDescending(handle => handle.Sides).Select(handle => (DragSides?)handle.Sides).FirstOrDefault();

    /// <summary>
    /// A box's eight handles. A level or an upright line has no height or no width: one at each end, and one that slants it.
    /// </summary>
    /// <param name="box">The selected control's box.</param>
    public static IEnumerable<(DragSides Sides, Point Middle)> Handles(Rect box) => box switch
    {
        { Height: 0, Width: > 0 } =>
        [
            (DragSides.Left, box.TopLeft),
            (DragSides.Right, box.TopRight),
            (DragSides.Bottom, new Point(box.Center.X, box.Bottom)),
        ],
        { Width: 0, Height: > 0 } =>
        [
            (DragSides.Top, box.TopLeft),
            (DragSides.Bottom, box.BottomLeft),
            (DragSides.Right, new Point(box.Right, box.Center.Y)),
        ],
        _ => Around(box),
    };

    private static IEnumerable<(DragSides Sides, Point Middle)> Around(Rect box) =>
    [
        (DragSides.Left | DragSides.Top, box.TopLeft),
        (DragSides.Top, new Point(box.Center.X, box.Top)),
        (DragSides.Right | DragSides.Top, box.TopRight),
        (DragSides.Left, new Point(box.Left, box.Center.Y)),
        (DragSides.Right, new Point(box.Right, box.Center.Y)),
        (DragSides.Left | DragSides.Bottom, box.BottomLeft),
        (DragSides.Bottom, new Point(box.Center.X, box.Bottom)),
        (DragSides.Right | DragSides.Bottom, box.BottomRight),
    ];

    /// <summary>
    /// How far a drag goes once the side or the corner it moves is on the grid.
    /// </summary>
    /// <param name="box">The box of the control under the mouse when the drag started.</param>
    /// <param name="sides">What the drag moves.</param>
    /// <param name="by">How far the mouse went.</param>
    /// <param name="origin">Where the grid starts: the corner of the control's container.</param>
    /// <param name="grid">The distance between two lines of the grid; 0 for none.</param>
    public static Vector Snap(Rect box, DragSides sides, Vector by, Point origin, double grid)
    {
        var x = sides.HasFlag(DragSides.Right) ? box.Right : box.Left;
        var y = sides.HasFlag(DragSides.Bottom) ? box.Bottom : box.Top;
        return new Vector(OnGrid(x + by.X, origin.X, grid) - x, OnGrid(y + by.Y, origin.Y, grid) - y);
    }

    /// <summary>
    /// A point on the grid.
    /// </summary>
    /// <param name="at">The point.</param>
    /// <param name="origin">Where the grid starts.</param>
    /// <param name="grid">The distance between two lines of the grid; 0 for none.</param>
    public static Point Snap(Point at, Point origin, double grid) => new(OnGrid(at.X, origin.X, grid), OnGrid(at.Y, origin.Y, grid));

    /// <summary>
    /// A box once a drag moved it, or the sides named.
    /// </summary>
    /// <param name="box">The box when the drag started.</param>
    /// <param name="sides">What the drag moves.</param>
    /// <param name="by">How far, as <see cref="Snap(Rect, DragSides, Vector, Point, double)"/> has it.</param>
    public static Rect Apply(Rect box, DragSides sides, Vector by)
    {
        if (sides is DragSides.None)
        {
            return box.Translate(by);
        }

        var (left, top, right, bottom) = (box.Left, box.Top, box.Right, box.Bottom);
        // A side dragged past the other one stops beside it.
        left = sides.HasFlag(DragSides.Left) ? Math.Min(left + by.X, right - Smallest) : left;
        top = sides.HasFlag(DragSides.Top) ? Math.Min(top + by.Y, bottom - Smallest) : top;
        right = sides.HasFlag(DragSides.Right) ? Math.Max(right + by.X, left + Smallest) : right;
        bottom = sides.HasFlag(DragSides.Bottom) ? Math.Max(bottom + by.Y, top + Smallest) : bottom;
        // A size the drag doesn't change stays the very number the server gave, so the document keeps its own.
        return new Rect(left, top,
            by.X == 0 || (sides & (DragSides.Left | DragSides.Right)) == 0 ? box.Width : right - left,
            by.Y == 0 || (sides & (DragSides.Top | DragSides.Bottom)) == 0 ? box.Height : bottom - top);
    }

    /// <summary>
    /// The box between two corners, whichever comes first.
    /// </summary>
    /// <param name="from">A corner.</param>
    /// <param name="to">The opposite one.</param>
    public static Rect Between(Point from, Point to) =>
        new(Math.Min(from.X, to.X), Math.Min(from.Y, to.Y), Math.Abs(to.X - from.X), Math.Abs(to.Y - from.Y));

    private static double OnGrid(double value, double origin, double grid) =>
        grid > 0 ? origin + Math.Round((value - origin) / grid, MidpointRounding.AwayFromZero) * grid : Math.Round(value);
}
