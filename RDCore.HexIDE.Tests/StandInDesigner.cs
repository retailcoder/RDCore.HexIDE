using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using HexIDE.Addins;
using RDCore.HexIDE.Server;
using RDCore.SDK.Client;
using RDCore.SDK.Model.Source;
using RDCore.SDK.Platform.Protocol;
using StreamJsonRpc;

namespace RDCore.HexIDE.Tests;

/// <summary>
/// A language server that answers the form designer's requests as the add-in's connection reaches it, for documents of one element to a line:
/// <c>&lt;Button Name="a" Left="8" Top="8" Width="80" Height="24" In="fra" /&gt;</c>, <c>In</c> naming the control it is in.
/// </summary>
internal sealed partial class StandInDesigner : IAddinServerConnection
{
    /// <summary>
    /// Whether it answers the toolbox and the edits, or only shows forms.
    /// </summary>
    public bool Edits { get; set; } = true;

    /// <summary>
    /// What it answers a method with instead, thrown.
    /// </summary>
    public Dictionary<string, Exception> Failures { get; } = [];

    /// <summary>
    /// Why it can't draw the form.
    /// </summary>
    public string? Problem { get; set; }

    /// <summary>
    /// The picture of every answer; null for another one each time.
    /// </summary>
    public byte[]? Png { get; set; }

    /// <summary>
    /// What happens as a picture is asked for.
    /// </summary>
    public Action Showing { get; set; } = () => { };

    /// <summary>
    /// Why it refuses an action.
    /// </summary>
    public string? Refusal { get; set; }

    /// <summary>
    /// Whether the form has what an action asks for already.
    /// </summary>
    public bool ChangesNothing { get; set; }

    /// <summary>
    /// What it waits for before it answers an edit.
    /// </summary>
    public Task EditsGoOn { get; set; } = Task.CompletedTask;

    /// <summary>
    /// What it waits for before it answers where a procedure is.
    /// </summary>
    public Task HandlersGoOn { get; set; } = Task.CompletedTask;

    /// <summary>
    /// What it waits for before it answers a picture.
    /// </summary>
    public Task ShowsGoOn { get; set; } = Task.CompletedTask;

    /// <summary>
    /// What it waits for before it answers a selection's properties.
    /// </summary>
    public Task PropertiesGoOn { get; set; } = Task.CompletedTask;

    /// <summary>
    /// What it waits for before it answers a rename.
    /// </summary>
    public Task RenamesGoOn { get; set; } = Task.CompletedTask;

    /// <summary>
    /// Whether it reaches the code: the events, the procedures and rename.
    /// </summary>
    public bool Code { get; set; } = true;

    /// <summary>
    /// Whether it makes new forms: the designer's version 3.
    /// </summary>
    public bool Forms { get; set; } = true;

    /// <summary>
    /// The names it refuses a new form, each with why.
    /// </summary>
    public Dictionary<string, string> Taken { get; } = [];

    /// <summary>
    /// The text of a new form's module.
    /// </summary>
    public string ModuleText { get; set; } = "Attribute VB_Name = \"Form1\"\r\n";

    /// <summary>
    /// Why it can't list the files it is told of.
    /// </summary>
    public string? FilesProblem { get; set; }

    public List<DesignerNewFormParams> NewForms { get; } = [];

    public List<DesignerFilesParams> FilesReported { get; } = [];

    public DesignerHandlerResult Handler { get; set; } = new();

    /// <summary>
    /// The events of whatever it is asked about.
    /// </summary>
    public IReadOnlyList<DesignerEvent> Events { get; set; } = [];

    /// <summary>
    /// How far the inside of a frame is from its left side; from its top, twice as far.
    /// </summary>
    public double Border { get; set; }

    /// <summary>
    /// The properties of whatever it is asked about; null for a caption that names the controls asked about.
    /// </summary>
    public IReadOnlyList<DesignerProperty>? Properties { get; set; }

    /// <summary>
    /// What it answers a rename with.
    /// </summary>
    public DesignerRenameResult Rename { get; set; } = new();

    /// <summary>
    /// What happens while it works out a procedure or a rename.
    /// </summary>
    public Action Meanwhile { get; set; } = () => { };

    public List<DesignerHandlerParams> HandlersAsked { get; } = [];

    public List<DesignerEventsParams> EventsAsked { get; } = [];

    public List<DesignerRenameParams> Renames { get; } = [];

    /// <summary>
    /// The tab order and whether the Tab key stops, by control.
    /// </summary>
    public Dictionary<string, (int Index, bool Stops)> Stops { get; set; } = [];

    public List<DesignerShowParams> Shown { get; } = [];

    public List<DesignerPropertiesParams> Asked { get; } = [];

    public List<DesignerEditParams> Edited { get; } = [];

