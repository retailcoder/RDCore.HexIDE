using System.Text;
using System.Text.Json;
using Avalonia;
using HexIDE.Addins;
using RDCore.HexIDE.Platform;
using RDCore.HexIDE.Projects;
using RDCore.HexIDE.Resources;
using RDCore.HexIDE.Server;
using RDCore.SDK.Client;
using RDCore.SDK.Platform.Protocol;
using RDCore.SDK.Workspace;
using StreamJsonRpc;

namespace RDCore.HexIDE.Designer;

/// <summary>
/// An RDForms form of an open project.
/// </summary>
/// <param name="Name">Its module's name, as HexIDE has it.</param>
/// <param name="ModulePath">Its module, the <c>.rdform</c>.</param>
/// <param name="Project">Its project's name.</param>
internal sealed record FormItem(string Name, string ModulePath, string? Project)
{
    /// <summary>
    /// Its RDForms document, the <c>.xaml</c> beside its module.
    /// </summary>
    public string DocumentPath => RDProject.DocumentOf(ModulePath);

    /// <inheritdoc/>
    public override string ToString() => Project is null ? Name : $"{Project}.{Name}";
}

/// <summary>
/// The form designer: the picture of one form of the open projects, its controls and the properties of the ones selected, all as the language
/// server answers them, and the changes the user makes, each saved to the form's <c>.xaml</c> as it ends.
/// </summary>
/// <remarks>
/// <para>
/// The file is the only truth: it is read before each action, and an action on a form that changed on disk meanwhile is dropped, with the form
/// shown again, rather than written over the change. Files are read and written on another thread than the caller's.
/// </para>
/// <para>
/// Everything else runs on the thread that calls it, the window's: what is awaited comes back to it. Reads of the form and actions run one at a
/// time, in order.
/// </para>
/// </remarks>
/// <param name="host">HexIDE: its projects and its code windows.</param>
/// <param name="client">The designer's requests while the language server runs; null while it doesn't.</param>
/// <param name="files">The forms' files.</param>
/// <param name="reload">Has HexIDE read modules that were written again.</param>
/// <param name="delay">Waits, between two looks at what HexIDE has read again.</param>
/// <param name="refreshProjects">Has HexIDE read the projects' files again.</param>
/// <param name="panels">Keeps which form is shown, for the next session.</param>
internal sealed partial class FormDesignerViewModel(IHexIdeHost host, Func<RDCorePlatformClient?> client, IFormFiles files,
    Action<IReadOnlySet<string>> reload, Func<TimeSpan, Task> delay, Action? refreshProjects = null,
    PanelLayout? panels = null) : IDisposable
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly EditHistory history = new();
    private readonly Dictionary<DesignerControlName, int> pages = [];
    private CancellationTokenSource form = new();
    private ProjectText? document;

    // The file as the last look at it found it; empty makes the next look read it.
    private string stamp = string.Empty;

    // The client that drew the picture: another one, or none, is a server that has to be asked again.
    private RDCorePlatformClient? drawnBy;

    // The client whose server makes changes, and gave the toolbox; and the one whose server only shows forms. HexIDE does not give an add-in
    // the answer to initialize, where the capability is: a server says what it can do by the methods it has.
    private RDCorePlatformClient? toolboxOf;
    private RDCorePlatformClient? showsOnly;
    private string? lastFront;

    // Whether a form has been shown since HexIDE started: one that is closed since leaves the window empty.
    private bool hasShown;
    private double scale = 1;
    private int actions;
    private int reading;

    /// <summary>
    /// Goes up each time a form's text is read that isn't the one shown: a place taken before that is of another text.
    /// </summary>
    public int Reading => reading;

    private int selection;

    // The user came back since a picture was last asked for; a picture is being asked for; the answer the last one had.
    private bool returned;
    private bool drawing;
    private string? drawn;
    private readonly OpenModules modules = new(host, files.Read);
    private readonly Dictionary<string, string> renames = [];

    // HexIDE rereads a module on later turns of its UI thread.
    private const int Looks = 50;
    private static readonly TimeSpan Between = TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// Anything the window shows changed.
    /// </summary>
    public event Action? Changed;

    /// <summary>
    /// The RDForms forms of the open RDCore projects.
    /// </summary>
    public IReadOnlyList<FormItem> Forms { get; private set; } = [];

    /// <summary>
    /// The form shown; null when none is.
    /// </summary>
    public FormItem? Form { get; private set; }

    /// <summary>
    /// Its last picture; null before the first one.
    /// </summary>
    public DesignerPicture? Picture { get; private set; }

    /// <summary>
    /// The form itself, then its controls, back to front, where the last picture has them or where an action under way puts them.
    /// </summary>
    public IReadOnlyList<DesignerControl> Controls { get; private set; } = [];

    /// <summary>
    /// The controls selected; none means the form itself.
    /// </summary>
    public IReadOnlyList<DesignerControl> Selected { get; private set; } = [];

    /// <summary>
    /// The properties of the controls selected, or of the form.
    /// </summary>
    public IReadOnlyList<DesignerProperty> Properties { get; private set; } = [];

    /// <summary>
    /// The same properties by name, whatever their categories.
    /// </summary>
    public IReadOnlyList<DesignerProperty> PropertiesByName => [.. Properties.OrderBy(PlaceOf).ThenBy(property => property.Name, StringComparer.OrdinalIgnoreCase)];

    /// <summary>
    /// Where a property goes in a list, before the order of the list: the Name is first, as in VB6, and the others after it.
    /// </summary>
    /// <param name="property">The property.</param>
    public static int PlaceOf(DesignerProperty property) => IsName(property) ? 0 : 1;

    /// <summary>
    /// The text the property list shows for a property's name: the Name is (Name), as in VB6. The document and the edits have it as Name.
    /// </summary>
    /// <param name="property">The property.</param>
    public static string LabelOf(DesignerProperty property) => IsName(property) ? $"({property.Name})" : property.Name;

    private static bool IsName(DesignerProperty property) => string.Equals(property.Name, "Name", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The controls <see cref="Properties"/> are of; none for the form.
    /// </summary>
    public IReadOnlyList<DesignerControlName> PropertiesOf { get; private set; } = [];

    /// <summary>
    /// The controls that can be added.
    /// </summary>
    public IReadOnlyList<DesignerClass> Toolbox { get; private set; } = [];

    /// <summary>
    /// What went wrong last, or what the form's text has wrong; empty when nothing is.
    /// </summary>
    public string Status { get; private set; } = string.Empty;

    /// <summary>
    /// What is under way, which the window shows in place of <see cref="Status"/> until it is over; null when nothing is.
    /// </summary>
    public string? UnderWay
    {
        get;
        set
        {
            field = value;
            Changed?.Invoke();
        }
    }

    /// <summary>
    /// Whether the language server makes changes too, or only shows the form.
    /// </summary>
    public bool CanEdit => document is not null && client() is { } server && server == toolboxOf;

    /// <summary>
    /// Whether the window has the toolbox: a form is chosen and its server gave one. It stays while the next form opens, so that nothing moves
    /// under the mouse; its tools add only while <see cref="CanEdit"/>.
    /// </summary>
    public bool ShowsToolbox => Form is not null && client() is { } server && server == toolboxOf;

    /// <summary>
    /// Whether an action of this window can be undone.
    /// </summary>
    public bool CanUndo => CanEdit && history.CanUndo;

    /// <summary>
    /// Whether an undone action can be done again.
    /// </summary>
    public bool CanRedo => CanEdit && history.CanRedo;

    /// <summary>
    /// The user asked for the designer: the form whose code is in front, or the one already shown, or the last session's, or the first of the open
    /// projects.
    /// </summary>
    /// <param name="bringForward">Brings the window to the front: at once, and again when a code window had to be opened.</param>
    public Task OpenAsync(Action? bringForward = null)
    {
        ReadForms();
        var front = Front();
        // The code in front is known: the window takes its place.
        bringForward?.Invoke();
        lastFront = front?.ModulePath ?? lastFront;
        if (Status.Length > 0)
        {
            // Asked again after something went wrong: the form is drawn again, though its file didn't change.
            drawnBy = null;
        }

        if ((front ?? Form ?? LastOrFirst()) is { } shown)
        {
            return ShowAsync(shown, bringForward);
        }

        Say(Strings.DesignerNoForm);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Shows a form, unless it is the one shown.
    /// </summary>
    /// <param name="shown">One of <see cref="Forms"/>.</param>
    /// <param name="bringForward">Brings the window to the front, after a code window was opened.</param>
    public async Task ShowAsync(FormItem shown, Action? bringForward = null)
    {
        if (shown != Form)
        {
            Reset(shown);
            if (await StartServerAsync(shown))
            {
                bringForward?.Invoke();
            }
        }

        await LookAsync();
    }

    /// <summary>
    /// The window is shown, and looks again: at the open projects' forms, the one whose code came to the front, and whether the form's file
    /// or the language server changed. HexIDE tells an add-in none of these.
    /// </summary>
    public async Task LookAsync()
    {
        // An action or an earlier look is under way: the next look is soon enough. While HexIDE rereads a module an action wrote, the project
        // doesn't list it.
        if (gate.CurrentCount == 0)
        {
            return;
        }

        ReadForms();
        if (Form is not null && !Forms.Contains(Form))
        {
            Reset(null);
            Say(Strings.DesignerNoForm);
        }

        if (Front() is { } front && front.ModulePath != lastFront)
        {
            lastFront = front.ModulePath;
            if (front != Form)
            {
                Reset(front);
            }
        }

        if (Form is null && !hasShown)
        {
            // HexIDE opened the window by itself, as the last session left it.
            if (LastOrFirst() is { } again)
            {
                Reset(again);
            }
            else if (Status.Length == 0)
            {
                Say(Strings.DesignerNoForm);
            }
        }

        if (Form is not { } shown)
        {
            return;
        }

        if (client() is not { } server)
        {
            drawnBy = null;
            Say(Strings.DesignerNotConnected);
            return;
        }

        if (!gate.Wait(0))
        {
            return;
        }

        await HoldingGateAsync(form.Token, async token =>
        {
            var changed = await ReadIfChangedAsync(shown, token);
            if (changed || drawnBy != server)
            {
                await DrawAsync(token);
            }
            else if (returned)
            {
                await DrawAsync(token, quiet: true);
            }

            if (toolboxOf != server && showsOnly != server)
            {
                await ReadToolboxAsync(server, token);
            }

            await FollowCodeAsync(shown, token);
        });
    }

    /// <summary>
    /// The user came back to the designer or its window: the same text is shown again, as a picture file of the form may have changed on disk. Nothing changes
    /// when the answer is the same. A picture that is being asked for, or that is asked for before the next look, answers for the return.
    /// </summary>
    public Task LookAgainAsync()
    {
        if (drawing)
        {
            return Task.CompletedTask;
        }

        returned = true;
        return LookAsync();
    }

    /// <summary>
    /// The scale of the screen the window is on, which the picture is drawn at.
    /// </summary>
    /// <param name="value">1 for 100 %.</param>
    public Task ScaleAsync(double value)
    {
        if (value == scale)
        {
            return Task.CompletedTask;
        }

        scale = value;
        return RedrawAsync();
    }

    /// <summary>
    /// Shows another page of a control that has pages.
    /// </summary>
    /// <param name="control">The control.</param>
    /// <param name="page">The page, from 0.</param>
    public Task SelectPageAsync(DesignerControl control, int page)
    {
        if (control.SelectedPage == page || control.Control is not { } name)
        {
            return Task.CompletedTask;
        }

        pages[name] = page;
        return RedrawAsync();
    }

    /// <summary>
    /// Selects controls, and reads their properties.
    /// </summary>
    /// <param name="controls">The controls; none selects the form.</param>
    public Task SelectAsync(IReadOnlyList<DesignerControl> controls)
    {
        Selected = controls;
        Changed?.Invoke();
        return Task.WhenAll(ReadPropertiesAsync(form.Token), ReadEventsAsync(form.Token));
    }

    /// <summary>
    /// The control drawn on top at a point of the picture, or null for the form.
    /// </summary>
    /// <param name="at">The point.</param>
    public DesignerControl? ControlAt(Point at) =>
        Controls.LastOrDefault(control => control is { IsShown: true, Control: not null } && ReachOf(control).Contains(at));

    // Where a click takes a control: a level or an upright line has no height or no width of its own.
    private static Rect ReachOf(DesignerControl control)
    {
        const double least = 6;
        var box = BoundsOf(control);
        return box.Inflate(new Thickness(Math.Max(0, (least - box.Width) / 2), Math.Max(0, (least - box.Height) / 2)));
    }

    /// <summary>
    /// What a click at a point of the picture selects.
    /// </summary>
    /// <param name="at">The point.</param>
    /// <param name="adds">Whether the control joins the selection, or leaves it, rather than replaces it.</param>
    public IReadOnlyList<DesignerControl> SelectionAfterClick(Point at, bool adds) => (ControlAt(at), adds) switch
    {
        (null, true) => Selected,
        (null, false) => [],
        ({ } control, false) => [control],
        ({ } control, true) when Selected.Contains(control) => [.. Selected.Where(other => other != control)],
        ({ } control, true) => [.. Selected, control],
    };

    /// <summary>
    /// The container a control added at a point goes into: a control or the form; null where there is neither.
    /// </summary>
    /// <param name="at">The point.</param>
    public DesignerControl? ContainerAt(Point at) =>
        Controls.LastOrDefault(control => control.IsShown && control.IsContainer && BoundsOf(control).Contains(at));

    /// <summary>
    /// The corner of a control's container, where its grid starts.
    /// </summary>
    /// <param name="control">The control.</param>
    public Point OriginOf(DesignerControl control) => InsideOf(Find(control.Parent));

    /// <summary>
    /// Where a container's own places are counted from in the picture.
    /// </summary>
    /// <param name="container">The container.</param>
    public static Point InsideOf(DesignerControl? container) => container switch
    {
        null => default,
        { Inside: { } inside } => new Point(inside.Left, inside.Top),
        _ => BoundsOf(container).TopLeft,
    };

    /// <summary>
    /// The form itself; null before the first picture.
    /// </summary>
    public DesignerControl? FormControl => Find(null);

    /// <summary>
    /// The selected controls an action moves: those that can be, without the ones inside another selected control, which go with it.
    /// </summary>
    public IReadOnlyList<DesignerControl> Movable => [.. Selected.Where(control => control.CanMove && !IsInside(control, Selected))];

    /// <summary>
    /// A control's box in the picture.
    /// </summary>
    /// <param name="control">The control.</param>
    public static Rect BoundsOf(DesignerControl control) =>
        new(control.Bounds.Left, control.Bounds.Top, control.Bounds.Width, control.Bounds.Height);

    /// <summary>
    /// Moves or resizes controls. They are shown where they go at once, before the language server answers.
    /// </summary>
    /// <param name="moves">Each control and its new box in the picture.</param>
    public Task PlaceAsync(IReadOnlyList<(DesignerControl Control, Rect Box)> moves)
    {
        var changed = moves.Where(move => BoundsOf(move.Control) != move.Box).ToList();
        if (changed.Count == 0 || !CanEdit)
        {
            return Task.CompletedTask;
        }

        foreach (var (control, box) in changed)
        {
            Shift(control, box);
        }

        Changed?.Invoke();
        return ActAsync(new DesignerAction
        {
            Kind = DesignerActionKind.Place,
            Moves = [.. changed.Select(move => new DesignerMove
            {
                Control = move.Control.Control,
                Left = move.Box.Left,
                Top = move.Box.Top,
                Width = move.Box.Width,
                Height = move.Box.Height,
            })],
        });
    }

    /// <summary>
    /// Adds a control where the user drew or dropped it.
    /// </summary>
    /// <param name="className">Its class, one of <see cref="Toolbox"/>.</param>
    /// <param name="at">Its corner in the picture.</param>
    /// <param name="size">Its size; null for the class's own.</param>
    public Task AddAsync(string className, Point at, Size? size)
    {
        var container = ContainerAt(at);
        return ActAsync(new DesignerAction
        {
            Kind = DesignerActionKind.Add,
            ClassName = className,
            Container = container?.Control,
            Page = container?.SelectedPage,
            Left = at.X,
            Top = at.Y,
            Width = size?.Width,
            Height = size?.Height,
        });
    }

    /// <summary>
    /// Deletes the controls selected.
    /// </summary>
    public Task DeleteAsync() => Selected.Count == 0
        ? Task.CompletedTask
        : ActAsync(new DesignerAction { Kind = DesignerActionKind.Delete, Controls = NamesOf(Selected) });

    /// <summary>
    /// Sets a property of controls, or of the form.
    /// </summary>
    /// <param name="controls">The controls, as <see cref="PropertiesOf"/> had them when the user began; none for the form.</param>
    /// <param name="property">The property.</param>
    /// <param name="value">Its value, as the document writes it; null for its default.</param>
    public Task SetAsync(IReadOnlyList<DesignerControlName> controls, DesignerProperty property, string? value) => property.IsReadOnly || (value is null ? property.IsDefault : value == property.Value)
        ? Task.CompletedTask
        : ActAsync(new DesignerAction
        {
            Kind = DesignerActionKind.Set,
            Controls = controls,
            Property = property.Name,
            Value = value,
        });

    /// <summary>
    /// The control a rename is for, the one selected or the form, and its name; null while several are selected or nothing renames. The
    /// property list may not have caught up with the selection: it has no say.
    /// </summary>
    public (DesignerControl Control, string Name)? RenameTarget =>
        CanReachCode && Selected switch { [] => FormControl, [var one] => one, _ => null } is { } control
            ? (control, control.Control?.Name ?? Form?.Name ?? string.Empty)
            : null;

    // A control as it is named now: what was listed, drawn or held by a drag before a rename still means the control. Asked once the actions
    // before have ended, as a rename under way is one of them.
    internal DesignerControlName Current(DesignerControlName name)
    {
        for (var steps = 0; steps < renames.Count && Find(name) is null && renames.TryGetValue(name.Name, out var next); steps++)
        {
            name = name with { Name = next };
        }

        return name;
    }

    // The renamed control is the same control: selected still, and the property list's still.
    private void Renamed(DesignerControlName from, DesignerControlName to)
    {
        renames.Remove(to.Name);
        renames[from.Name] = to.Name;
        DesignerControlName Named(DesignerControlName name) => name.Name == from.Name ? name with { Name = to.Name } : name;
        // What is inside it still is: the rename's picture isn't drawn while another action waits.
        DesignerControl Same(DesignerControl control) => control with
        {
            Control = control.Control is { } name ? Named(name) : null,
            Parent = control.Parent is { } parent ? Named(parent) : null,
        };
        foreach (var (name, page) in pages.Where(page => page.Key.Name == from.Name).ToList())
        {
            pages.Remove(name);
            pages[Named(name)] = page;
        }

        Controls = [.. Controls.Select(Same)];
        Selected = [.. Selected.Select(Same)];
        PropertiesOf = [.. PropertiesOf.Select(Named)];
    }

    /// <summary>
    /// Whether changing a property renames: the Name of one control or of the form, with a server that renames.
    /// </summary>
    /// <param name="property">The property.</param>
    public bool Renames(DesignerProperty property) => property.Name == "Name" && CanReachCode && PropertiesOf.Count <= 1;

    /// <summary>
    /// Sets a property as the property list had it when the user began; a Name renames. False when the rename was refused.
    /// </summary>
    /// <param name="on">The form it was listed for: nothing is done once another is shown.</param>
    /// <param name="controls">The controls it was listed for; none for the form.</param>
    /// <param name="property">The property.</param>
    /// <param name="value">The value, or null for the default.</param>
    public async Task<bool> SetPropertyAsync(FormItem? on, IReadOnlyList<DesignerControlName> controls, DesignerProperty property, string? value)
    {
        if (on != Form)
        {
            return true;
        }

        if (Renames(property))
        {
            return await RenameAsync(controls is [var one] ? one : null, value ?? string.Empty);
        }

        await SetAsync(controls, property, value);
        return true;
    }

    /// <summary>
    /// Asks for a font and sets it.
    /// </summary>
    /// <param name="on">The form the property was listed for: nothing is set once another is shown.</param>
    /// <param name="controls">The controls it was listed for; none for the form.</param>
    /// <param name="property">The property.</param>
    /// <param name="ask">Asks, from the font the property has; null when the user cancels.</param>
    public async Task ChooseFontAsync(FormItem? on, IReadOnlyList<DesignerControlName> controls, DesignerProperty property,
        Func<DesignerFont?, Task<DesignerFont?>> ask)
    {
        if (await ask(property.Font) is { } font && on == Form)
        {
            await SetFontAsync(controls, property, font);
        }
    }

    /// <summary>
    /// Sets a font of controls, or of the form: the whole of it, of which the server writes what the document needs.
    /// </summary>
    /// <param name="controls">The controls, as <see cref="PropertiesOf"/> had them when the user began; none for the form.</param>
    /// <param name="property">The property.</param>
    /// <param name="font">The font.</param>
    public Task SetFontAsync(IReadOnlyList<DesignerControlName> controls, DesignerProperty property, DesignerFont font) => property.IsReadOnly || font == property.Font
        ? Task.CompletedTask
        : ActAsync(new DesignerAction { Kind = DesignerActionKind.Set, Controls = controls, Property = property.Name, Font = font });

    /// <summary>
    /// Whether the picture shows the tab order.
    /// </summary>
    public bool ShowsTabOrder
    {
        get;
        set
        {
            field = value;
            Changed?.Invoke();
        }
    }

    /// <summary>
    /// The controls the Tab key stops at, each with its place in the order, while the tab order shows.
    /// </summary>
    public IReadOnlyList<DesignerControl> TabStops => ShowsTabOrder && CanReachCode
        ? [.. Controls.Where(control => control is { IsShown: true, IsTabStop: true, TabIndex: not null })]
        : [];

    private Task<bool> ActAsync(DesignerAction action, DialogChange? dialog = null) =>
        ChangeAsync((server, current, token) => EditAsync(server, current, action, token), dialog);

    // What an action makes of the form's text; null when there is nothing to change.
    private async Task<Change?> EditAsync(RDCorePlatformClient server, ProjectText current, DesignerAction action, CancellationToken token)
    {
        action = action with
        {
            Controls = [.. action.Controls.Select(Current)],
            Moves = [.. action.Moves.Select(move => move.Control is { } moved ? move with { Control = Current(moved) } : move)],
            Container = action.Container is { } container ? Current(container) : null,
        };
        var answer = await server.DesignerEditAsync(new DesignerEditParams { Uri = new Uri(current.Path), Text = current.Text, Action = action }, token);
        if (answer.Problem is { } problem)
        {
            throw new RefusedException(problem);
        }

        if (answer.Edits.Count == 0)
        {
            return null;
        }

        FileChange[] made = [new(current.Path, current.Bytes, current.With(answer.Edits).Bytes)];
        return new Change(made, answer.Select, () => history.Did(made));
    }

    /// <summary>
    /// Shows a form that was just made, with its making as the first action of its history, so Undo deletes it.
    /// </summary>
    /// <param name="modulePath">The new form's module, which an open project lists.</param>
    /// <param name="made">The files that were created.</param>
    public async Task OpenNewAsync(string modulePath, IReadOnlyList<FileChange> made)
    {
        ReadForms();
        if (Forms.FirstOrDefault(item => WorkspacePaths.Comparer.Equals(item.ModulePath, modulePath)) is not { } created)
        {
            return;
        }

        // The code that is in front now doesn't take the window from the new form.
        lastFront = Front()?.ModulePath ?? lastFront;
        await ShowAsync(created);
        await WithGateAsync(async token =>
        {
            if (Form == created)
            {
                // Read first: reading a form for the first time starts its history over.
                await ReadIfChangedAsync(created, token);
                history.Did(made);
                Changed?.Invoke();
            }
        });
    }

    // Tells the language server that an Undo deleted a new form's files, and leaves the form.
    private async Task ForgetFormAsync(RDCorePlatformClient server, FormItem shown, IReadOnlyList<string> deleted)
    {
        string? problem;
        try
        {
            problem = (await server.DesignerFilesAsync(
                new DesignerFilesParams { Deleted = [.. deleted.Select(path => new Uri(path))] }, CancellationToken.None)).Problem;
        }
        catch (Exception ex)
        {
            problem = ReasonOf(ex);
        }

        refreshProjects?.Invoke();
        if (Form == shown)
        {
            Reset(null);
            lastFront = Front()?.ModulePath ?? lastFront;
        }

        if (problem is not null)
        {
            Say(Strings.NewFormStillListed(problem));
        }
    }

    // A change of the form's files, saved at once; whether it was. It is dropped when the form changed since the user saw it, but a dialog's
    // change goes on where the text has what the dialog shows, and says why when it isn't saved.
    private async Task<bool> ChangeAsync(Func<RDCorePlatformClient, ProjectText, CancellationToken, Task<Change?>> change, DialogChange? dialog = null)
    {
        if (Form is not { } shown || !CanEdit || client() is not { } server)
        {
            return false;
        }

        var seen = reading;
        var saved = false;
        actions++;
        try
        {
            await WithGateAsync(async token =>
            {
                if (dialog is null && seen != reading)
                {
                    // The window read the file's new text by itself since.
                    await ShowChangedAsync(shown, token);
                    return;
                }

                if (dialog is null && await DropIfChangedAsync(shown, token))
                {
                    return;
                }

                var refused = string.Empty;
                try
                {
                    if (dialog is not null && !await StillShownAsync(server, shown, dialog, token))
                    {
                        return;
                    }

                    if (await change(server, document!, token) is { } made)
                    {
                        if (!await WriteAsync(made.Files, token, made.Deleted, made.Written))
                        {
                            if (!await DropIfChangedAsync(shown, token))
                            {
                                Say(Strings.DesignerCodeChanged);
                            }

                            dialog?.Failure = Status;
                            return;
                        }

                        saved = true;
                        dialog?.Failure = null;
                        // The form is gone, with its history.
                        if (made.Deleted is not null)
                        {
                            return;
                        }

                        made.Saved();
                        if (made.Select is { } select)
                        {
                            Selected = [.. select.Select(name => Find(name) ?? new DesignerControl { Control = name })];
                        }
                    }
                    else
                    {
                        // There was nothing to change.
                        dialog?.Failure = null;
                    }
                }
                catch (Exception ex) when (!token.IsCancellationRequested)
                {
                    // The form is drawn again below, which puts back what was shown in its new place already.
                    refused = ReasonOf(ex);
                    dialog?.Failure = refused;
                }

                // Another action is waiting, whose own picture shows this one too.
                if (actions == 1 || refused.Length > 0)
                {
                    await DrawAsync(token);
                    if (refused.Length > 0)
                    {
                        Say(refused);
                    }
                }
            });
        }
        finally
        {
            actions--;
        }

        return saved;
    }

    // Writes the files of an action, all of them or none; false when one isn't what the action was made on. HexIDE rereads the modules written.
    // An action that deletes runs what tells of it, whatever has been shown meanwhile.
    private async Task<bool> WriteAsync(IReadOnlyList<FileChange> changes, CancellationToken token, Func<Task>? deleted = null,
        Action? kept = null)
    {
        token.ThrowIfCancellationRequested();
        var written = await Task.Run(() => FileChanges.Write(files, changes), CancellationToken.None);
        if (written)
        {
            kept?.Invoke();
        }

        if (written && deleted is not null)
        {
            await deleted();
            return true;
        }

        if (written)
        {
            var code = changes.Select(change => change.Path).Where(path => !IsDocument(path)).ToHashSet(WorkspacePaths.Comparer);
            if (code.Count > 0)
            {
                var listed = Listed(code).Count;
                reload(code);
                for (var look = 0; look < Looks && !token.IsCancellationRequested && !await HasRereadAsync(code, listed); look++)
                {
                    await delay(Between);
                }

                // A window the reread closed brings another to the front: the designer stays on its form.
                lastFront = Front()?.ModulePath ?? lastFront;
            }
        }

        // Another form may have been shown while the files were written: they are saved, and are no longer this window's.
        token.ThrowIfCancellationRequested();
        stamp = string.Empty;
        if (written && changes.FirstOrDefault(change => IsDocument(change.Path)) is { } drawn)
        {
            document = ProjectText.From(drawn.Path, drawn.After!);
        }

        return written;
    }

    // Whether HexIDE lists modules that were written as often as it did, each with the text of its file.
    private async Task<bool> HasRereadAsync(IReadOnlyCollection<string> code, int listed) =>
        Listed(code).Count >= listed && (await UnsavedAsync(code)).Count == 0;

    // Whether a path is the document of the form shown, as against a module.
    private bool IsDocument(string path) => Form is { } shown && WorkspacePaths.Comparer.Equals(path, shown.DocumentPath);

    // The form is read and shown again when its file isn't what was read, and the action that found it so is dropped.
    private async Task<bool> DropIfChangedAsync(FormItem shown, CancellationToken token)
    {
        stamp = string.Empty;
        if (!await ReadIfChangedAsync(shown, token))
        {
            return false;
        }

        await ShowChangedAsync(shown, token);
        return true;
    }

    private async Task ShowChangedAsync(FormItem shown, CancellationToken token)
    {
        await DrawAsync(token, another: true);
        Say(Strings.DesignerFileChanged(Path.GetFileName(shown.DocumentPath)));
    }

    // Whether the form's text isn't what it was, or hadn't been read.
    private async Task<bool> ReadIfChangedAsync(FormItem shown, CancellationToken token)
    {
        var known = stamp;
        var (now, bytes) = await Task.Run(() =>
        {
            // The stamp first: a write that comes between the two makes the next look read the file again.
            var found = files.StampOf(shown.DocumentPath);
            return (found, found.Length > 0 && found == known ? null : files.Read(shown.DocumentPath));
        }, token);
        token.ThrowIfCancellationRequested();
        if (bytes is null || document?.IsSameAs(bytes) is true)
        {
            stamp = now;
            return false;
        }

        document = ProjectText.From(shown.DocumentPath, bytes);
        stamp = now;
        history.Clear();
        renames.Clear();
        reading++;
        return true;
    }

    private Task RedrawAsync() => document is null ? Task.CompletedTask : WithGateAsync(token => DrawAsync(token));

    // The picture of the text as it is. A form that can't be drawn keeps its last one.
    private async Task DrawAsync(CancellationToken token, bool another = false, bool quiet = false)
    {
        returned = false;
        drawing = true;
        try
        {
            await ShowPictureAsync(token, another, quiet);
        }
        finally
        {
            drawing = false;
        }
    }

    private async Task ShowPictureAsync(CancellationToken token, bool another, bool quiet)
    {
        if (document is not { } current || client() is not { } server)
        {
            return;
        }

        // A request that fails leaves no answer: the next one is applied, whatever it is.
        var last = drawn;
        drawn = null;
        var answer = await server.DesignerShowAsync(new DesignerShowParams
        {
            Uri = new Uri(current.Path),
            Text = current.Text,
            Scale = scale,
            Pages = [.. pages.Select(page => new DesignerPage { Control = page.Key, Page = page.Value })],
        }, token);
        token.ThrowIfCancellationRequested();
        drawnBy = server;
        drawn = JsonSerializer.Serialize(answer);
        // An action that began meanwhile draws the form itself, with its controls where the user put them.
        if (quiet && (drawn == last || actions > 0))
        {
            // A dropped answer that differs isn't on screen: the action may end without drawing, and the next answer is applied.
            drawn = drawn == last ? last : null;
            return;
        }

        if (answer.Picture is { } picture && answer.Problem is null)
        {
            Picture = picture;
            // An action that waits has its controls where the user put them already, unless it is about another text than this one.
            if (another || actions <= 1)
            {
                Controls = answer.Controls;
            }

            Selected = [.. Selected.Select(control => Find(control.Control)).OfType<DesignerControl>()];
        }

        Say(answer.Problem ?? (answer.Errors.Count > 0
            ? Strings.DesignerError(answer.Errors[0].Range.Start.Line + 1, answer.Errors[0].Message)
            : string.Empty));
        await ReadPropertiesAsync(token);
        await ReadEventsAsync(token);
    }

    // A server that doesn't know the toolbox makes no changes: the window shows the form, and that is all.
    private async Task ReadToolboxAsync(RDCorePlatformClient server, CancellationToken token)
    {
        try
        {
            Toolbox = (await server.DesignerToolboxAsync(token)).Classes;
            toolboxOf = server;
        }
        catch (RemoteMethodNotFoundException)
        {
            Toolbox = [];
            showsOnly = server;
        }

        Changed?.Invoke();
    }

    private async Task ReadPropertiesAsync(CancellationToken token)
    {
        var asked = ++selection;
        var readingAsked = reading;
        if (document is not { } current || client() is not { } server)
        {
            return;
        }

        try
        {
            var of = NamesOf(Selected);
            var answer = await server.DesignerPropertiesAsync(new DesignerPropertiesParams { Uri = new Uri(current.Path), Text = current.Text, Controls = of }, token);
            // Another selection, or another text, was asked for meanwhile.
            if (asked == selection && !token.IsCancellationRequested)
            {
                PropertiesOf = of;
                Properties = answer.Properties;
                listedAt = readingAsked;
                if (answer.Problem is { } problem)
                {
                    Status = problem;
                }

                Changed?.Invoke();
            }
        }
        catch (Exception ex) when (!token.IsCancellationRequested)
        {
            Say(ReasonOf(ex));
        }
        catch (OperationCanceledException)
        {
            // Another form is shown.
        }
    }

    private async Task WithGateAsync(Func<CancellationToken, Task> work)
    {
        var token = form.Token;
        try
        {
            await gate.WaitAsync(token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        await HoldingGateAsync(token, work);
    }

    private async Task HoldingGateAsync(CancellationToken token, Func<CancellationToken, Task> work)
    {
        try
        {
            await work(token);
        }
        catch (Exception ex)
        {
            // Another form is shown: what this one's work came to is of no interest.
            if (!token.IsCancellationRequested)
            {
                Say(ReasonOf(ex));
            }
        }
        finally
        {
            gate.Release();
        }
    }

    // Another form, or none: what was under way for the last one ends, but a file being written is written whole.
    private void Reset(FormItem? shown)
    {
        form.Cancel();
        form = new CancellationTokenSource();
        Form = shown;
        if (shown is not null)
        {
            hasShown = true;
            panels?.Form = shown.ModulePath;
        }

        (codeSeen, codeMoved) = (null, false);
        document = null;
        drawnBy = null;
        stamp = string.Empty;
        history.Clear();
        renames.Clear();
        pages.Clear();
        Picture = null;
        Controls = [];
        Selected = [];
        Properties = [];
        Events = [];
        Say(string.Empty);
    }

    private void ReadForms()
    {
        var found = host.Project.GetProjects().Where(project => RDCoreServer.IsRDCoreProject(project.ProjectPath)).SelectMany(project => project.Files)
            .Where(file => IsForm(file.FilePath)).Select(file => new FormItem(file.FileName, file.FilePath, file.Project)).ToList();
        if (!found.SequenceEqual(Forms))
        {
            Forms = found;
            Changed?.Invoke();
        }
    }

    private FormItem? LastOrFirst() =>
        Forms.FirstOrDefault(item => WorkspacePaths.Comparer.Equals(item.ModulePath, panels?.Form ?? string.Empty)) ?? Forms.FirstOrDefault();

    private FormItem? Front() => host.Editor.GetActiveDocument()?.FilePath is { } path && IsForm(path)
        ? Forms.FirstOrDefault(item => WorkspacePaths.Comparer.Equals(item.ModulePath, path))
        : null;

    private static bool IsForm(string path) => string.Equals(Path.GetExtension(path), ProjectModuleKinds.RDFormsModuleExtension, StringComparison.OrdinalIgnoreCase);

    // HexIDE starts a language server with the first document it serves: a form picked before any code was opened has its own opened; whether it was.
    private async Task<bool> StartServerAsync(FormItem shown)
    {
        if (client() is null && host.Editor.GetActiveDocument() is null)
        {
            await host.Editor.TryNavigateTo(shown.Name, 1, 1, shown.Project);
            // HexIDE may answer while it holds its dispatcher's lock: the rest is a job of its own.
            await Task.Yield();
            return true;
        }

        return false;
    }

    private AddinFileInfo? ModuleAt(Uri uri) => host.Project.GetProjects().SelectMany(project => project.Files)
        .FirstOrDefault(file => WorkspacePaths.Comparer.Equals(file.FilePath, uri.LocalPath));

    // The control of a name; the form for none.
    private DesignerControl? Find(DesignerControlName? name) => Controls.FirstOrDefault(control => control.Control == name);

    private static IReadOnlyList<DesignerControlName> NamesOf(IReadOnlyList<DesignerControl> controls) =>
        [.. controls.Select(control => control.Control).OfType<DesignerControlName>()];

    private bool IsInside(DesignerControl control, IReadOnlyList<DesignerControl> others) =>
        control.ContainersIn(Controls).Any(container => others.Any(other => other.Control == container));

    // A control in its new box, with what is inside it.
    private void Shift(DesignerControl control, Rect box)
    {
        var by = box.TopLeft - BoundsOf(control).TopLeft;
        DesignerControl Moved(DesignerControl each) => each.Control == control.Control
            ? each with { Bounds = new DesignerBounds { Left = box.Left, Top = box.Top, Width = box.Width, Height = box.Height } }
            : IsInside(each, [control])
                ? each with { Bounds = each.Bounds with { Left = each.Bounds.Left + by.X, Top = each.Bounds.Top + by.Y } }
                : each;
        var moved = Controls.Select(Moved).ToList();
        Selected = [.. Selected.Select(Moved)];
        Controls = moved;
    }

    private void Say(string status)
    {
        Status = status;
        Changed?.Invoke();
    }

    internal static string ReasonOf(Exception failure) => failure switch
    {
        RefusedException => failure.Message,
        RemoteMethodNotFoundException => Strings.DesignerNotSupported,
        RemoteInvocationException refused => Strings.DesignerFailed(refused.Message),
        ConnectionLostException or ObjectDisposedException or OperationCanceledException or InvalidOperationException => Strings.DesignerNotConnected,
        FileNotFoundException or DirectoryNotFoundException => Strings.DesignerNoDocument,
        DecoderFallbackException => Strings.DesignerNotText,

        _ => Strings.DesignerFailed(Failures.Describe(failure)),
    };

    /// <inheritdoc/>
    public void Dispose() => form.Cancel();

    // The files an action writes, the controls to select then, and what the history does once they are saved.
    private sealed record Change(IReadOnlyList<FileChange> Files, IReadOnlyList<DesignerControlName>? Select, Action Saved)
    {
        // Set when the action deletes the form: what tells of it, in place of Saved and the new picture.
        public Func<Task>? Deleted { get; init; }

        // What to do as soon as the files are written, whatever is shown by then.
        public Action? Written { get; init; }
    }

    // The language server refused an action, and says why in the user's language.
    private sealed class RefusedException(string problem) : Exception(problem);
}
