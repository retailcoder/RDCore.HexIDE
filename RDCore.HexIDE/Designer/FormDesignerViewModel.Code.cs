using System.Text;
using HexIDE.Addins;
using RDCore.HexIDE.Projects;
using RDCore.HexIDE.Resources;
using RDCore.SDK.Client;
using RDCore.SDK.Platform.Protocol;
using RDCore.SDK.Workspace;
using StreamJsonRpc;

namespace RDCore.HexIDE.Designer;

// What reaches the code: the events of a control and their procedures, rename, and Undo and Redo, which may have code to take back.
internal sealed partial class FormDesignerViewModel
{
    // The client whose server answers the events, and the one whose server doesn't: a server of version 3 answers them, the procedures and rename.
    private RDCorePlatformClient? reachesCode;
    private RDCorePlatformClient? noCode;
    private int eventsAsked;

    // The procedure asked for, until it is answered, and the name of the control another was asked for meanwhile.
    private (FormItem Form, DesignerControlName? Control, string? Event)? handling;
    private string? notDone;

    // The module the last procedure was typed into, and the version of it the server had then. HexIDE gives an add-in no version of a document: that
    // one is known to be past, as typing makes another.
    private (string Path, int Version)? typedInto;

    // HexIDE tells the server of what was typed 300 ms later.
    private static readonly TimeSpan UntilTold = TimeSpan.FromMilliseconds(600);

    /// <summary>
    /// The events of the control selected, or of the form; none while several controls are.
    /// </summary>
    public IReadOnlyList<DesignerEvent> Events { get; private set; } = [];

    /// <summary>
    /// The events by name, whatever the server's order.
    /// </summary>
    public IReadOnlyList<DesignerEvent> EventsByName => [.. Events.OrderBy(offered => offered.Name, StringComparer.OrdinalIgnoreCase)];

    /// <summary>
    /// Why there are no events to show; empty when there are some, or they are still to be read.
    /// </summary>
    public string EventsNote => Form is null ? string.Empty
        : Selected.Count > 1 ? Strings.DesignerEventsOfOne
        : client() is { } server && server == noCode ? Strings.DesignerNotSupported
        : string.Empty;