    /// <summary>
    /// What a request ends with when the server lacks its method: only a connection makes one.
    /// </summary>
    /// <param name="method">The method.</param>
    public static async Task<Exception> UnknownAsync(string method)
    {
        var (near, far) = Nerdbank.Streams.FullDuplexStream.CreatePair();
        using var client = JsonRpc.Attach(near);
        using var empty = JsonRpc.Attach(far, new object());
        return await Assert.ThrowsExactlyAsync<RemoteMethodNotFoundException>(() => client.InvokeAsync(method));
    }

    public string Id => RDCoreServer.Id;

    public bool IsRunning => true;

    public async Task<JsonElement?> RequestAsync(string method, JsonElement? parameters = null, TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        if (Failures.TryGetValue(method, out var failure))
        {
            throw failure;
        }

        switch (method)
        {
            case RDCorePlatformProtocol.DesignerShow:
                Shown.Add(Read<DesignerShowParams>(parameters));
                var shown = Show(Shown[^1]);
                Showing();
                await ShowsGoOn.WaitAsync(cancellationToken);
                return Write(shown);
            case RDCorePlatformProtocol.DesignerProperties:
                Asked.Add(Read<DesignerPropertiesParams>(parameters));
                await PropertiesGoOn.WaitAsync(cancellationToken);
                var listed = Properties ?? [new DesignerProperty { Name = "Caption", Value = string.Join("+", Asked[^1].Controls.Select(control => control.Name)) }];
                return Write(new DesignerPropertiesResult { Properties = [.. listed.Select(property => KnownTo(Asked[^1].DesignerVersion, property))] });
            case RDCorePlatformProtocol.DesignerToolbox when Edits:
                Assert.IsNotNull(parameters, "the server refuses a request without parameters");
                return Write(new DesignerToolboxResult { Classes = [new DesignerClass { ClassName = "Button", Label = "Button", Width = 80, Height = 24 }] });
            case RDCorePlatformProtocol.DesignerEdit when Edits:
                Edited.Add(Read<DesignerEditParams>(parameters));
                var edit = Edited[^1];
                await EditsGoOn.WaitAsync(cancellationToken);
                return Write(Refusal is { } refusal ? new DesignerEditResult { Problem = refusal } : ChangesNothing ? new DesignerEditResult() : Edit(edit));
            case RDCorePlatformProtocol.DesignerHandler when Edits && Code:
                HandlersAsked.Add(Read<DesignerHandlerParams>(parameters));
                await HandlersGoOn.WaitAsync(cancellationToken);
                Meanwhile();
                return Write(Handler);
            case RDCorePlatformProtocol.DesignerEvents when Code:
                EventsAsked.Add(Read<DesignerEventsParams>(parameters));
                return Write(new DesignerEventsResult { Events = Events });
            case RDCorePlatformProtocol.DesignerRename when Code:
                Renames.Add(Read<DesignerRenameParams>(parameters));
                await RenamesGoOn.WaitAsync(cancellationToken);
                Meanwhile();
                return Write(Rename);
            case RDCorePlatformProtocol.DesignerNewForm when Forms:
                NewForms.Add(Read<DesignerNewFormParams>(parameters));
                return Write(NewForm(NewForms[^1]));
            case RDCorePlatformProtocol.DesignerFiles when Forms:
                FilesReported.Add(Read<DesignerFilesParams>(parameters));
                return Write(new DesignerFilesResult { Problem = FilesProblem });
            default:
                throw await UnknownAsync(method);
        }
    }

    // As the server answers a view of an earlier version: a value that can be typed is a text, and a collection is only shown.
    private static DesignerProperty KnownTo(int version, DesignerProperty property) =>
        version >= DesignerServerCapability.Format ? property : property.Editor switch
        {
            DesignerEditor.Sides or DesignerEditor.Picture => property with { Editor = DesignerEditor.Text, Choices = [] },
            DesignerEditor.Items => property with { Editor = DesignerEditor.None, IsReadOnly = true, Items = null },
            _ => property,
        };

    private DesignerNewFormResult NewForm(DesignerNewFormParams request)
    {
        if (request.Name is not { } name)
        {
            return new DesignerNewFormResult { Name = "Form1" };
        }

        if (Taken.TryGetValue(name, out var why))
        {
            return new DesignerNewFormResult { Name = name, Problem = why };
        }

        // The files' addresses are made as the server makes them.
        var folder = new Uri(request.Folder!.OriginalString.TrimEnd('/') + "/");
        var document = new Uri(folder, $"{name}.xaml");
        return new DesignerNewFormResult
        {
            Name = name,
            Files =
            [
                new DesignerNewFile { Uri = new Uri(folder, $"{name}.rdform"), Text = ModuleText },
                new DesignerNewFile { Uri = document, Text = "<!-- new -->\n" },
            ],
            Open = document,
        };
    }

