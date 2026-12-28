using System.Text;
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
internal sealed class FormDesignerViewModel(IHexIdeHost host, Func<RDCorePlatformClient?> client, IFormFiles files) : IDisposable
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly EditHistory history = new();
    private readonly Dictionary<DesignerControlName, int> pages = [];
    private CancellationTokenSource form = new();
    private FormDocument? document;

    // The file as the last look at it found it; empty makes the next look read it.
    private string stamp = string.Empty;

    // The client that drew the picture: another one, or none, is a server that has to be asked again.
    private RDCorePlatformClient? drawnBy;

    // The client whose server makes changes, and gave the toolbox; and the one whose server only shows forms. HexIDE does not give an add-in
    // the answer to initialize, where the capability is: a server says what it can do by the methods it has.
    private RDCorePlatformClient? toolboxOf;
    private RDCorePlatformClient? showsOnly;
    private string? lastFront;
    private double scale = 1;
    private int actions;
    private int reading;

    /// <summary>
    /// Goes up each time a form's text is read that isn't the one shown: a place taken before that is of another text.
    /// </summary>
    public int Reading => reading;

    private int selection;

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
    /// Whether the language server makes changes too, or only shows the form.
    /// </summary>
    public bool CanEdit => document is not null && client() is { } server && server == toolboxOf;

    /// <summary>
    /// Whether an action of this window can be undone.
    /// </summary>
    public bool CanUndo => CanEdit && history.CanUndo;

    /// <summary>
    /// Whether an undone action can be done again.
    /// </summary>
    public bool CanRedo => CanEdit && history.CanRedo;

    /// <summary>
    /// The user asked for the designer: the form whose code is in front, or the one already shown, or the first of the open projects.
    /// </summary>
    public Task OpenAsync()
    {
        ReadForms();
        var front = Front();
        lastFront = front?.ModulePath ?? lastFront;
        if (Status.Length > 0)
        {
            // Asked again after something went wrong: the form is drawn again, though its file didn't change.
            drawnBy = null;
        }

        if ((front ?? Form ?? Forms.FirstOrDefault()) is { } shown)
        {
            return ShowAsync(shown);
        }

        Say(Strings.DesignerNoForm);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Shows a form, unless it is the one shown.
    /// </summary>
    /// <param name="shown">One of <see cref="Forms"/>.</param>
    public async Task ShowAsync(FormItem shown)
    {
        if (shown != Form)
        {
            Reset(shown);
            await StartServerAsync(shown);
        }

        await LookAsync();
    }

    /// <summary>
    /// The window is shown, and looks again: at the open projects' forms, the one whose code came to the front, and whether the form's file
    /// or the language server changed. HexIDE tells an add-in none of these.
    /// </summary>
    public async Task LookAsync()
    {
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

        // An action or an earlier look is under way: the next look is soon enough.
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

            if (toolboxOf != server && showsOnly != server)
            {
                await ReadToolboxAsync(server, token);
            }
        });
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
        return ReadPropertiesAsync(form.Token);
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
    /// Undoes this window's last action.
    /// </summary>
    public Task UndoAsync() => ChangeAsync((_, current, _) => Task.FromResult<Change?>(
        history.CanUndo ? new Change(history.Earlier, null, () => history.Undid(current.Text)) : null));

    /// <summary>
    /// Does the last undone action again.
    /// </summary>
    public Task RedoAsync() => ChangeAsync((_, current, _) => Task.FromResult<Change?>(
        history.CanRedo ? new Change(history.Later, null, () => history.Redid(current.Text)) : null));

    /// <summary>
    /// Shows the code that answers a control's usual event, or the form's, written first when there is none.
    /// </summary>
    /// <param name="control">The control; null for the form.</param>
    public async Task GoToHandlerAsync(DesignerControl? control)
    {
        if (Form is not { } shown || !CanEdit || client() is not { } server)
        {
            return;
        }

        await WithGateAsync(async token =>
        {
            if (await DropIfChangedAsync(shown, token))
            {
                return;
            }

            DesignerHandlerResult handler;
            try
            {
                handler = await server.DesignerHandlerAsync(
                    new DesignerHandlerParams { Uri = new Uri(document!.Path), Text = document.Text, Control = control?.Control }, token);
            }
            catch (RemoteMethodNotFoundException)
            {
                // A server may make changes and not know the event procedures: a double-click does nothing then.
                return;
            }

            if (handler.Problem is { } problem)
            {
                Say(problem);
                return;
            }

            foreach (var (uri, edits) in handler.Edit?.Changes ?? new Dictionary<string, IReadOnlyList<RefactorTextEdit>>())
            {
                if (!Uri.TryCreate(uri, UriKind.Absolute, out var changed) || ModuleAt(changed) is not { } module)
                {
                    Say(Strings.DesignerCannotOpenCode(shown.Name));
                    return;
                }

                // HexIDE counts lines and columns from 1.
                var applied = await host.Editor.TryApplyEdits(module.FileName, [.. edits.Select(edit => new AddinTextEdit(
                    edit.Range.Start.Line + 1, edit.Range.Start.Character + 1, edit.Range.End.Line + 1, edit.Range.End.Character + 1, edit.NewText))],
                    module.Project);
                // HexIDE may answer while it holds its dispatcher's lock: the rest is a job of its own.
                await Task.Yield();
                if (!applied.Succeeded)
                {
                    Say(Strings.DesignerCannotOpenCode(shown.Name));
                    return;
                }
            }

            if (handler.Uri is { } at && handler.Position is { } position)
            {
                var shownCode = ModuleAt(at) is { } module
                    && (await host.Editor.TryNavigateTo(module.FileName, position.Line + 1, position.Character + 1, module.Project)).Succeeded;
                await Task.Yield();
                Say(shownCode ? string.Empty : Strings.DesignerCannotOpenCode(shown.Name));
            }
        });
    }

    private Task ActAsync(DesignerAction action) => ChangeAsync(async (server, current, token) =>
    {
        var answer = await server.DesignerEditAsync(new DesignerEditParams { Uri = new Uri(current.Path), Text = current.Text, Action = action }, token);
        if (answer.Problem is { } problem)
        {
            throw new RefusedException(problem);
        }

        return answer.Edits.Count == 0
            ? null
            : new Change(RefactorTextEdit.Apply(current.Text, answer.Edits), answer.Select, () => history.Did(current.Text));
    });

    // A change of the form's text, saved at once. It is dropped when the file changed since the user saw it.
    private async Task ChangeAsync(Func<RDCorePlatformClient, FormDocument, CancellationToken, Task<Change?>> change)
    {
        if (Form is not { } shown || !CanEdit || client() is not { } server)
        {
            return;
        }

        var seen = reading;
        actions++;
        try
        {
            await WithGateAsync(async token =>
            {
                if (seen != reading)
                {
                    // The window read the file's new text by itself since.
                    await ShowChangedAsync(shown, token);
                    return;
                }

                if (await DropIfChangedAsync(shown, token))
                {
                    return;
                }

                var refused = string.Empty;
                try
                {
                    if (await change(server, document!, token) is { } made)
                    {
                        if (!await SaveAsync(document!.With(made.Text), token))
                        {
                            await DropIfChangedAsync(shown, token);
                            return;
                        }

                        made.Saved();
                        if (made.Select is { } select)
                        {
                            Selected = [.. select.Select(name => Find(name) ?? new DesignerControl { Control = name })];
                        }
                    }
                }
                catch (Exception ex) when (!token.IsCancellationRequested)
                {
                    // The form is drawn again below, which puts back what was shown in its new place already.
                    refused = ReasonOf(ex);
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
    }

    // Saves the document unless the file isn't what was read any more.
    private async Task<bool> SaveAsync(FormDocument changed, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var read = document!;
        var saved = await Task.Run(() =>
        {
            if (!read.IsSameAs(files.Read(read.Path)))
            {
                return false;
            }

            files.Write(read.Path, changed.Bytes);
            return true;
        }, CancellationToken.None);
        // Another form may have been shown while the file was written: this one is saved, and is no longer this window's.
        token.ThrowIfCancellationRequested();
        stamp = string.Empty;
        if (saved)
        {
            document = changed;
        }

        return saved;
    }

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

        document = FormDocument.From(shown.DocumentPath, bytes);
        stamp = now;
        history.Clear();
        reading++;
        return true;
    }

    private Task RedrawAsync() => document is null ? Task.CompletedTask : WithGateAsync(token => DrawAsync(token));

    // The picture of the text as it is. A form that can't be drawn keeps its last one.
    private async Task DrawAsync(CancellationToken token, bool another = false)
    {
        if (document is not { } current || client() is not { } server)
        {
            return;
        }

        var answer = await server.DesignerShowAsync(new DesignerShowParams
        {
            Uri = new Uri(current.Path),
            Text = current.Text,
            Scale = scale,
            Pages = [.. pages.Select(page => new DesignerPage { Control = page.Key, Page = page.Value })],
        }, token);
        token.ThrowIfCancellationRequested();
        drawnBy = server;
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
        document = null;
        drawnBy = null;
        stamp = string.Empty;
        history.Clear();
        pages.Clear();
        Picture = null;
        Controls = [];
        Selected = [];
        Properties = [];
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

    private FormItem? Front() => host.Editor.GetActiveDocument()?.FilePath is { } path && IsForm(path)
        ? Forms.FirstOrDefault(item => WorkspacePaths.Comparer.Equals(item.ModulePath, path))
        : null;

    private static bool IsForm(string path) => string.Equals(Path.GetExtension(path), ProjectModuleKinds.RDFormsModuleExtension, StringComparison.OrdinalIgnoreCase);

    // HexIDE starts a language server with the first document it serves: a form picked before any code was opened has its own opened.
    private async Task StartServerAsync(FormItem shown)
    {
        if (client() is null && host.Editor.GetActiveDocument() is null)
        {
            await host.Editor.TryNavigateTo(shown.Name, 1, 1, shown.Project);
            // HexIDE may answer while it holds its dispatcher's lock: the rest is a job of its own.
            await Task.Yield();
        }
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

    private static string ReasonOf(Exception failure) => failure switch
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

    // A form's text once it changed, the controls to select then, and what the history does once it is saved.
    private sealed record Change(string Text, IReadOnlyList<DesignerControlName>? Select, Action Saved);

    // The language server refused an action, and says why in the user's language.
    private sealed class RefusedException(string problem) : Exception(problem);
}
