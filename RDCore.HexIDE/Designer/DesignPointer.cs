using Avalonia;
using RDCore.SDK.Platform.Protocol;

namespace RDCore.HexIDE.Designer;

/// <summary>
/// What the mouse and the arrow keys do on the form: they select, move, resize and draw controls. The new places are outlines until the button
/// is released or the keys rest, so nothing here waits for the language server.
/// </summary>
/// <param name="designer">The designer whose form it is.</param>
internal sealed class DesignPointer(FormDesignerViewModel designer)
{
    // How far a handle reaches, and how far the mouse goes before a press is a drag.
    private const double Reach = 5;
    private const double Slack = 3;

    private Gesture gesture;
    private FormItem? form;
    private int reading;
    private Point from;
    private bool dragged;
    private DragSides sides;
    private DesignerControl? pressed;
    private IReadOnlyList<(DesignerControl Control, Rect Box)> before = [];
    private Vector nudged;

    private enum Gesture
    {
        None,
        Select,
        Move,
        Resize,
        Draw,
        Nudge,
        NudgeSize,
    }

    /// <summary>
    /// Whether the mouse is held on the form, or the arrow keys are moving a control.
    /// </summary>
    public bool IsBusy => gesture is not Gesture.None;

    /// <summary>
    /// The class the next press on the form draws; null to select.
    /// </summary>
    public string? Tool { get; set; }

    /// <summary>
    /// Whether what the mouse moves, draws or drops goes to the grid. A drag with Alt held ignores it either way.
    /// </summary>
    public bool SnapsToGrid { get; set; } = true;

    /// <summary>
    /// The controls being moved or resized, and where they would go.
    /// </summary>
    public IReadOnlyList<(DesignerControl Control, Rect Box)> Moving { get; private set; } = [];

    /// <summary>
    /// The box being drawn: a selection's, or a new control's.
    /// </summary>
    public Rect? Band { get; private set; }

    /// <summary>
    /// The sides the handle at a point moves; null when there is none: nothing there, several controls selected, or a size that can't change.
    /// </summary>
    /// <param name="at">The point.</param>
    public DragSides? HandleAt(Point at) => Resizable is { } control
        && DesignGesture.HandleAt(FormDesignerViewModel.BoundsOf(control), at, Reach) is { } handle && HasHandle(control, handle) ? handle : null;

    /// <summary>
    /// The control whose handles are shown: the one selected, or the form when none is.
    /// </summary>
    public DesignerControl? Resizable => designer.CanEdit && designer.Selected switch
    {
        [] => designer.FormControl,
        [var one] => one,
        _ => null,
    } is { CanResize: true, IsShown: true } control ? control : null;

    /// <summary>
    /// Whether a control has a handle: the form's own corner stays where it is.
    /// </summary>
    /// <param name="control">The control.</param>
    /// <param name="handle">The sides the handle moves.</param>
    public static bool HasHandle(DesignerControl control, DragSides handle) =>
        control.Control is not null || (handle & (DragSides.Left | DragSides.Top)) == 0;

    /// <summary>
    /// The mouse button went down.
    /// </summary>
    /// <param name="at">Where, in the picture.</param>
    /// <param name="adds">Whether the control there joins the selection, or leaves it.</param>
    public void Press(Point at, bool adds)
    {
        Cancel();
        (form, reading, from, pressed) = (designer.Form, designer.Reading, at, null);
        if (Tool is not null && designer.CanEdit)
        {
            gesture = Gesture.Draw;
        }
        else if (!adds && HandleAt(at) is { } handle)
        {
            (gesture, sides) = (Gesture.Resize, handle);
            before = BoxesOf([Resizable!]);
        }
        else if (designer.ControlAt(at) is not { } control)
        {
            gesture = Gesture.Select;
            Select(designer.SelectionAfterClick(at, adds));
        }
        else
        {
            // A press on one of several selected controls may be the start of a drag of them all.
            if (adds || !designer.Selected.Contains(control))
            {
                Select(designer.SelectionAfterClick(at, adds));
            }

            pressed = adds ? null : control;
            if (!adds && designer.CanEdit && designer.Movable is { Count: > 0 } movable)
            {
                (gesture, before) = (Gesture.Move, BoxesOf(movable));
            }
        }
    }

    /// <summary>
    /// The mouse moved.
    /// </summary>
    /// <param name="at">Where to, in the picture.</param>
    /// <param name="snaps">Whether what is dragged stays on the grid.</param>
    public void Move(Point at, bool snaps)
    {
        if (gesture is Gesture.None or Gesture.Nudge or Gesture.NudgeSize)
        {
            return;
        }

        var by = at - from;
        dragged |= Math.Abs(by.X) > Slack || Math.Abs(by.Y) > Slack;
        if (!dragged)
        {
            return;
        }

        var grid = GridOf(snaps);
        switch (gesture)
        {
            case Gesture.Select:
                Band = DesignGesture.Between(from, at);
                break;
            case Gesture.Draw:
                var origin = FormDesignerViewModel.InsideOf(designer.ContainerAt(from));
                Band = DesignGesture.Between(DesignGesture.Snap(from, origin, grid), DesignGesture.Snap(at, origin, grid));
                break;
            default:
                // The control under the mouse goes to the grid, and the others go as far.
                var moved = gesture is Gesture.Resize ? sides : DragSides.None;
                var (lead, box) = before.FirstOrDefault(each => each.Control.Control == pressed?.Control, before[0]);
                var snapped = DesignGesture.Snap(box, moved, by, designer.OriginOf(lead), grid);
                Moving = [.. before.Select(each => (each.Control, DesignGesture.Apply(each.Box, moved, snapped)))];
                break;
        }
    }