    private DesignerShowResult Show(DesignerShowParams request) => Problem is { } problem
        ? new DesignerShowResult { Problem = problem }
        : new DesignerShowResult
        {
            Picture = new DesignerPicture { Width = 400, Height = 300, Scale = request.Scale, Png = Png ?? [(byte)Shown.Count] },
            Controls =
            [
                new DesignerControl
                {
                    ClassName = "Form",
                    Bounds = new DesignerBounds { Width = 400, Height = 300 },
                    Inside = new DesignerPoint(),
                    IsShown = true,
                    IsContainer = true,
                    CanResize = true,
                },
                .. Element().Matches(request.Text).Select(ControlOf).Select(Bordered).Select(control => Stops.TryGetValue(control.Control!.Name, out var stop)
                    ? control with { TabIndex = stop.Index, IsTabStop = stop.Stops }
                    : control),
            ],
        };

    private DesignerControl Bordered(DesignerControl control) => control.IsContainer
        ? control with { Inside = new DesignerPoint { Left = control.Bounds.Left + Border, Top = control.Bounds.Top + 2 * Border } }
        : control;

    private static DesignerControl ControlOf(Match element) => new()
    {
        Control = new DesignerControlName { Name = element.Groups["name"].Value },
        ClassName = element.Groups["class"].Value,
        Parent = element.Groups["in"].Success ? new DesignerControlName { Name = element.Groups["in"].Value } : null,
        Bounds = new DesignerBounds { Left = Number(element, "left"), Top = Number(element, "top"), Width = Number(element, "width"), Height = Number(element, "height") },
        IsShown = true,
        IsContainer = element.Groups["class"].Value is "Frame",
        CanMove = true,
        CanResize = true,
    };

    private static double Number(Match element, string name) => double.Parse(element.Groups[name].Value, CultureInfo.InvariantCulture);

    private static DesignerEditResult Edit(DesignerEditParams request)
    {
        var lines = request.Text.Split('\n');
        SourceRange LineOf(DesignerControlName control)
        {
            var line = Array.FindIndex(lines, line => line.Contains($"Name=\"{control.Name}\"", StringComparison.Ordinal));
            return new SourceRange(line, 0, line + 1, 0);
        }

        static string Element(string name, double left, double top, double width, double height) =>
            FormattableString.Invariant($"<Button Name=\"{name}\" Left=\"{left}\" Top=\"{top}\" Width=\"{width}\" Height=\"{height}\" />\n");
        var action = request.Action;
        return action.Kind switch
        {
            DesignerActionKind.Place => new DesignerEditResult
            {
                Edits = [.. action.Moves.Select(move => new RefactorTextEdit
                {
                    Range = LineOf(move.Control!),
                    NewText = Element(move.Control!.Name, move.Left, move.Top, move.Width, move.Height),
                })],
                Select = [.. action.Moves.Select(move => move.Control!)],
            },
            DesignerActionKind.Add => new DesignerEditResult
            {
                Edits = [new RefactorTextEdit { NewText = Element("added", action.Left, action.Top, action.Width ?? 80, action.Height ?? 24) }],
                Select = [new DesignerControlName { Name = "added" }],
            },
            DesignerActionKind.Delete => new DesignerEditResult
            {
                Edits = [.. action.Controls.Select(control => new RefactorTextEdit { Range = LineOf(control) })],
            },
            _ => new DesignerEditResult
            {
                Edits = [new RefactorTextEdit { NewText = $"<!-- {action.Property}={action.Value} -->\n" }],
                Select = action.Controls,
            },
        };
    }

    [GeneratedRegex("""<(?<class>\w+) Name="(?<name>\w+)" Left="(?<left>[^"]+)" Top="(?<top>[^"]+)" Width="(?<width>[^"]+)" Height="(?<height>[^"]+)"( In="(?<in>\w+)")? />""")]
    private static partial Regex Element();

    private static T Read<T>(JsonElement? parameters) => parameters!.Value.Deserialize<T>(RDCorePlatformJson.Options)!;

    private static JsonElement Write<T>(T value) => JsonSerializer.SerializeToElement(value, RDCorePlatformJson.Options);

    public Task NotifyAsync(string method, JsonElement? parameters = null, CancellationToken cancellationToken = default) => Task.CompletedTask;

    public JsonElement? GetSettings() => null;

    public Task SetSettingsAsync(JsonElement settings, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task<global::HexIDE.Lsp.Messages.ApplyWorkspaceEditResult> ApplyEditAsync(global::HexIDE.Lsp.Messages.WorkspaceEdit edit,
        CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<bool> StartRenameAsync(string uri, global::HexIDE.Lsp.Messages.Position position, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<bool> GoToLocationAsync(string uri, global::HexIDE.Lsp.Messages.Range range, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task ShowReferencesAsync(IReadOnlyList<global::HexIDE.Lsp.Messages.Location> locations, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public void Dispose()
    {
    }
}