    /// <summary>
    /// Whether the events show, and so are read again when the form's module is edited.
    /// </summary>
    public bool FollowsCode
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                if (value)
                {
                    _ = RefreshEventsAsync();
                }
            }
        }
    }

    // The module's text at the last look, and whether it had just changed then.
    private string? codeSeen;
    private bool codeMoved;

    // HexIDE tells the server of what was typed a moment after an add-in can see it: the events are read at the first look that finds the module as the
    // one before did.
    private async Task FollowCodeAsync(FormItem shown, CancellationToken token)
    {
        if (!FollowsCode || !CanReachCode || ModuleAt(new Uri(shown.ModulePath)) is not { } module)
        {
            return;
        }

        var held = await modules.TextAsync(module);
        token.ThrowIfCancellationRequested();
        if (held != codeSeen)
        {
            (codeSeen, codeMoved) = (held, true);
        }
        else if (codeMoved)
        {
            codeMoved = false;
            await ReadEventsAsync(token);
        }
    }

    /// <summary>
    /// Whether the language server reaches the code: the events, their procedures, rename and the tab order.
    /// </summary>
    public bool CanReachCode => document is not null && client() is { } server && server == reachesCode;

    /// <summary>
    /// Reads the events again while they show: a procedure may have been written or removed since, which HexIDE doesn't say.
    /// </summary>
    public Task RefreshEventsAsync() => ReadEventsAsync(form.Token);

    private async Task ReadEventsAsync(CancellationToken token)
    {
        var asked = ++eventsAsked;
        if (document is not { } current || client() is not { } server || server == noCode)
        {
            return;
        }

        if (Selected.Count > 1)
        {
            Events = [];
            Changed?.Invoke();
            return;
        }

        // Asked once of each server, to learn whether it reaches the code; after that, only while the events show.
        if (!FollowsCode && server == reachesCode)
        {
            Events = [];
            return;
        }

        try
        {
            var answer = await server.DesignerEventsAsync(
                new DesignerEventsParams { Uri = new Uri(current.Path), Text = current.Text, Control = Selected is [var one] ? one.Control : null }, token);
            // Another selection, or another text, was asked for meanwhile.
            if (asked == eventsAsked && !token.IsCancellationRequested)
            {
                reachesCode = server;
                Events = answer.Events;
                if (answer.Problem is { } problem)
                {
                    Status = problem;
                }

                Changed?.Invoke();
            }
        }
        catch (RemoteMethodNotFoundException)
        {
            noCode = server;
            Events = [];
            Changed?.Invoke();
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

    // Where the caret was in each form's module seen in front, by the module's path.
    private readonly Dictionary<string, (int Line, int Column)> carets = new(WorkspacePaths.Comparer);

    /// <summary>
    /// Shows the shown form's code module, as View Code does: nothing is written. The caret is left where the designer last saw it in that
    /// module's window, at the module's start when it saw none: HexIDE brings a window to an add-in's line and column only.
    /// </summary>
    public Task ViewCodeAsync() => Form is not { } shown ? Task.CompletedTask : WithGateAsync(async _ =>
    {
        SeeCaret();
        var module = ModuleAt(new Uri(shown.ModulePath));
        var (line, column) = module is not null && carets.TryGetValue(module.FilePath, out var seen) ? seen : (1, 1);
        // The module may be shorter than when its caret was seen: its start is shown then.
        var opened = module is not null
            && (await NavigateAsync(module, line, column) || (line, column) != (1, 1) && await NavigateAsync(module, 1, 1));
        Say(opened ? string.Empty : Strings.DesignerCannotOpenCode(shown.Name));
        Changed?.Invoke();
    });

    // The caret of the form's module in front, if one is: kept for View Code once its window is behind.
    private void SeeCaret()
    {
        if (host.Editor.GetActiveDocument()?.FilePath is { } path && IsForm(path) && host.Editor.GetSelection() is { } at)
        {
            carets[path] = (at.StartLine, at.StartColumn);
        }
    }

    /// <summary>
    /// Shows the procedure that handles an event of a control, or of the form, written first when there is none. A module HexIDE has no unsaved
    /// changes to is saved with it; one that has some keeps them, and the procedure is unsaved with them.
    /// </summary>
    /// <param name="control">The control; null for the form.</param>
    /// <param name="eventName">The event; null for the usual one of the control's class.</param>
    public async Task GoToHandlerAsync(DesignerControl? control, string? eventName = null)
    {
        if (Form is not { } shown || !CanEdit || client() is not { } server)
        {
            return;
        }

        // HexIDE tells the server of what was typed a moment later: asked again before the answer, the server would write the same procedure again.
        var asked = (shown, control?.Control, eventName);
        if (handling is { } busy)
        {
            if (busy != asked)
            {
                notDone = control?.Control?.Name ?? shown.Name;
                Say(Strings.DesignerCodeBusy(notDone));
            }

            return;
        }

        handling = asked;
        try
        {
            await HandleAsync(shown, server, control, eventName);
        }
        finally
        {
            handling = null;
            // What the first one had to say took the place of the word about the second: both are said.
            if (notDone is { } name && Form == shown)
            {
                var busyWord = Strings.DesignerCodeBusy(name);
                Say(Status.Length == 0 || Status == busyWord ? busyWord : $"{Status} {busyWord}");
            }

            notDone = null;
        }
    }

    private Task HandleAsync(FormItem shown, RDCorePlatformClient server, DesignerControl? control, string? eventName) =>
        WithGateAsync(async token =>
        {
            if (await DropIfChangedAsync(shown, token))
            {
                return;
            }

            if (ModuleAt(new Uri(shown.ModulePath)) is not { } module)
            {
                Say(Strings.DesignerCannotOpenCode(shown.Name));
                return;
            }

            var saved = (await UnsavedAsync([module.FilePath])).Count == 0;
            // The server reads a module as an open window has it, and one without a window from its file.
            if (!saved && !await NavigateAsync(module, 1, 1))
            {
                Say(Strings.DesignerCannotOpenCode(shown.Name));
                return;
            }

            string? held;
            byte[] bytes;
            DesignerHandlerResult handler;
            for (var again = false; ; again = true)
            {
                held = await modules.TextAsync(module);
                if (held is null)
                {
                    Say(Strings.DesignerCannotOpenCode(shown.Name));
                    return;
                }

                bytes = await Task.Run(() => files.Read(module.FilePath), token);
                try
                {
                    handler = await server.DesignerHandlerAsync(new DesignerHandlerParams
                    {
                        Uri = new Uri(document!.Path),
                        Text = document.Text,
                        Control = control?.Control is { } named ? Current(named) : null,
                        Event = eventName,
                    }, token);
                }
                catch (RemoteMethodNotFoundException)
                {
                    // A server may make changes and not know the event procedures: a double-click does nothing then.
                    return;
                }

                if (handler.Version is not { } version || typedInto is not { } past || past.Version != version
                    || !WorkspacePaths.Comparer.Equals(past.Path, module.FilePath))
                {
                    break;
                }

                // The answer is of the module as it was before the last procedure was typed.
                if (again)
                {
                    // A module closed and opened again counts from the start: the next double-click is taken as it comes.
                    typedInto = null;
                    Say(Strings.DesignerCodeChanged);
                    return;
                }

                await delay(UntilTold);
                token.ThrowIfCancellationRequested();
            }

            if (handler.Problem is { } problem)
            {
                Say(problem);
                return;
            }

            var unsaved = false;
            if (handler.Edit?.Changes is { Count: > 0 } changes)
            {
                if (changes.Count != 1 || !Uri.TryCreate(changes.Keys.Single(), UriKind.Absolute, out var changed)
                    || !WorkspacePaths.Comparer.Equals(changed.LocalPath, module.FilePath))
                {
                    Say(Strings.DesignerCannotOpenCode(shown.Name));
                    return;
                }

                var edits = changes.Values.Single();
                // What was typed since the server was asked isn't in what it answers.
                if (await modules.TextAsync(module) != held)
                {
                    Say(Strings.DesignerCodeChanged);
                    return;
                }

                if (saved)
                {
                    // The server doesn't say whether it read the file or HexIDE's window.
                    FileChange[] made = [new(module.FilePath, bytes, EditModule(module.FilePath, bytes, edits, held, null))];
                    if (!await WriteAsync(made, token))
                    {
                        Say(Strings.DesignerCodeChanged);
                        return;
                    }

                    history.Did(made);
                    // HexIDE opens the module again for the server, which counts its versions from the start.
                    typedInto = null;
                    if (!await HasRereadAsync([module.FilePath], listed: 1))
                    {
                        Say(Strings.DesignerCodeNotShown(shown.Name));
                        return;
                    }
                }
                else
                {
                    if (!await TypeAsync(module, held, edits))
                    {
                        return;
                    }

                    typedInto = handler.Version is { } before ? (module.FilePath, before) : null;
                    unsaved = true;
                }
            }

            if (handler.Position is { } position)
            {
                var shownCode = await NavigateAsync(module, position.Line + 1, position.Character + 1);
                Say(!shownCode ? Strings.DesignerCannotOpenCode(shown.Name) : unsaved ? Strings.DesignerCodeUnsaved(module.FileName) : string.Empty);
            }

            Changed?.Invoke();
            await ReadEventsAsync(token);
        });

    // The bytes of a saved module with the server's edits made. The server counted their places in its own text of the module: where that may not be
    // the file's, nothing is changed. The text HexIDE holds is given when the server may have read that one, and the old name for a rename.
    private static byte[] EditModule(string path, byte[] bytes, IReadOnlyList<RefactorTextEdit> edits, string? held, string? oldName)
    {
        try
        {
            var file = ProjectText.From(path, bytes);
            // A module's first procedure goes after its last line, whose column an accent makes longer in HexIDE's reading than in the file's.
            if (held is not null && oldName is null && edits is [var only] && file.AtEndOfCode(held, only) is { } atEnd)
            {
                return file.With([atEnd]).Bytes;
            }

            if (edits.All(edit => (held is null || file.IsSamePlaceIn(held, edit))
                && (oldName is null || edit.Range.Start == edit.Range.End || file.ReplacedBy(edit).Contains(oldName, StringComparison.OrdinalIgnoreCase))))
            {
                return file.With(edits).Bytes;
            }
        }
        catch (ArgumentOutOfRangeException)
        {
            // A place the text hasn't.
        }
        catch (Exception ex) when (ex is DecoderFallbackException or EncoderFallbackException)
        {
            throw new RefusedException(Strings.DesignerCannotEncode(Path.GetFileName(path)));
        }

        throw new RefusedException(Strings.DesignerTextDiffers(Path.GetFileName(path)));
    }

    // Types a procedure into a module that has unsaved changes. Nothing that was typed is replaced: the edits may only add.
    private async Task<bool> TypeAsync(AddinFileInfo module, string held, IReadOnlyList<RefactorTextEdit> edits)
    {
        static string Ink(string text) => string.Concat(text.Where(character => !char.IsWhiteSpace(character)));
        if (Ink(RefactorTextEdit.Apply(held, [.. edits.Select(edit => new RefactorTextEdit { Range = edit.Range, NewText = string.Empty })])) != Ink(held))
        {
            Say(Strings.DesignerCodeChanged);
            return false;
        }

        // HexIDE counts lines and columns from 1.
        var applied = await host.Editor.TryApplyEdits(module.FileName, [.. edits.Select(edit => new AddinTextEdit(
            edit.Range.Start.Line + 1, edit.Range.Start.Character + 1, edit.Range.End.Line + 1, edit.Range.End.Character + 1, edit.NewText))],
            module.Project);
        // HexIDE may answer while it holds its dispatcher's lock: the rest is a job of its own.
        await Task.Yield();
        if (!applied.Succeeded)
        {
            Say(Strings.DesignerCannotOpenCode(module.FileName));
        }

        return applied.Succeeded;
    }

    private async Task<bool> NavigateAsync(AddinFileInfo module, int line, int column)
    {
        var reached = (await host.Editor.TryNavigateTo(module.FileName, line, column, module.Project)).Succeeded;
        await Task.Yield();
        return reached;
    }

    // The modules at these paths, in whichever open project has them.
    private List<AddinFileInfo> Listed(IReadOnlyCollection<string> paths) =>
        [.. host.Project.GetProjects().SelectMany(project => project.Files).Where(file => paths.Contains(file.FilePath, WorkspacePaths.Comparer))];

    // The names of the modules at these paths whose text HexIDE holds isn't their file's, in whichever open project has them.
    private async Task<IReadOnlyList<string>> UnsavedAsync(IReadOnlyCollection<string> paths)
    {
        var unsaved = new List<string>();
        foreach (var file in Listed(paths))
        {
            if (!await modules.IsSavedAsync(file) && !unsaved.Contains(file.FileName))
            {
                unsaved.Add(file.FileName);
            }
        }

        return unsaved;
    }

    /// <summary>
    /// Renames a control, or the form, with everything that names it, and saves every file the rename changes; whether it was. No module of the
    /// project may have unsaved changes: the rename writes over the files it changes.
    /// </summary>
    /// <param name="control">The control; null for the form.</param>
    /// <param name="newName">Its new name.</param>
    public Task<bool> RenameAsync(DesignerControlName? control, string newName)
    {
        var shown = Form;
        return ChangeAsync(async (server, current, token) =>
        {
            var open = host.Project.GetProjects();
            if (open.FirstOrDefault(project => project.Files.Any(file => WorkspacePaths.Comparer.Equals(file.FilePath, shown!.ModulePath)))
                is not { } project)
            {
                throw new RefusedException(Strings.DesignerNoForm);
            }

            if (await modules.UnsavedAsync(project, open) is { Count: > 0 } unsaved)
            {
                throw new RefusedException(Strings.DesignerSaveFirst(string.Join(", ", unsaved)));
            }

            // As the server is asked: a file that changes meanwhile isn't written.
            var before = await Task.Run(() => project.Files.Select(file => file.FilePath).Distinct(WorkspacePaths.Comparer)
                .ToDictionary(path => path, files.Read, WorkspacePaths.Comparer), token);
            var renamed = control is null ? null : Current(control);
            var answer = await server.DesignerRenameAsync(
                new DesignerRenameParams { Uri = new Uri(current.Path), Text = current.Text, Control = renamed, NewName = newName }, token);
            if (answer.Problem is { } problem)
            {
                throw new RefusedException(problem);
            }

            var made = new Dictionary<string, FileChange>(WorkspacePaths.Comparer);
            foreach (var change in answer.Edit?.DocumentChanges ?? [])
            {
                // HexIDE has no edit that renames a file.
                if (change.Kind is not null || change.TextDocument?.Uri is not { } uri || change.Edits is not { } edits)
                {
                    throw new RefusedException(Strings.DesignerCannotRenameFiles);
                }

                var path = uri.LocalPath;
                var drawn = IsDocument(path);
                var held = made.TryGetValue(path, out var earlier) ? earlier.After!
                    : drawn ? current.Bytes
                    : before.TryGetValue(path, out var bytes) ? bytes
                    : throw new RefusedException(Strings.DesignerCannotChange(Path.GetFileName(path)));
                byte[] after;
                if (drawn)
                {
                    after = ProjectText.From(path, held).With(edits).Bytes;
                }
                else
                {
                    // A version means a window is open on the module: the server has the text HexIDE sent it.
                    var sent = change.TextDocument.Version is null ? null
                        : await modules.TextAsync(project.Files.First(file => WorkspacePaths.Comparer.Equals(file.FilePath, path)))
                            ?? throw new RefusedException(Strings.DesignerCodeChanged);
                    after = EditModule(path, held, edits, sent, renamed?.Name);
                }

                made[path] = new FileChange(path, earlier?.Before ?? held, after);
            }

            // Typed while the server was asked.
            if (await modules.UnsavedAsync(project, host.Project.GetProjects()) is { Count: > 0 })
            {
                throw new RefusedException(Strings.DesignerCodeChanged);
            }

            FileChange[] written = [.. made.Values];
            return written.Length == 0
                ? null
                : new Change(written, answer.Select is { } select ? [select] : [], () =>
                {
                    history.Did(written);
                    if (renamed is not null && answer.Select is { } now)
                    {
                        Renamed(renamed, now);
                    }
                });
        });
    }

    /// <summary>
    /// Undoes this window's last action.
    /// </summary>
    public Task UndoAsync() => ChangeAsync(async (server, _, _) => history.CanUndo
        ? await ReplayAsync(server, history.Earlier, [.. history.Earlier.Select(change => change.Reversed)], history.Undid, history.ForgetEarlier)
        : null);

    /// <summary>
    /// Does the last undone action again.
    /// </summary>
    public Task RedoAsync() => ChangeAsync(async (server, _, _) => history.CanRedo
        ? await ReplayAsync(server, history.Later, history.Later, history.Redid, history.ForgetLater)
        : null);

    // An action of the history, taken back or done again, while the files are still what it left.
    private async Task<Change?> ReplayAsync(RDCorePlatformClient server, IReadOnlyList<FileChange> action, IReadOnlyList<FileChange> writes,
        Action replayed, Action forget)
    {
        var code = action.Select(change => change.Path).Where(path => !IsDocument(path)).ToList();
        if ((await UnsavedAsync(code)).Count > 0 || !await Task.Run(() => FileChanges.StillHold(files, writes)))
        {
            // The code is the user's now. An action that changed the form too has nothing earlier that applies to it.
            if (action.Any(change => IsDocument(change.Path)))
            {
                history.Clear();
            }
            else
            {
                forget();
            }

            throw new RefusedException(Strings.DesignerCannotUndo);
        }

        var deleted = writes.Where(change => change.After is null).Select(change => change.Path).ToList();
        var shown = Form!;
        return new Change(writes, null, replayed) { Deleted = deleted.Count == 0 ? null : () => ForgetFormAsync(server, shown, deleted) };
    }
}