    /// <summary>
    /// The mouse button was released: what was dragged is saved.
    /// </summary>
    public Task ReleaseAsync()
    {
        var (ended, tool, band, moving, start, control) = (gesture, Tool, Band, Moving, from, pressed);
        var moved = dragged;
        var same = IsSame;
        Cancel();
        if (!same)
        {
            return Task.CompletedTask;
        }

        switch (ended)
        {
            case Gesture.Draw:
                Tool = null;
                return band is { Width: > 0, Height: > 0 } drawn
                    ? designer.AddAsync(tool!, drawn.TopLeft, drawn.Size)
                    : DropAsync(tool!, start, snaps: true);
            case Gesture.Select when band is { } around:
                return designer.SelectAsync([.. designer.Controls.Where(each =>
                    each is { Control: not null, IsShown: true } && around.Intersects(FormDesignerViewModel.BoundsOf(each)))]);
            case Gesture.Move or Gesture.Resize when moved:
                return designer.PlaceAsync(moving);
            case Gesture.Move when designer.Selected.Count > 1 && control is not null:
                return designer.SelectAsync([control]);
            default:
                return Task.CompletedTask;
        }
    }

    /// <summary>
    /// A class of the toolbox is dragged over the form.
    /// </summary>
    /// <param name="tool">The class.</param>
    /// <param name="at">Where, in the picture; null outside it.</param>
    /// <param name="snaps">Whether it stays on the grid.</param>
    public void Drag(DesignerClass tool, Point? at, bool snaps) =>
        Band = at is { } over && IsOnForm(over) ? new Rect(Snapped(over, snaps), new Size(tool.Width, tool.Height)) : null;

    /// <summary>
    /// A class of the toolbox is dropped on the form, or clicked on it: a control of its own size is added there.
    /// </summary>
    /// <param name="className">The class.</param>
    /// <param name="at">Where, in the picture.</param>
    /// <param name="snaps">Whether it goes to the grid.</param>
    public Task DropAsync(string className, Point at, bool snaps)
    {
        Band = null;
        return IsOnForm(at) ? designer.AddAsync(className, Snapped(at, snaps), null) : Task.CompletedTask;
    }

    /// <summary>
    /// An arrow key moves the selected controls, or changes their size. It is saved once the keys rest (<see cref="RestAsync"/>), as one action.
    /// </summary>
    /// <param name="by">How far.</param>
    /// <param name="resizes">Whether it changes their size.</param>
    /// <returns>Whether there was something to move.</returns>
    public bool Nudge(Vector by, bool resizes)
    {
        var kind = resizes ? Gesture.NudgeSize : Gesture.Nudge;
        if (gesture != kind || !IsSame)
        {
            if (gesture is not Gesture.None and not Gesture.Nudge and not Gesture.NudgeSize)
            {
                // The mouse is dragging.
                return false;
            }

            _ = RestAsync();
            IReadOnlyList<DesignerControl> controls = !designer.CanEdit ? []
                : resizes ? [.. designer.Selected.Where(control => control.CanResize)] : designer.Movable;
            if (controls.Count == 0)
            {
                return false;
            }

            (gesture, form, reading, before) = (kind, designer.Form, designer.Reading, BoxesOf(controls));
        }

        nudged += by;
        Moving = [.. before.Select(each => (each.Control, DesignGesture.Apply(each.Box, resizes ? DragSides.Right | DragSides.Bottom : DragSides.None, nudged)))];
        return true;
    }

    /// <summary>
    /// The arrow keys rest, or something else begins: what they moved is saved.
    /// </summary>
    public Task RestAsync()
    {
        if (gesture is not Gesture.Nudge and not Gesture.NudgeSize)
        {
            return Task.CompletedTask;
        }

        var (moving, same) = (Moving, IsSame);
        Cancel();
        return same ? designer.PlaceAsync(moving) : Task.CompletedTask;
    }

    /// <summary>
    /// Ends the drag under way: everything stays where it was.
    /// </summary>
    public void Cancel()
    {
        gesture = Gesture.None;
        dragged = false;
        nudged = default;
        before = [];
        Moving = [];
        Band = null;
    }

    // Whether the form shown is still the one the gesture began on, with the text it had.
    private bool IsSame => form == designer.Form && reading == designer.Reading;

    private void Select(IReadOnlyList<DesignerControl> controls) => _ = designer.SelectAsync(controls);

    private bool IsOnForm(Point at) => designer.FormControl is { } shown && FormDesignerViewModel.BoundsOf(shown).Contains(at);

    private Point Snapped(Point at, bool snaps) =>
        DesignGesture.Snap(at, FormDesignerViewModel.InsideOf(designer.ContainerAt(at)), GridOf(snaps));

    private double GridOf(bool snaps) => snaps && SnapsToGrid ? DesignGesture.Grid : 0;

    private static IReadOnlyList<(DesignerControl Control, Rect Box)> BoxesOf(IReadOnlyList<DesignerControl> controls) =>
        [.. controls.Select(control => (control, FormDesignerViewModel.BoundsOf(control)))];
}
