using System.Text;
using Avalonia.Media;
using Avalonia.Threading;
using System.Reflection;
using Avalonia.Interactivity;
using Avalonia.Automation;
using System.Collections.Concurrent;
using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.LogicalTree;
using HexIDE.Addins;
using HexIDE.IDE;
using NSubstitute;
using RDCore.HexIDE.Designer;
using RDCore.HexIDE.Projects;
using RDCore.HexIDE.Resources;
using RDCore.HexIDE.Server;
using RDCore.SDK.Client;
using RDCore.SDK.Model.Source;
using RDCore.SDK.Platform.Protocol;

namespace RDCore.HexIDE.Tests;

/// <summary>
/// The form designer over a language server that answers its requests from the text it is sent (<see cref="StandInDesigner"/>), with the
/// forms' files in memory.
/// </summary>
[TestClass]
public sealed class FormDesignerTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "Work");
    private static readonly string Module = Path.Combine(Root, "Boats.rdform");
    private static readonly string Document = Path.Combine(Root, "Boats.xaml");
    private static readonly string OtherModule = Path.Combine(Root, "Crew.rdform");
    private static readonly string OtherDocument = Path.Combine(Root, "Crew.xaml");
    private const string Boats = "<Button Name=\"ok\" Left=\"8\" Top=\"8\" Width=\"80\" Height=\"24\" />\n"
        + "<Frame Name=\"fra\" Left=\"100\" Top=\"40\" Width=\"200\" Height=\"100\" />\n"
        + "<Button Name=\"inner\" Left=\"110\" Top=\"60\" Width=\"80\" Height=\"24\" In=\"fra\" />\n";

    private readonly StandInDesigner server = new();
    private readonly IHexIdeHost host = Substitute.For<IHexIdeHost>();
    private readonly MemoryFiles files = new();
    private readonly FormDesignerViewModel designer;
    private readonly List<string> reloaded = [];
    private int refreshed;
    private RDCorePlatformClient? client;
    private readonly AddinProjectInfo project = new("Work", Path.Combine(Root, ".rdproj"),
    [
        new AddinFileInfo("Main", Path.Combine(Root, "Main.bas"), AddinDocumentKind.Module, "Work"),
        new AddinFileInfo("Boats", Module, AddinDocumentKind.Module, "Work"),
        new AddinFileInfo("Crew", OtherModule, AddinDocumentKind.Module, "Work"),
    ]);

    // The modules' files, and HexIDE: the text its windows hold where it isn't the file's.
    private const string Code = "Option Explicit\r\n\r\nPrivate Sub Form_Load()\r\nEnd Sub\r\n";
    private readonly Dictionary<string, string> typed = [];

    private void Editor()
    {
        foreach (var module in new[] { "Main", "Boats", "Crew" })
        {
            files.Put(ModulePath(module), Code);
        }

        host.Editor.TryGetDocument(Arg.Any<string>(), Arg.Any<string?>()).Returns(call =>
        {
            var name = call.ArgAt<string>(0);
            return new AddinDocumentResult(new AddinDocument(name, ModulePath(name), Held(name), AddinDocumentKind.Module, "Work"));
        });
        host.Editor.TryNavigateTo(Arg.Any<string>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<string?>()).Returns(new AddinEditResult(true));
        host.Editor.TryApplyEdits(Arg.Any<string>(), Arg.Any<IReadOnlyList<AddinTextEdit>>(), Arg.Any<string?>()).Returns(new AddinEditResult(true));
    }

    private static string ModulePath(string name) => Path.Combine(Root, name == "Main" ? "Main.bas" : $"{name}.rdform");

    private string Held(string name) => typed.TryGetValue(name, out var text) ? text : Vb6TextFile.ReadDocument(files.Bytes(ModulePath(name))).Text;

    // What HexIDE does once it is told to read modules again, and while the designer waits for that.
    private Action rereads = () => { };
    private Func<Task> waits = () => Task.CompletedTask;

    private void Listed(bool boats) => host.Project.GetProjects().Returns([project with
    {
        Files = [.. project.Files.Where(file => boats || file.FileName != "Boats")],
    }]);

    public FormDesignerTests()
    {
        var channel = new ConnectionChannel();
        channel.Connect(server);
        client = new RDCorePlatformClient(channel);
        files.Put(Document, Boats);
        files.Put(OtherDocument, "<Button Name=\"crew\" Left=\"0\" Top=\"0\" Width=\"80\" Height=\"24\" />\n");
        Listed(boats: true);
        Editor();
        Front(null);
        designer = new FormDesignerViewModel(host, () => client, files, paths =>
        {
            reloaded.AddRange(paths);
            rereads();
        }, _ => waits(), () => refreshed++);
    }

    private void Front(string? path) => host.Editor.GetActiveDocument()
        .Returns(path is null ? null : new AddinDocument(Path.GetFileNameWithoutExtension(path), path, "", AddinDocumentKind.Module, "Work"));

    private DesignerControl Control(string name) => designer.Controls.Single(control => control.Control?.Name == name);

    [TestMethod]
    public async Task The_form_whose_code_is_in_front_is_shown_with_its_controls_and_its_own_properties()
    {
        Front(OtherModule);

        await designer.OpenAsync();

        Assert.AreEqual("Crew", designer.Form?.Name);
        CollectionAssert.AreEqual(new[] { "Boats", "Crew" }, designer.Forms.Select(form => form.Name).ToArray());
        CollectionAssert.AreEqual(new string?[] { null, "crew" }, designer.Controls.Select(control => control.Control?.Name).ToArray());
        Assert.IsNotNull(designer.Picture);
        Assert.AreEqual(new Uri(OtherDocument), server.Shown.Single().Uri);
        Assert.IsEmpty(server.Asked[^1].Controls);
        Assert.AreEqual("", designer.Status);
    }

    [TestMethod]
    public async Task Another_form_s_code_that_comes_to_the_front_is_followed_once_and_a_form_picked_after_that_stays()
    {
        Front(Module);
        await designer.OpenAsync();

        Front(OtherModule);
        await designer.LookAsync();
        Assert.AreEqual("Crew", designer.Form?.Name);

        await designer.ShowAsync(designer.Forms[0]);
        await designer.LookAsync();
        Assert.AreEqual("Boats", designer.Form?.Name);
    }

    [TestMethod]
    public async Task The_form_is_drawn_again_when_its_file_changes_and_only_then()
    {
        await designer.OpenAsync();
        await designer.SelectAsync([Control("ok")]);
        await designer.LookAsync();
        Assert.HasCount(1, server.Shown);

        files.Put(Document, Boats.Replace("Left=\"8\"", "Left=\"16\""));
        await designer.LookAsync();

        Assert.HasCount(2, server.Shown);
        Assert.AreEqual(16, Control("ok").Bounds.Left);
        Assert.AreEqual(16, designer.Selected.Single().Bounds.Left);
    }

    [TestMethod]
    public async Task A_form_that_can_t_be_drawn_says_why_and_keeps_its_last_picture()
    {
        await designer.OpenAsync();
        var picture = designer.Picture;
        server.Problem = "an element isn't closed";

        files.Put(Document, "<Button");
        await designer.LookAsync();

        Assert.AreEqual("an element isn't closed", designer.Status);
        Assert.AreSame(picture, designer.Picture);
    }

    [TestMethod]
    public async Task A_click_selects_the_control_on_top_and_one_that_adds_puts_it_in_the_selection_or_takes_it_out()
    {
        await designer.OpenAsync();
        string[] After(Point at, bool adds) => [.. designer.SelectionAfterClick(at, adds).Select(control => control.Control!.Name)];

        CollectionAssert.AreEqual(new[] { "inner" }, After(new Point(120, 70), adds: false));
        CollectionAssert.AreEqual(new[] { "fra" }, After(new Point(290, 130), adds: false));
        Assert.IsEmpty(After(new Point(5, 290), adds: false));

        await designer.SelectAsync([Control("ok")]);
        CollectionAssert.AreEqual(new[] { "ok", "inner" }, After(new Point(120, 70), adds: true));
        Assert.IsEmpty(After(new Point(10, 10), adds: true));
        CollectionAssert.AreEqual(new[] { "ok" }, After(new Point(5, 290), adds: true));
    }

    [TestMethod]
    public async Task The_page_picked_is_asked_for_and_kept_when_the_form_is_drawn_again()
    {
        await designer.OpenAsync();
        await designer.SelectPageAsync(Control("fra"), 2);
        files.Put(Document, Boats + "\n");
        await designer.LookAsync();

        Assert.AreEqual(("fra", 2), (server.Shown[1].Pages.Single().Control?.Name, server.Shown[1].Pages.Single().Page));
        Assert.HasCount(1, server.Shown[2].Pages);
    }

    [TestMethod]
    // Avalonia registers its controls' properties as they are first made, which two threads can't do at once.
    [DoNotParallelize]
    public async Task Every_property_s_row_and_what_is_in_it_have_one_height()
    {
        server.Properties =
        [
            new DesignerProperty { Name = "Caption", Editor = DesignerEditor.Text, IsDefault = false },
            new DesignerProperty { Name = "Visible", Editor = DesignerEditor.Choice, Choices = [new DesignerChoice { Value = "1", Label = "Yes" }] },
            new DesignerProperty { Name = "BackColor", Editor = DesignerEditor.Color, Value = "#C0FFC0", Choices = [new DesignerChoice { Value = "Window", Label = "Window" }] },
            new DesignerProperty { Name = "Enabled", Editor = DesignerEditor.YesNo, Value = "True" },
            new DesignerProperty { Name = "Icon", Editor = DesignerEditor.None },
        ];
        await designer.OpenAsync();
        // The window itself needs a platform for its pointer: the property list is made apart.
        var list = new PropertyList(designer, null);
        list.Update();

        var heights = list.GetLogicalDescendants().OfType<Control>().Where(control => control is Grid { Tag: string } or ComboBox or TextBox or Button)
            // Text can't be measured without a platform.
            .Select(control => (Kind: control is Grid { Tag: string } ? nameof(Grid) : control.GetType().Name, Height: control.MinHeight))
            .ToList();

        CollectionAssert.IsSubsetOf(new[] { "Grid", "ComboBox", "Button", "TextBox", "CheckBox" }, heights.Select(one => one.Kind).Distinct().ToArray());
        Assert.IsEmpty(heights.Where(one => one.Height != ControlSize.Row), string.Join(", ", heights));
    }


    [TestMethod]
    public async Task The_toolbox_stays_while_another_form_opens()
    {
        await designer.OpenAsync();
        var shows = new List<bool>();
        designer.Changed += () => shows.Add(designer.ShowsToolbox);

        await designer.ShowAsync(designer.Forms[1]);

        Assert.IsNotEmpty(shows);
        CollectionAssert.DoesNotContain(shows, false);
    }

    [TestMethod]
    public async Task A_server_without_the_designer_is_too_old_and_one_that_only_shows_forms_changes_nothing()
    {
        server.Edits = false;
        await designer.OpenAsync();
        Assert.IsNotNull(designer.Picture);
        Assert.IsFalse(designer.CanEdit);
        await designer.SelectAsync([Control("ok")]);
        await designer.DeleteAsync();
        Assert.AreEqual(Boats, files.Text(Document));

        server.Failures[RDCorePlatformProtocol.DesignerShow] = await StandInDesigner.UnknownAsync(RDCorePlatformProtocol.DesignerShow);
        await designer.ShowAsync(designer.Forms[1]);
        Assert.AreEqual(Strings.DesignerNotSupported, designer.Status);
    }

    [TestMethod]
    public async Task Without_a_server_the_form_s_code_is_opened_which_starts_it_and_the_form_shows_once_it_runs()
    {
        var running = client;
        client = null;
        await designer.OpenAsync();
        Assert.AreEqual(Strings.DesignerNotConnected, designer.Status);
        await host.Editor.Received(1).TryNavigateTo("Boats", 1, 1, "Work");

        client = running;
        await designer.LookAsync();
        Assert.IsNotNull(designer.Picture);
        Assert.AreEqual("", designer.Status);
    }

    [TestMethod]
    public async Task A_form_without_its_document_or_a_project_without_forms_says_so()
    {
        files.Remove(Document);
        await designer.OpenAsync();
        Assert.AreEqual(Strings.DesignerNoDocument, designer.Status);

        host.Project.GetProjects().Returns([]);
        await designer.LookAsync();
        Assert.IsNull(designer.Form);
        Assert.AreEqual(Strings.DesignerNoForm, designer.Status);
    }

    [TestMethod]
    public async Task A_control_shows_where_it_was_put_before_the_server_answers_with_what_is_inside_it_and_is_saved()
    {
        await designer.OpenAsync();
        var goOn = new TaskCompletionSource();
        server.EditsGoOn = goOn.Task;

        var placed = designer.PlaceAsync([(Control("fra"), new Rect(116, 48, 200, 100))]);

        Assert.AreEqual(116, Control("fra").Bounds.Left);
        Assert.AreEqual((126, 68), (Control("inner").Bounds.Left, Control("inner").Bounds.Top));
        Assert.AreEqual(Boats, files.Text(Document));
        goOn.SetResult();
        await placed;
        StringAssert.Contains(files.Text(Document), "Name=\"fra\" Left=\"116\" Top=\"48\"");
        Assert.AreEqual("fra", designer.Selected.Single().Control?.Name);
    }

    [TestMethod]
    public async Task A_file_that_changed_since_it_was_read_is_shown_again_and_never_written_over()
    {
        await designer.OpenAsync();
        await designer.SelectAsync([Control("ok")]);
        var theirs = Boats + "<!-- theirs -->\n";
        files.Put(Document, theirs);

        await designer.DeleteAsync();

        Assert.AreEqual(theirs, files.Text(Document));
        Assert.AreEqual(Strings.DesignerFileChanged("Boats.xaml"), designer.Status);
        Assert.AreEqual(theirs, server.Shown[^1].Text);
        Assert.IsEmpty(server.Edited);
    }

    [TestMethod]
    public async Task A_file_that_changes_while_the_server_works_out_the_edit_is_never_written_over()
    {
        await designer.OpenAsync();
        await designer.SelectAsync([Control("ok")]);
        var goOn = new TaskCompletionSource();
        server.EditsGoOn = goOn.Task;
        var deleted = designer.DeleteAsync();
        while (server.Edited.Count == 0)
        {
            await Task.Yield();
        }

        var theirs = Boats + "<!-- theirs -->\n";
        files.Put(Document, theirs);
        goOn.SetResult();
        await deleted;

        Assert.AreEqual(theirs, files.Text(Document));
        Assert.AreEqual(theirs, server.Shown[^1].Text);
        Assert.IsFalse(designer.CanUndo);
    }

    [TestMethod]
    public async Task Undo_and_redo_save_the_text_of_each_action_and_a_change_by_another_program_ends_them()
    {
        await designer.OpenAsync();
        await designer.AddAsync("Button", new Point(120, 70), null);
        var added = files.Text(Document);
        Assert.AreEqual("added", designer.Selected.Single().Control?.Name);
        Assert.AreEqual("fra", server.Edited[^1].Action.Container?.Name, "the container under the mouse");
        await designer.SetAsync(designer.PropertiesOf, new DesignerProperty { Name = "Caption", Value = "Add" }, "Join");

        await designer.UndoAsync();
        Assert.AreEqual(added, files.Text(Document));
        await designer.UndoAsync();
        Assert.AreEqual(Boats, files.Text(Document));
        Assert.IsFalse(designer.CanUndo);
        await designer.RedoAsync();
        Assert.AreEqual(added, files.Text(Document));
        Assert.IsTrue(designer.CanRedo);

        files.Put(Document, Boats);
        await designer.LookAsync();
        Assert.IsFalse(designer.CanUndo || designer.CanRedo);
    }

    [TestMethod]
    public async Task An_action_the_server_refuses_says_why_and_the_control_goes_back()
    {
        await designer.OpenAsync();
        await designer.PlaceAsync([(Control("ok"), new Rect(40, 8, 80, 24))]);
        server.Refusal = "it's in the way";
        await designer.PlaceAsync([(Control("ok"), new Rect(80, 8, 80, 24))]);
        Assert.AreEqual(40, Control("ok").Bounds.Left);
        Assert.AreEqual("it's in the way", designer.Status);

        server.Failures[RDCorePlatformProtocol.DesignerEdit] = new StreamJsonRpc.RemoteInvocationException("no room", 0, (object?)null);
        await designer.PlaceAsync([(Control("ok"), new Rect(80, 8, 80, 24))]);

        Assert.AreEqual(40, Control("ok").Bounds.Left);
        Assert.AreEqual(Strings.DesignerFailed("no room"), designer.Status);
        StringAssert.Contains(files.Text(Document), "Name=\"ok\" Left=\"40\"");
    }

    [TestMethod]
    public async Task Moves_made_before_the_first_is_saved_are_all_saved_in_order()
    {
        await designer.OpenAsync();
        var goOn = new TaskCompletionSource();
        server.EditsGoOn = goOn.Task;
        var first = designer.PlaceAsync([(Control("ok"), new Rect(16, 8, 80, 24))]);
        var second = designer.PlaceAsync([(Control("ok"), new Rect(24, 8, 80, 24))]);
        Assert.AreEqual(24, Control("ok").Bounds.Left);

        goOn.SetResult();
        await Task.WhenAll(first, second);

        StringAssert.Contains(files.Text(Document), "Name=\"ok\" Left=\"24\"");
        Assert.AreEqual(24, Control("ok").Bounds.Left);
        await designer.UndoAsync();
        StringAssert.Contains(files.Text(Document), "Name=\"ok\" Left=\"16\"");
    }

    [TestMethod]
    public async Task A_move_made_while_the_one_before_is_drawn_stays_where_the_user_put_it()
    {
        await designer.OpenAsync();
        var goOn = new TaskCompletionSource();
        server.ShowsGoOn = goOn.Task;
        var first = designer.PlaceAsync([(Control("ok"), new Rect(16, 8, 80, 24))]);
        while (server.Shown.Count == 1)
        {
            await Task.Yield();
        }

        var edits = new TaskCompletionSource();
        server.EditsGoOn = edits.Task;
        var second = designer.PlaceAsync([(Control("ok"), new Rect(24, 8, 80, 24))]);
        goOn.SetResult();
        await first;
        Assert.AreEqual(24, Control("ok").Bounds.Left);

        edits.SetResult();
        await second;
        StringAssert.Contains(files.Text(Document), "Name=\"ok\" Left=\"24\"");
    }

    [TestMethod]
    public async Task A_control_inside_another_selected_one_isn_t_moved_twice()
    {
        await designer.OpenAsync();
        await designer.SelectAsync([Control("inner"), Control("fra"), Control("ok")]);

        CollectionAssert.AreEqual(new[] { "fra", "ok" }, designer.Movable.Select(control => control.Control?.Name).ToArray());
    }

    // The procedure the server writes after the module's last one, and where the caret goes then.
    private const string Written = "\r\nPrivate Sub ok_Click()\r\n    \r\nEnd Sub\r\n";

    private static DesignerHandlerResult Procedure(string module = "Boats") => new()
    {
        Uri = new Uri(ModulePath(module)),
        Position = new SourcePosition(6, 4),
        Edit = new DesignerWorkspaceEdit
        {
            Changes = new Dictionary<string, IReadOnlyList<RefactorTextEdit>>
            {
                [new Uri(ModulePath(module)).AbsoluteUri] = [new RefactorTextEdit { Range = new SourceRange(4, 0, 4, 0), NewText = Written }],
            },
        },
    };

    [TestMethod]
    public async Task A_procedure_in_a_saved_module_is_written_to_its_file_which_HexIDE_rereads_and_shown_and_Undo_takes_it_out()
    {
        await designer.OpenAsync();
        server.Handler = Procedure();

        await designer.GoToHandlerAsync(Control("ok"), "Change");

        Assert.AreEqual(("ok", "Change"), (server.HandlersAsked.Single().Control?.Name, server.HandlersAsked.Single().Event));
        Assert.AreEqual(Code + Written, files.Text(Module));
        CollectionAssert.AreEqual(new[] { Module }, reloaded);
        await host.Editor.Received(1).TryNavigateTo("Boats", 7, 5, "Work");
        await host.Editor.DidNotReceiveWithAnyArgs().TryApplyEdits(default!, default!, default);
        Assert.AreEqual("", designer.Status);

        await designer.UndoAsync();
        Assert.AreEqual(Code, files.Text(Module));
        Assert.AreEqual(Boats, files.Text(Document));
        await designer.RedoAsync();
        Assert.AreEqual(Code + Written, files.Text(Module));
    }

    // HexIDE drops the module and adds it again on later turns of its UI thread: until then it has the old text, then no module.
    [TestMethod]
    public async Task A_procedure_written_to_a_module_is_shown_once_HexIDE_holds_the_new_text()
    {
        await designer.OpenAsync();
        server.Handler = Procedure();
        rereads = () => typed["Boats"] = Code;
        var looks = 0;
        waits = () =>
        {
            looks++;
            Listed(boats: looks != 1);
            if (looks == 2)
            {
                typed.Clear();
            }

            return Task.CompletedTask;
        };
        List<string> shown = [];
        host.Editor.TryNavigateTo("Boats", 7, 5, "Work").Returns(_ =>
        {
            shown.Add(host.Project.GetProjects()[0].Files.Any(file => file.FileName == "Boats") ? Held("Boats") : "no module");
            return new AddinEditResult(true);
        });

        await designer.GoToHandlerAsync(Control("ok"));

        CollectionAssert.AreEqual(new[] { Code + Written }, shown);
        Assert.AreEqual("", designer.Status);
    }

    [TestMethod]
    public async Task A_look_at_the_projects_while_HexIDE_rereads_the_module_keeps_the_form_and_its_history()
    {
        await designer.OpenAsync();
        server.Handler = Procedure();
        var told = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        rereads = () =>
        {
            Listed(boats: false);
            told.SetResult();
        };
        var goOn = new TaskCompletionSource();
        waits = () => goOn.Task;

        var going = designer.GoToHandlerAsync(Control("ok"));
        await told.Task;
        await designer.LookAsync();

        Assert.AreEqual("Boats", designer.Form?.Name);
        Listed(boats: true);
        goOn.SetResult();
        await going;
        Assert.AreEqual(("Boats", ""), (designer.Form?.Name, designer.Status));
        Assert.IsTrue(designer.CanUndo);
    }

    [TestMethod]
    public async Task A_procedure_HexIDE_never_rereads_is_said_to_be_written_and_can_be_undone()
    {
        await designer.OpenAsync();
        server.Handler = Procedure();
        rereads = () => typed["Boats"] = Code;

        await designer.GoToHandlerAsync(Control("ok"));

        Assert.AreEqual(Code + Written, files.Text(Module));
        await host.Editor.DidNotReceiveWithAnyArgs().TryNavigateTo(default!, default, default, default);
        Assert.AreEqual(Strings.DesignerCodeNotShown("Boats"), designer.Status);
        Assert.IsTrue(designer.CanUndo);
    }

    // UTF-8 without its mark, the last one, is what HexIDE reads otherwise than RDCore.
    private static Encoding EncodingOf(string name) => name switch
    {
        "utf-8 with its mark" => new UTF8Encoding(true),
        "utf-16" => new UnicodeEncoding(bigEndian: false, byteOrderMark: true),
        "windows-1252" => CodePagesEncodingProvider.Instance.GetEncoding(1252)!,
        _ => new UTF8Encoding(false),
    };

    private static byte[] BytesOf(string encoding, string text) => [.. EncodingOf(encoding).GetPreamble(), .. EncodingOf(encoding).GetBytes(text)];

    [TestMethod]
    [DataRow("utf-8")]
    [DataRow("utf-8 with its mark")]
    [DataRow("windows-1252")]
    public async Task A_procedure_is_written_in_the_encoding_the_module_s_file_has(string encoding)
    {
        await designer.OpenAsync();
        const string accents = "' créé\r\n\r\nPrivate Sub Form_Load()\r\nEnd Sub\r\n";
        var procedure = Written.Replace("ok", "été");
        files.Write(Module, BytesOf(encoding, accents));
        var handler = Procedure();
        server.Handler = handler with
        {
            Edit = new DesignerWorkspaceEdit
            {
                Changes = new Dictionary<string, IReadOnlyList<RefactorTextEdit>>
                {
                    [new Uri(Module).AbsoluteUri] = [new RefactorTextEdit { Range = new SourceRange(4, 0, 4, 0), NewText = procedure }],
                },
            },
        };

        await designer.GoToHandlerAsync(Control("ok"));

        CollectionAssert.AreEqual(BytesOf(encoding, accents + procedure), files.Bytes(Module), designer.Status);
    }

    // Without its mark, HexIDE reads the accent as two characters: a window open on the module gives the server a longer last line than the file has.
    [TestMethod]
    [DataRow(false, DisplayName = "the server read the file")]
    [DataRow(true, DisplayName = "the server read HexIDE's window")]
    public async Task A_first_procedure_goes_after_an_accented_last_line_of_a_UTF_8_module_without_a_mark(bool window)
    {
        await designer.OpenAsync();
        const string code = "Option Explicit\r\nPrivate prénom As String";
        files.Write(Module, BytesOf("utf-8", code + "\r\n"));
        var column = (window ? Held("Boats").Split("\r\n")[1] : "Private prénom As String").Length;
        server.Handler = Inserting(new SourcePosition(1, column), "\r\n" + Written);

        await designer.GoToHandlerAsync(Control("ok"));

        CollectionAssert.AreEqual(BytesOf("utf-8", code + "\r\n" + Written + "\r\n"), files.Bytes(Module), designer.Status);
        await host.Editor.Received(1).TryNavigateTo("Boats", 7, 5, "Work");
        Assert.AreEqual("", designer.Status);
    }

    [TestMethod]
    public async Task An_insertion_elsewhere_on_an_accented_last_line_isn_t_moved_to_its_end()
    {
        await designer.OpenAsync();
        var bytes = BytesOf("utf-8", "Option Explicit\r\nPrivate prénom As String");
        files.Write(Module, bytes);
        server.Handler = Inserting(new SourcePosition(1, "Private prénom".Length), "\r\n" + Written);

        await designer.GoToHandlerAsync(Control("ok"));

        CollectionAssert.AreEqual(bytes, files.Bytes(Module));
        Assert.AreEqual(Strings.DesignerTextDiffers("Boats.rdform"), designer.Status);
    }

    private static DesignerHandlerResult Inserting(SourcePosition at, string text) => Procedure() with
    {
        Edit = new DesignerWorkspaceEdit
        {
            Changes = new Dictionary<string, IReadOnlyList<RefactorTextEdit>>
            {
                [new Uri(Module).AbsoluteUri] = [new RefactorTextEdit { Range = new SourceRange(at, at), NewText = text }],
            },
        },
    };

    // HexIDE tells the server of what was typed a moment later: until then the server answers as before. Its answer here is the same each time.
    [TestMethod]
    [DataRow("ok", DisplayName = "the same control again")]
    [DataRow("fra", DisplayName = "another control")]
    public async Task A_procedure_asked_for_before_the_answer_to_the_first_is_typed_once_and_another_control_s_is_said_not_done(string second)
    {
        await designer.OpenAsync();
        typed["Boats"] = Code + "' mine\r\n";
        server.Handler = Procedure();
        var answer = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        server.HandlersGoOn = answer.Task;

        var first = designer.GoToHandlerAsync(Control("ok"));
        var again = designer.GoToHandlerAsync(Control(second));
        var meanwhile = designer.Status;
        answer.SetResult();
        await Task.WhenAll(first, again);

        Assert.HasCount(1, server.HandlersAsked);
        await host.Editor.Received(1).TryApplyEdits("Boats", Arg.Any<IReadOnlyList<AddinTextEdit>>(), "Work");
        var other = second == "ok" ? null : Strings.DesignerCodeBusy(second);
        Assert.AreEqual(other ?? "", meanwhile);
        var unsaved = Strings.DesignerCodeUnsaved("Boats");
        Assert.AreEqual(other is null ? unsaved : $"{unsaved} {other}", designer.Status);

        // Once it is answered, the next is taken again.
        await designer.GoToHandlerAsync(Control(second));
        Assert.HasCount(2, server.HandlersAsked);
    }

    // HexIDE tells the server of the typed procedure a moment later: an answer of the version before it would type the procedure again.
    [TestMethod]
    [DataRow(true, DisplayName = "the server is told while it is waited for")]
    [DataRow(false, DisplayName = "the server isn't told")]
    public async Task An_answer_of_the_module_before_the_procedure_was_typed_isn_t_applied_and_is_asked_for_once_more(bool told)
    {
        await designer.OpenAsync();
        typed["Boats"] = Code + "' mine\r\n";
        server.Handler = Procedure() with { Version = 4 };
        await designer.GoToHandlerAsync(Control("ok"));
        waits = () =>
        {
            if (told)
            {
                server.Handler = server.Handler with { Version = 5, Edit = null };
            }

            return Task.CompletedTask;
        };

        await designer.GoToHandlerAsync(Control("ok"));

        Assert.HasCount(3, server.HandlersAsked);
        await host.Editor.Received(1).TryApplyEdits("Boats", Arg.Any<IReadOnlyList<AddinTextEdit>>(), "Work");
        Assert.AreEqual(told ? "" : Strings.DesignerCodeChanged, designer.Status);

        // The next is taken as it comes: a module opened again has the same numbers again.
        await designer.GoToHandlerAsync(Control("ok"));
        Assert.HasCount(4, server.HandlersAsked);
    }

    [TestMethod]
    public async Task A_module_with_unsaved_changes_gets_the_procedure_typed_in_and_its_file_is_left_alone()
    {
        await designer.OpenAsync();
        typed["Boats"] = Code.Replace("Explicit", "Explicit\r\n' mine");
        server.Handler = Procedure();

        await designer.GoToHandlerAsync(Control("ok"));

        await host.Editor.Received(1).TryApplyEdits("Boats",
            Arg.Is<IReadOnlyList<AddinTextEdit>>(edits => edits.Single() == new AddinTextEdit(5, 1, 5, 1, Written)), "Work");
        Assert.AreEqual(Code, files.Text(Module));
        Assert.IsEmpty(reloaded);
        Assert.AreEqual(Strings.DesignerCodeUnsaved("Boats"), designer.Status);
        Assert.IsFalse(designer.CanUndo, "HexIDE's own undo has it");
    }

    [TestMethod]
    [DataRow(true, DisplayName = "typed while the server was asked")]
    [DataRow(false, DisplayName = "an edit that would replace typed text")]
    public async Task Nothing_typed_is_written_over(bool meanwhile)
    {
        await designer.OpenAsync();
        typed["Boats"] = Code + "' mine\r\n";
        server.Handler = Procedure();
        if (meanwhile)
        {
            server.Meanwhile = () => typed["Boats"] += "' more\r\n";
        }
        else
        {
            var replaces = new RefactorTextEdit { Range = new SourceRange(0, 0, 1, 0), NewText = Written };
            server.Handler = server.Handler with
            {
                Edit = new DesignerWorkspaceEdit
                {
                    Changes = new Dictionary<string, IReadOnlyList<RefactorTextEdit>> { [new Uri(Module).AbsoluteUri] = [replaces] },
                },
            };
        }

        await designer.GoToHandlerAsync(Control("ok"));

        await host.Editor.DidNotReceiveWithAnyArgs().TryApplyEdits(default!, default!, default);
        Assert.AreEqual(Code, files.Text(Module));
        Assert.AreEqual(Strings.DesignerCodeChanged, designer.Status);
    }

    [TestMethod]
    public async Task A_procedure_that_was_edited_since_can_t_be_undone_and_the_form_s_earlier_actions_still_can()
    {
        await designer.OpenAsync();
        await designer.AddAsync("Button", new Point(120, 70), null);
        server.Handler = Procedure();
        await designer.GoToHandlerAsync(Control("ok"));
        files.Put(Module, Code + "' theirs\r\n");

        await designer.UndoAsync();

        Assert.AreEqual(Code + "' theirs\r\n", files.Text(Module));
        Assert.AreEqual(Strings.DesignerCannotUndo, designer.Status);
        await designer.UndoAsync();
        Assert.AreEqual(Boats, files.Text(Document));
    }

    [TestMethod]
    public async Task A_double_click_does_nothing_when_the_server_does_not_know_the_event_procedures()
    {
        server.Code = false;
        await designer.OpenAsync();

        await designer.GoToHandlerAsync(Control("ok"));

        Assert.AreEqual("", designer.Status);
        Assert.IsTrue(designer.CanEdit);
        Assert.IsFalse(designer.CanReachCode);
        Assert.IsEmpty(designer.Events);
        await host.Editor.DidNotReceiveWithAnyArgs().TryNavigateTo(default!, default, default, default);
    }

    [TestMethod]
    public async Task The_events_are_those_of_the_one_control_selected_or_of_the_form_and_several_selected_have_none()
    {
        server.Events = [new DesignerEvent { Name = "Click", IsDefault = true }];
        designer.FollowsCode = true;
        await designer.OpenAsync();
        Assert.IsTrue(designer.CanReachCode);
        Assert.IsNull(server.EventsAsked[^1].Control);

        await designer.SelectAsync([Control("ok")]);
        Assert.AreEqual("ok", server.EventsAsked[^1].Control?.Name);
        Assert.HasCount(1, designer.Events);

        await designer.SelectAsync([Control("ok"), Control("fra")]);
        Assert.IsEmpty(designer.Events);
    }

    [TestMethod]
    public async Task The_events_are_listed_by_name_and_several_controls_ask_to_select_one()
    {
        server.Events = [new DesignerEvent { Name = "Resize" }, new DesignerEvent { Name = "click" }, new DesignerEvent { Name = "Load", IsDefault = true }];
        await designer.OpenAsync();
        CollectionAssert.AreEqual(new[] { "click", "Load", "Resize" }, designer.EventsByName.Select(offered => offered.Name).ToArray());
        Assert.AreEqual("", designer.EventsNote);

        await designer.SelectAsync([Control("ok"), Control("fra")]);

        Assert.AreEqual(Strings.DesignerEventsOfOne, designer.EventsNote);
    }

    [TestMethod]
    public async Task A_server_that_doesn_t_know_the_events_is_said_to_be_too_old_for_them()
    {
        server.Code = false;

        await designer.OpenAsync();

        Assert.AreEqual(Strings.DesignerNotSupported, designer.EventsNote);
    }

    // HexIDE tells the server of what is typed after an add-in can see it: the text has to be found twice.
    [TestMethod]
    public async Task The_events_are_read_again_once_an_edit_of_the_module_has_settled_and_only_while_they_show()
    {
        await designer.OpenAsync();
        Assert.HasCount(1, server.EventsAsked, "once, to learn whether the server knows the events");
        for (var edit = 0; edit < 10; edit++)
        {
            typed["Boats"] = Code + $"' {edit}\r\n";
            await designer.LookAsync();
            await designer.LookAsync();
        }

        await designer.SelectAsync([Control("ok")]);
        await designer.GoToHandlerAsync(Control("ok"));
        await designer.SetPropertyAsync(designer.Form!, designer.PropertiesOf, designer.Properties[0], "a");
        Assert.HasCount(1, server.EventsAsked, "the events don't show");
        Assert.IsTrue(designer.CanReachCode);

        designer.FollowsCode = true;
        Assert.HasCount(2, server.EventsAsked, "they are shown");
        await designer.LookAsync();
        await designer.LookAsync();
        await designer.LookAsync();
        var asked = server.EventsAsked.Count;
        await designer.LookAsync();
        Assert.HasCount(asked, server.EventsAsked, "nothing was typed");

        typed["Boats"] = Code + "' two\r\n";
        await designer.LookAsync();
        Assert.HasCount(asked, server.EventsAsked, "the server may not know of it yet");
        server.Events = [new DesignerEvent { Name = "Click", IsHandled = true }];
        await designer.LookAsync();
        await designer.LookAsync();

        Assert.HasCount(asked + 1, server.EventsAsked);
        Assert.IsTrue(designer.Events.Single().IsHandled);
    }

    [TestMethod]
    public async Task The_properties_keep_the_server_s_order_and_are_listed_once_by_name_too()
    {
        server.Properties = [new DesignerProperty { Name = "Width", Category = "B" }, new DesignerProperty { Name = "back", Category = "A" }, new DesignerProperty { Name = "Left", Category = "B" }];

        await designer.OpenAsync();

        CollectionAssert.AreEqual(new[] { "Width", "back", "Left" }, designer.Properties.Select(property => property.Name).ToArray());
        CollectionAssert.AreEqual(new[] { "back", "Left", "Width" }, designer.PropertiesByName.Select(property => property.Name).ToArray());
    }

    [TestMethod]
    public async Task The_Name_is_listed_first_as_in_VB6_and_is_Name_still()
    {
        server.Properties = [new DesignerProperty { Name = "(Extra)" }, new DesignerProperty { Name = "Width" }, new DesignerProperty { Name = "Name" }, new DesignerProperty { Name = "Back" }];

        await designer.OpenAsync();

        var listed = designer.PropertiesByName;
        CollectionAssert.AreEqual(new[] { "Name", "(Extra)", "Back", "Width" }, listed.Select(property => property.Name).ToArray());
        CollectionAssert.AreEqual(new[] { "(Name)", "(Extra)", "Back", "Width" }, listed.Select(FormDesignerViewModel.LabelOf).ToArray());
    }

    [TestMethod]
    public async Task View_Code_shows_the_form_s_module_where_its_caret_was_last_seen_and_writes_nothing()
    {
        await designer.OpenAsync();
        Front(Module);
        host.Editor.GetSelection().Returns(new AddinSelection("Boats", "", 3, 9, 3, 9, "Work"));
        await designer.LookAsync();
        // the designer's own window is in front now.
        Front(null);

        await designer.ViewCodeAsync();

        await host.Editor.Received(1).TryNavigateTo("Boats", 3, 9, "Work");
        Assert.IsEmpty(server.HandlersAsked);
        Assert.AreEqual(Code, files.Text(Module));
        Assert.AreEqual("", designer.Status);
    }

    [TestMethod]
    public async Task View_Code_says_so_when_the_module_can_t_be_shown()
    {
        await designer.OpenAsync();
        host.Editor.TryNavigateTo("Boats", 1, 1, "Work").Returns(new AddinEditResult(false));

        await designer.ViewCodeAsync();

        Assert.AreEqual(Strings.DesignerCannotOpenCode(designer.Form!.Name), designer.Status);
    }

    [TestMethod]
    public async Task View_Code_shows_the_module_s_start_when_the_line_last_seen_is_gone()
    {
        await designer.OpenAsync();
        Front(Module);
        host.Editor.GetSelection().Returns(new AddinSelection("Boats", "", 30, 1, 30, 1, "Work"));
        await designer.LookAsync();
        host.Editor.TryNavigateTo("Boats", 30, 1, "Work").Returns(new AddinEditResult(false));
        host.Editor.TryNavigateTo("Boats", 1, 1, "Work").Returns(new AddinEditResult(true));

        await designer.ViewCodeAsync();

        await host.Editor.Received(1).TryNavigateTo("Boats", 1, 1, "Work");
        Assert.AreEqual("", designer.Status);
    }

    [TestMethod]
    [DataRow("Boats.rdform", true)]
    [DataRow("Boats.bas", false)]
    [DataRow("Boats.cls", false)]
    [DataRow("Boats.frm", false)]
    [DataRow(null, false)]
    public void View_Designer_is_for_the_code_of_an_RDForms_form_alone(string? file, bool offered)
    {
        Front(file is null ? null : Path.Combine(Root, file));

        Assert.AreEqual(offered, designer.IsFormInFront);
    }

    [TestMethod]
    public async Task View_Designer_shows_the_form_whose_code_is_in_front_and_View_Code_comes_back_to_the_caret_left_there()
    {
        await designer.OpenAsync();
        Front(Module);
        host.Editor.GetSelection().Returns(new AddinSelection("Boats", "", 5, 2, 5, 2, "Work"));

        // the designer's window takes the code's place.
        await designer.OpenAsync(() => Front(null));
        await designer.ViewCodeAsync();

        Assert.AreEqual(Module, designer.Form?.ModulePath);
        await host.Editor.Received(1).TryNavigateTo("Boats", 5, 2, "Work");
    }

    // The list is made of controls, without a window: only what is made again, and what isn't, is seen here.
    [TestMethod]
    public async Task A_color_s_open_list_stays_when_the_properties_come_again_and_shows_them_once_it_is_closed()
    {
        await designer.OpenAsync();
        var properties = new PropertyList(designer, folds: null);
        async Task Come(string value)
        {
            server.Properties = [new DesignerProperty { Name = "BackColor", Value = value, Editor = DesignerEditor.Color, Choices = [new() { Value = "Window", Label = "Window" }] }];
            await designer.SelectAsync([Control("ok")]);
            properties.Update();
        }

        ChoiceBox Box() => ((Grid)properties.Children.Single()).Children.OfType<DockPanel>().Single().Children.OfType<ChoiceBox>().Single();
        void Press(Key key) => Box().Field.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key });
        await Come("Window");
        var opened = Box();
        Press(Key.Down);

        await Come("#FF0000");
        Assert.AreSame(opened, Box());

        Press(Key.Escape);
        properties.Update();
        Assert.AreEqual("#FF0000", Box().Field.Text);
        Assert.IsEmpty(server.Edited);
    }

    // HexIDE opens the window again at its start, and no one asks for a form.
    [TestMethod]
    [DataRow("Crew.rdform", "Crew")]
    [DataRow("Gone.rdform", "Boats")]
    [DataRow(null, "Boats")]
    public async Task A_window_HexIDE_restored_shows_the_last_session_s_form_or_else_the_first(string? last, string shown)
    {
        List<PanelSettings> kept = [];
        using var restored = new FormDesignerViewModel(host, () => client, files, _ => { }, _ => Task.CompletedTask,
            panels: new PanelLayout(new PanelSettings { Form = last is null ? null : Path.Combine(Root, last) }, kept.Add));

        await restored.LookAsync();

        Assert.AreEqual(shown, restored.Form?.Name);
        Assert.IsNotNull(restored.Picture);
        await restored.ShowAsync(restored.Forms.Single(form => form.Name != shown));
        Assert.AreEqual(restored.Form?.ModulePath, kept[^1].Form);
    }

    [TestMethod]
    public async Task A_restored_window_says_what_it_waits_for_and_opens_no_code_by_itself()
    {
        var projects = host.Project.GetProjects();
        host.Project.GetProjects().Returns([]);
        client = null;

        await designer.LookAsync();
        Assert.AreEqual(Strings.DesignerNoForm, designer.Status);

        host.Project.GetProjects().Returns(projects);
        await designer.LookAsync();
        Assert.AreEqual("Boats", designer.Form?.Name);
        Assert.AreEqual(Strings.DesignerNotConnected, designer.Status);
        await host.Editor.DidNotReceiveWithAnyArgs().TryNavigateTo(default!, default, default, default);
    }

    [TestMethod]
    [DataRow(true, 1)]
    [DataRow(false, 2)]
    public async Task The_window_is_brought_forward_again_after_the_code_that_starts_the_server(bool running, int times)
    {
        client = running ? client : null;
        var brought = 0;

        await designer.OpenAsync(() => brought++);

        Assert.AreEqual(times, brought);
    }

    // Renames ok to go: the document, and the procedure in the module.
    private DesignerRenameResult Renaming(int? version = null)
    {
        files.Put(Module, "Private Sub ok_Click()\r\nEnd Sub\r\n");
        static DesignerDocumentChange Change(string path, SourceRange range, string text, int? version) => new()
        {
            TextDocument = new DesignerDocumentVersion { Uri = new Uri(path), Version = version },
            Edits = [new RefactorTextEdit { Range = range, NewText = text }],
        };
        return new DesignerRenameResult
        {
            Select = new DesignerControlName { Name = "go" },
            Edit = new DesignerRenameEdit
            {
                DocumentChanges =
                [
                    Change(Document, new SourceRange(0, 14, 0, 16), "go", version),
                    Change(Module, new SourceRange(0, 12, 0, 14), "go", version),
                ],
            },
        };
    }

    [TestMethod]
    public async Task A_rename_saves_every_file_it_changes_selects_the_new_name_and_is_undone_as_one_action()
    {
        await designer.OpenAsync();
        server.Rename = Renaming();

        Assert.IsTrue(await designer.RenameAsync(new DesignerControlName { Name = "ok" }, "go"));

        Assert.AreEqual(("ok", "go", Boats), (server.Renames[0].Control?.Name, server.Renames[0].NewName, server.Renames[0].Text));
        StringAssert.Contains(files.Text(Document), "Name=\"go\"");
        StringAssert.StartsWith(files.Text(Module), "Private Sub go_Click()");
        CollectionAssert.AreEqual(new[] { Module }, reloaded);
        Assert.AreEqual("go", designer.Selected.Single().Control?.Name);

        await designer.UndoAsync();

        Assert.AreEqual(Boats, files.Text(Document));
        StringAssert.StartsWith(files.Text(Module), "Private Sub ok_Click()");
    }

    private const string Line = "    MsgBox \"Créé par \" & ok.Caption\r\n";

    // Renames ok to another name in that line of the module only, at the place the server gives.
    private void RenamingAt(int column, string newName = "go", int? version = null) => server.Rename = new DesignerRenameResult
    {
        Select = new DesignerControlName { Name = newName },
        Edit = new DesignerRenameEdit
        {
            DocumentChanges =
            [
                new DesignerDocumentChange
                {
                    TextDocument = new DesignerDocumentVersion { Uri = new Uri(Module), Version = version },
                    Edits = [new RefactorTextEdit { Range = new SourceRange(1, column, 1, column + 2), NewText = newName }],
                },
            ],
        },
    };

    private static string InSub(string line) => "Private Sub Form_Load()\r\n" + line + "End Sub\r\n";

    [TestMethod]
    [DataRow("utf-8", null, DisplayName = "UTF-8 without its mark, which HexIDE reads in the code page")]
    [DataRow("utf-8 with its mark", null)]
    [DataRow("utf-8 with its mark", 3, DisplayName = "UTF-8 with its mark, open in a window")]
    [DataRow("windows-1252", null)]
    [DataRow("windows-1252", 3, DisplayName = "windows-1252, open in a window")]
    public async Task A_rename_after_an_accent_changes_the_name_and_not_another_byte(string encoding, int? version)
    {
        await designer.OpenAsync();
        files.Write(Module, BytesOf(encoding, InSub(Line)));
        RenamingAt(Line.IndexOf("ok.", StringComparison.Ordinal), version: version);

        var renamed = await designer.RenameAsync(new DesignerControlName { Name = "ok" }, "go");

        CollectionAssert.AreEqual(BytesOf(encoding, InSub(Line.Replace("ok.", "go."))), files.Bytes(Module), designer.Status);
        Assert.IsTrue(renamed);
    }

    // A server that worked on another text than the file's gives places that aren't the name's.
    [TestMethod]
    [DataRow("utf-8", "ok", 2, 3, DisplayName = "UTF-8 without its mark, whose window HexIDE reads in the code page")]
    [DataRow("utf-8", "ok.Tag & ok", 3, 3, DisplayName = "the same, where the place happens to hold the name")]
    [DataRow("windows-1252", "ok", -1, null, DisplayName = "a code page RDCore was told of, in which two bytes are one character")]
    [DataRow("windows-1252", "ok", 40, null, DisplayName = "a place the line hasn't")]
    public async Task A_rename_the_server_worked_out_on_another_text_than_the_file_s_is_refused(string encoding, string name, int shift, int? version)
    {
        await designer.OpenAsync();
        var line = Line.Replace("ok", name);
        var module = BytesOf(encoding, InSub(line));
        files.Write(Module, module);
        RenamingAt(line.LastIndexOf("ok.Caption", StringComparison.Ordinal) + (name == "ok" ? shift : -"ok.Tag & ".Length), version: version);

        Assert.IsFalse(await designer.RenameAsync(new DesignerControlName { Name = "ok" }, "go"));

        CollectionAssert.AreEqual(module, files.Bytes(Module));
        Assert.AreEqual(Strings.DesignerTextDiffers("Boats.rdform"), designer.Status);
        Assert.IsFalse(designer.CanUndo);
    }

    [TestMethod]
    public async Task A_name_the_module_s_encoding_can_t_write_is_refused()
    {
        await designer.OpenAsync();
        var module = BytesOf("windows-1252", InSub(Line));
        files.Write(Module, module);
        RenamingAt(Line.IndexOf("ok.", StringComparison.Ordinal), "Ящик");

        Assert.IsFalse(await designer.RenameAsync(new DesignerControlName { Name = "ok" }, "Ящик"));

        CollectionAssert.AreEqual(module, files.Bytes(Module));
        Assert.AreEqual(Strings.DesignerCannotEncode("Boats.rdform"), designer.Status);
    }

    // Another HexIDE may read a module as RDCore does.
    [TestMethod]
    public async Task A_module_HexIDE_holds_as_RDCore_reads_it_has_no_unsaved_changes()
    {
        await designer.OpenAsync();
        files.Put(Module, InSub(Line));
        typed["Boats"] = InSub(Line);
        RenamingAt(Line.IndexOf("ok.", StringComparison.Ordinal));
        rereads = typed.Clear;

        Assert.IsTrue(await designer.RenameAsync(new DesignerControlName { Name = "ok" }, "go"), designer.Status);
    }

    [TestMethod]
    public async Task A_rename_is_not_asked_while_a_module_of_the_project_has_unsaved_changes()
    {
        await designer.OpenAsync();
        server.Rename = Renaming();
        typed["Main"] = Code + "' mine\r\n";

        Assert.IsFalse(await designer.RenameAsync(new DesignerControlName { Name = "ok" }, "go"));

        Assert.IsEmpty(server.Renames);
        Assert.AreEqual(Strings.DesignerSaveFirst("Main.bas"), designer.Status);
    }

    [TestMethod]
    [DataRow("refused", DisplayName = "the server's refusal")]
    [DataRow("files", DisplayName = "an edit that renames a file")]
    [DataRow("typed", DisplayName = "typed while the server was asked")]
    [DataRow("changed", DisplayName = "a module written while the server was asked")]
    public async Task A_rename_that_can_t_be_made_whole_writes_nothing(string how)
    {
        await designer.OpenAsync();
        server.Rename = Renaming();
        var module = files.Text(Module);
        switch (how)
        {
            case "refused":
                server.Rename = new DesignerRenameResult { Problem = "go is taken" };
                break;
            case "files":
                server.Rename = server.Rename with
                {
                    Edit = new DesignerRenameEdit
                    {
                        DocumentChanges = [.. server.Rename.Edit!.DocumentChanges,
                            new DesignerDocumentChange { Kind = DesignerDocumentChange.RenameKind, OldUri = new Uri(Module), NewUri = new Uri(OtherModule) }],
                    },
                };
                break;
            case "typed":
                server.Meanwhile = () => typed["Main"] = Code + "' mine\r\n";
                break;
            default:
                server.Meanwhile = () => files.Put(Module, module += "' theirs\r\n");
                break;
        }

        Assert.IsFalse(await designer.RenameAsync(new DesignerControlName { Name = "ok" }, "go"));

        Assert.AreEqual(Boats, files.Text(Document));
        Assert.AreEqual(module, files.Text(Module));
        Assert.IsEmpty(reloaded);
        Assert.IsFalse(designer.CanUndo);
        Assert.AreEqual(how switch { "refused" => "go is taken", "files" => Strings.DesignerCannotRenameFiles, _ => Strings.DesignerCodeChanged }, designer.Status);
    }

    [TestMethod]
    public async Task A_rename_that_can_t_write_one_file_leaves_them_all_as_they_were()
    {
        await designer.OpenAsync();
        server.Rename = Renaming();
        var module = files.Text(Module);
        files.Refuses = Module;

        Assert.IsFalse(await designer.RenameAsync(new DesignerControlName { Name = "ok" }, "go"));

        Assert.AreEqual(Boats, files.Text(Document));
        Assert.AreEqual(module, files.Text(Module));
    }

    [TestMethod]
    public async Task A_rename_can_t_be_undone_once_its_code_changed_and_nothing_before_it_can()
    {
        await designer.OpenAsync();
        await designer.AddAsync("Button", new Point(120, 70), null);
        var added = files.Text(Document);
        server.Rename = Renaming();
        await designer.RenameAsync(new DesignerControlName { Name = "ok" }, "go");
        var renamed = files.Text(Document);
        typed["Boats"] = files.Text(Module) + "' mine\r\n";

        await designer.UndoAsync();

        Assert.AreEqual(renamed, files.Text(Document));
        Assert.AreNotEqual(added, renamed);
        Assert.AreEqual(Strings.DesignerCannotUndo, designer.Status);
        Assert.IsFalse(designer.CanUndo);
    }

    [TestMethod]
    public async Task A_property_set_while_a_rename_is_under_way_is_set_on_the_control_under_its_new_name()
    {
        await designer.OpenAsync();
        await designer.SelectAsync([Control("ok")]);
        server.Rename = Renaming();
        var answer = new TaskCompletionSource();
        server.RenamesGoOn = answer.Task;
        var listed = designer.PropertiesOf;
        var caption = new DesignerProperty { Name = "Caption", Value = "" };

        var renaming = designer.RenameAsync(listed[0], "go");
        var setting = designer.SetPropertyAsync(designer.Form, listed, caption, "Go!");
        answer.SetResult();
        await Task.WhenAll(renaming, setting);

        Assert.AreEqual("go", server.Edited.Single().Action.Controls.Single().Name);
    }

    // Renames a control in the document only: its Name and what names it as a container.
    private DesignerRenameResult RenamingInDocument(string from, string to)
    {
        var lines = Boats.Split('\n');
        var edits = lines.Index().SelectMany(line => new[] { $"Name=\"{from}\"", $"In=\"{from}\"" }
            .Select(found => (At: line.Item.IndexOf(found, StringComparison.Ordinal), Found: found))
            .Where(found => found.At >= 0)
            .Select(found => new RefactorTextEdit
            {
                Range = new SourceRange(line.Index, found.At + found.Found.IndexOf('"') + 1, line.Index, found.At + found.Found.Length - 1),
                NewText = to,
            })).ToList();
        return new DesignerRenameResult
        {
            Select = new DesignerControlName { Name = to },
            Edit = new DesignerRenameEdit
            {
                DocumentChanges = [new DesignerDocumentChange { TextDocument = new DesignerDocumentVersion { Uri = new Uri(Document) }, Edits = edits }],
            },
        };
    }

    [TestMethod]
    public async Task A_picture_asked_for_while_a_rename_is_under_way_leaves_the_renamed_control_selected()
    {
        await designer.OpenAsync();
        await designer.SelectAsync([Control("ok")]);
        server.Rename = RenamingInDocument("ok", "go");
        var answer = new TaskCompletionSource();
        server.RenamesGoOn = answer.Task;

        var renaming = designer.RenameAsync(new DesignerControlName { Name = "ok" }, "go");
        var scaling = designer.ScaleAsync(2);
        await designer.LookAsync();
        answer.SetResult();
        await Task.WhenAll(renaming, scaling);

        Assert.AreEqual("go", designer.Selected.Single().Control?.Name);
        Assert.AreEqual("go", designer.PropertiesOf.Single().Name);
    }

    [TestMethod]
    [DataRow(false, DisplayName = "moved while the rename is under way")]
    [DataRow(true, DisplayName = "a drag that began before the rename's answer and ended after it")]
    public async Task A_move_of_a_control_being_renamed_is_made_under_the_new_name(bool after)
    {
        await designer.OpenAsync();
        await designer.SelectAsync([Control("ok")]);
        server.Rename = RenamingInDocument("ok", "go");
        var answer = new TaskCompletionSource();
        server.RenamesGoOn = answer.Task;
        var held = Control("ok");

        var renaming = designer.RenameAsync(held.Control, "go");
        if (after)
        {
            answer.SetResult();
            await renaming;
        }

        var placing = designer.PlaceAsync([(held, new Rect(16, 8, 80, 24))]);
        answer.TrySetResult();
        await Task.WhenAll(renaming, placing);

        Assert.AreEqual("go", server.Edited.Single().Action.Moves.Single().Control?.Name);
        StringAssert.Contains(files.Text(Document), "Name=\"go\" Left=\"16\"");
        Assert.AreEqual("go", designer.Selected.Single().Control?.Name);
    }

    [TestMethod]
    public async Task A_control_added_to_or_a_handler_asked_of_a_control_being_renamed_names_it_as_it_is_then()
    {
        await designer.OpenAsync();
        server.Rename = RenamingInDocument("fra", "box");
        var answer = new TaskCompletionSource();
        server.RenamesGoOn = answer.Task;
        var held = Control("fra");

        var renaming = designer.RenameAsync(held.Control, "box");
        var adding = designer.AddAsync("Button", new Point(250, 100), null);
        var handling = designer.GoToHandlerAsync(held);
        answer.SetResult();
        await Task.WhenAll(renaming, adding, handling);

        Assert.AreEqual("box", server.Edited.Single().Action.Container?.Name);
        Assert.AreEqual("box", server.HandlersAsked.Single().Control?.Name);
    }

    // The rename's own picture isn't drawn while another action waits.
    [TestMethod]
    public async Task What_is_inside_a_renamed_container_is_still_inside_it_and_its_page_is_kept_while_another_action_waits()
    {
        await designer.OpenAsync();
        await designer.SelectPageAsync(Control("fra"), 2);
        server.Rename = RenamingInDocument("fra", "box");
        var answer = new TaskCompletionSource();
        server.RenamesGoOn = answer.Task;
        var edit = new TaskCompletionSource();
        server.EditsGoOn = edit.Task;

        var renaming = designer.RenameAsync(new DesignerControlName { Name = "fra" }, "box");
        var placing = designer.PlaceAsync([(Control("ok"), new Rect(16, 8, 80, 24))]);
        answer.SetResult();
        await renaming;

        Assert.AreEqual("box", Control("inner").Parent?.Name);
        Assert.AreEqual(FormDesignerViewModel.InsideOf(Control("box")), designer.OriginOf(Control("inner")));
        edit.SetResult();
        await placing;
        Assert.AreEqual(("box", 2), (server.Shown[^1].Pages.Single().Control?.Name, server.Shown[^1].Pages.Single().Page));
    }

    [TestMethod]
    public async Task The_rename_box_names_the_control_selected_while_the_property_list_still_shows_another()
    {
        await designer.OpenAsync();
        await designer.SelectAsync([Control("ok")]);
        var answer = new TaskCompletionSource();
        server.PropertiesGoOn = answer.Task;

        var selecting = designer.SelectAsync([Control("inner")]);

        Assert.AreEqual("ok", designer.PropertiesOf.Single().Name);
        Assert.AreEqual("inner", designer.RenameTarget?.Name);
        answer.SetResult();
        await selecting;
    }

    [TestMethod]
    public async Task The_Name_line_renames_and_every_other_line_sets()
    {
        await designer.OpenAsync();
        await designer.SelectAsync([Control("ok")]);
        server.Rename = Renaming();

        await designer.SetPropertyAsync(designer.Form, designer.PropertiesOf, new DesignerProperty { Name = "Name", Value = "ok" }, "go");

        Assert.AreEqual("go", server.Renames.Single().NewName);
        Assert.IsEmpty(server.Edited);
    }

    [TestMethod]
    public async Task A_font_chosen_once_another_form_is_shown_is_set_on_neither()
    {
        await designer.OpenAsync();
        var on = designer.Form;
        var dialog = new TaskCompletionSource<DesignerFont?>();

        var choosing = designer.ChooseFontAsync(on, [], new DesignerProperty { Name = "Font", Editor = DesignerEditor.Font }, _ => dialog.Task);
        await designer.ShowAsync(designer.Forms[1]);
        dialog.SetResult(new DesignerFont { Name = "Arial", Size = 8 });
        await choosing;

        Assert.IsEmpty(server.Edited);
    }

    [TestMethod]
    [DataRow("Arial", "8", false, 500, DisplayName = "bold left alone keeps the weight")]
    [DataRow("Arial", "8", true, 700, DisplayName = "bold turned on")]
    public void The_dialog_s_font_has_the_weight_bold_says_once_it_is_toggled(string name, string size, bool bold, int weight)
    {
        var original = new DesignerFont { Name = "Arial", Size = 8, Weight = 500 };

        Assert.AreEqual(weight, FontChoice.Of(original, name, size, bold, false, false, false)?.Weight);
    }

    [TestMethod]
    [DataRow("", "8")]
    [DataRow("Arial", "")]
    [DataRow("Arial", "0")]
    public void A_font_without_a_name_or_a_size_can_t_be_chosen(string name, string size) =>
        Assert.IsNull(FontChoice.Of(null, name, size, false, false, false, false));

    [TestMethod]
    public void A_tool_s_icon_is_parsed_to_be_filled_by_the_nonzero_rule() =>
        Assert.AreEqual("F1 M2 2H14V14Z", ToolIcon.Read("M2 2H14V14Z", data => data));

    [TestMethod]
    public void A_class_without_an_icon_or_with_one_that_does_not_parse_has_none()
    {
        Assert.IsNull(ToolIcon.Read("", data => data));
        Assert.IsNull(ToolIcon.Read<string>("M2 2Q", _ => throw new InvalidDataException("not a path")));
    }

    [TestMethod]
    public void A_folded_group_is_kept_and_an_opened_one_is_no_longer()
    {
        IReadOnlyList<string> kept = [];
        var folds = new FoldedGroups(["toolbox/Data"], groups => kept = groups);
        Assert.IsTrue(folds.IsFolded("toolbox/Data"));

        folds.Fold("property/Font", true);
        folds.Fold("toolbox/Data", false);

        CollectionAssert.AreEqual(new[] { "property/Font" }, kept.ToArray());
    }

    [TestMethod]
    public async Task A_font_is_set_whole_and_the_one_the_control_has_already_changes_nothing()
    {
        await designer.OpenAsync();
        var font = new DesignerFont { Name = "Arial", Size = 8.25, Weight = 400 };
        var property = new DesignerProperty { Name = "Font", Editor = DesignerEditor.Font, Font = font };

        await designer.SetFontAsync([], property, font);
        Assert.IsEmpty(server.Edited);

        await designer.SetFontAsync([], property, font with { Weight = 700, IsBold = true });
        Assert.AreEqual(("Font", 700, null), (server.Edited.Single().Action.Property, server.Edited.Single().Action.Font?.Weight, server.Edited.Single().Action.Value));
    }

    [TestMethod]
    public async Task The_tab_order_shows_the_controls_the_Tab_key_stops_at_while_it_is_on()
    {
        server.Stops = new() { ["ok"] = (0, true), ["fra"] = (1, false), ["inner"] = (2, true) };
        await designer.OpenAsync();
        Assert.IsEmpty(designer.TabStops);

        designer.ShowsTabOrder = true;

        CollectionAssert.AreEqual(new[] { "ok", "inner" }, designer.TabStops.Select(control => control.Control?.Name).ToArray());
    }

    [TestMethod]
    [DataRow(20, 20, 37, 30, true, "24,16,80,24", DisplayName = "a move goes to the nearest line of the grid")]
    [DataRow(20, 20, 37, 30, false, "25,18,80,24", DisplayName = "off the grid")]
    [DataRow(20, 20, 22, 21, true, "8,8,80,24", DisplayName = "a hand that shakes moves nothing")]
    [DataRow(88, 32, 101, 50, true, "8,8,96,40", DisplayName = "the bottom right corner")]
    [DataRow(8, 20, 200, 20, true, "87,8,1,24", DisplayName = "a side past the other one stops")]
    public async Task A_drag_shows_outlines_only_and_is_saved_as_one_action_when_the_button_is_released(int fromX, int fromY, int toX, int toY, bool snaps, string box)
    {
        await designer.OpenAsync();
        await designer.SelectAsync([Control("ok")]);
        var pointer = new DesignPointer(designer);

        pointer.Press(new Point(fromX, fromY), adds: false);
        pointer.Move(new Point((fromX + toX) / 2, (fromY + toY) / 2), snaps);
        pointer.Move(new Point(toX, toY), snaps);
        Assert.IsEmpty(server.Edited);
        await pointer.ReleaseAsync();

        var bounds = Control("ok").Bounds;
        Assert.AreEqual(box, FormattableString.Invariant($"{bounds.Left},{bounds.Top},{bounds.Width},{bounds.Height}"));
        Assert.HasCount(files.Text(Document) == Boats ? 0 : 1, server.Edited);
        Assert.IsEmpty(pointer.Moving);
    }

    // The form, a frame in it, and a frame in that one.
    [TestMethod]
    [DataRow("ok", 0, 0, 0)]
    [DataRow("inner", 1, 103, 46)]
    [DataRow("deep", 2, 123, 66)]
    public async Task The_dots_of_a_container_are_where_its_controls_snap(string name, int container, double left, double top)
    {
        server.Border = 3;
        files.Put(Document, "<Button Name=\"ok\" Left=\"9\" Top=\"9\" Width=\"30\" Height=\"20\" />\n"
            + "<Frame Name=\"fra\" Left=\"100\" Top=\"40\" Width=\"200\" Height=\"200\" />\n"
            + "<Button Name=\"inner\" Left=\"200\" Top=\"150\" Width=\"30\" Height=\"20\" In=\"fra\" />\n"
            + "<Frame Name=\"small\" Left=\"120\" Top=\"60\" Width=\"70\" Height=\"70\" In=\"fra\" />\n"
            + "<Button Name=\"deep\" Left=\"130\" Top=\"70\" Width=\"20\" Height=\"20\" In=\"small\" />\n");
        await designer.OpenAsync();
        var grid = DesignGrid.Of(designer.Controls)[container];
        Assert.AreEqual(new Point(left, top), grid.Origin);
        Assert.AreEqual(designer.OriginOf(Control(name)), grid.Origin);

        await designer.SelectAsync([Control(name)]);
        var pointer = new DesignPointer(designer);
        var middle = FormDesignerViewModel.BoundsOf(Control(name)).Center;
        pointer.Press(middle, adds: false);
        pointer.Move(middle + new Vector(5, 6), snaps: true);
        var corner = pointer.Moving.Single().Box.TopLeft - grid.Origin;

        Assert.AreEqual((0.0, 0.0), (corner.X % DesignGesture.Grid, corner.Y % DesignGesture.Grid));
    }

    [TestMethod]
    public async Task The_dots_stay_inside_a_container_and_out_of_the_controls_over_it()
    {
        server.Border = 3;
        await designer.OpenAsync();

        var grids = DesignGrid.Of(designer.Controls);

        Assert.HasCount(2, grids);
        Assert.AreEqual(new Rect(0, 0, 400, 300), grids[0].Area);
        CollectionAssert.AreEqual(new[] { new Rect(8, 8, 80, 24), new Rect(100, 40, 200, 100), new Rect(110, 60, 80, 24) }, grids[0].Covered.ToArray());
        Assert.AreEqual(new Rect(103, 46, 194, 91), grids[1].Area, "within its border, under its caption");
        CollectionAssert.AreEqual(new[] { new Rect(110, 60, 80, 24) }, grids[1].Covered.ToArray());
    }

    // A frame's controls are counted from its outer corner: the dots start there, and show under its caption only.
    [TestMethod]
    public void The_dots_stay_in_the_client_area_the_server_gives_and_still_start_where_controls_snap()
    {
        var frame = new DesignerControl
        {
            Control = new DesignerControlName { Name = "fra" },
            Bounds = new DesignerBounds { Left = 100, Top = 40, Width = 200, Height = 100 },
            Inside = new DesignerPoint { Left = 100, Top = 40 },
            Client = new DesignerBounds { Left = 102, Top = 53, Width = 196, Height = 85 },
            IsContainer = true,
            IsShown = true,
        };

        var grid = DesignGrid.Of([frame]).Single();

        Assert.AreEqual(FormDesignerViewModel.InsideOf(frame), grid.Origin);
        Assert.AreEqual(new Rect(102, 53, 196, 85), grid.Area);
        Assert.IsEmpty(DesignGrid.Of([frame with { Client = new DesignerBounds() }]), "nothing of it shows");
    }

    [TestMethod]
    public void The_dots_of_a_MultiPage_are_on_its_page_and_not_on_its_tabs()
    {
        var pages = new DesignerControl
        {
            Control = new DesignerControlName { Name = "tabs" },
            Bounds = new DesignerBounds { Left = 10, Top = 20, Width = 200, Height = 100 },
            Inside = new DesignerPoint { Left = 12, Top = 42 },
            Pages = ["One", "Two"],
            IsContainer = true,
            IsShown = true,
        };
        DesignerControl On(string name, bool shown) => new()
        {
            Control = new DesignerControlName { Name = name },
            Parent = pages.Control,
            Bounds = new DesignerBounds { Left = 20, Top = 50, Width = 30, Height = 20 },
            IsShown = shown,
        };

        var grid = DesignGrid.Of([pages, On("a", shown: false), On("b", shown: true)]).Single();

        Assert.AreEqual(FormDesignerViewModel.InsideOf(pages), grid.Origin);
        Assert.AreEqual(new Rect(12, 42, 196, 76), grid.Area);
        Assert.HasCount(1, grid.Covered, "the control of the page that isn't shown hides nothing");
    }

    [TestMethod]
    public async Task Nothing_snaps_while_Snap_to_grid_is_off()
    {
        await designer.OpenAsync();
        await designer.SelectAsync([Control("ok")]);
        var pointer = new DesignPointer(designer) { SnapsToGrid = false };

        pointer.Press(new Point(20, 20), adds: false);
        pointer.Move(new Point(31, 25), snaps: true);
        Assert.AreEqual(new Rect(19, 13, 80, 24), pointer.Moving.Single().Box);
        pointer.Cancel();

        await pointer.DropAsync("Button", new Point(131, 203), snaps: true);
        Assert.AreEqual((131, 203), (server.Edited[^1].Action.Left, server.Edited[^1].Action.Top));
    }

    [TestMethod]
    public async Task Several_selected_controls_are_dragged_together_and_a_click_on_one_selects_it_alone()
    {
        await designer.OpenAsync();
        await designer.SelectAsync([Control("ok"), Control("fra")]);
        var pointer = new DesignPointer(designer);

        pointer.Press(new Point(20, 20), adds: false);
        pointer.Move(new Point(28, 20), snaps: true);
        await pointer.ReleaseAsync();
        Assert.AreEqual((16, 108), (Control("ok").Bounds.Left, Control("fra").Bounds.Left));

        pointer.Press(new Point(20, 20), adds: false);
        await pointer.ReleaseAsync();
        Assert.AreEqual("ok", designer.Selected.Single().Control?.Name);
    }

    [TestMethod]
    public async Task A_drag_that_starts_on_the_form_selects_what_it_touches()
    {
        await designer.OpenAsync();
        var pointer = new DesignPointer(designer);

        pointer.Press(new Point(4, 200), adds: false);
        pointer.Move(new Point(104, 4), snaps: true);
        await pointer.ReleaseAsync();

        CollectionAssert.AreEqual(new[] { "ok", "fra" }, designer.Selected.Select(control => control.Control?.Name).ToArray());
        Assert.IsEmpty(server.Edited);
    }

    [TestMethod]
    public async Task The_tool_picked_draws_one_control_and_a_click_or_a_drop_adds_one_of_its_own_size()
    {
        await designer.OpenAsync();
        var pointer = new DesignPointer(designer) { Tool = "Button" };

        pointer.Press(new Point(18, 201), adds: false);
        pointer.Move(new Point(63, 238), snaps: true);
        await pointer.ReleaseAsync();
        var drawn = server.Edited[^1].Action;
        Assert.AreEqual((16, 200, 48, 40), (drawn.Left, drawn.Top, drawn.Width, drawn.Height));
        Assert.IsNull(pointer.Tool);

        pointer.Tool = "Button";
        pointer.Press(new Point(18, 201), adds: false);
        await pointer.ReleaseAsync();
        var clicked = server.Edited[^1].Action;
        Assert.AreEqual((16, 200, null, null), (clicked.Left, clicked.Top, clicked.Width, clicked.Height));

        await pointer.DropAsync("Button", new Point(130, 71), snaps: true);
        var dropped = server.Edited[^1].Action;
        Assert.AreEqual(("fra", 132, 72), (dropped.Container?.Name, dropped.Left, dropped.Top), "on the grid of its container, which starts at 100, 40");
        Assert.HasCount(3, server.Edited);

        await pointer.DropAsync("Button", new Point(500, 71), snaps: true);
        Assert.HasCount(3, server.Edited, "outside the form");
    }

    [TestMethod]
    public async Task Arrow_keys_are_saved_together_once_they_rest()
    {
        await designer.OpenAsync();
        await designer.SelectAsync([Control("ok")]);
        var pointer = new DesignPointer(designer);

        Assert.IsTrue(pointer.Nudge(new Vector(8, 0), resizes: false));
        Assert.IsTrue(pointer.Nudge(new Vector(0, 1), resizes: false));
        Assert.IsEmpty(server.Edited);
        // Another gesture saves the one before it.
        Assert.IsTrue(pointer.Nudge(new Vector(8, 0), resizes: true));
        await pointer.RestAsync();
        await pointer.RestAsync();

        var bounds = Control("ok").Bounds;
        Assert.AreEqual((16, 9, 88, 24), (bounds.Left, bounds.Top, bounds.Width, bounds.Height));
        Assert.HasCount(2, server.Edited);
    }

    [TestMethod]
    public async Task A_drag_that_ends_on_another_form_changes_neither()
    {
        await designer.OpenAsync();
        var pointer = new DesignPointer(designer);
        pointer.Press(new Point(20, 20), adds: false);
        pointer.Move(new Point(60, 20), snaps: true);

        Front(OtherModule);
        await designer.LookAsync();
        await pointer.ReleaseAsync();

        Assert.AreEqual("Crew", designer.Form?.Name);
        Assert.IsEmpty(server.Edited);
    }

    [TestMethod]
    public async Task A_drag_that_ends_after_the_file_changed_moves_nothing()
    {
        await designer.OpenAsync();
        var pointer = new DesignPointer(designer);
        pointer.Press(new Point(20, 20), adds: false);
        pointer.Move(new Point(60, 20), snaps: true);

        files.Put(Document, Boats.Replace("Left=\"8\"", "Left=\"32\""));
        await designer.LookAsync();
        await pointer.ReleaseAsync();

        Assert.AreEqual(32, Control("ok").Bounds.Left);
        Assert.IsEmpty(server.Edited);
    }

    [TestMethod]
    public async Task Two_moves_made_after_the_file_changed_are_both_dropped_and_its_places_shown()
    {
        await designer.OpenAsync();
        files.Put(Document, Boats.Replace("Left=\"8\"", "Left=\"32\""));

        await Task.WhenAll(designer.PlaceAsync([(Control("ok"), new Rect(16, 8, 80, 24))]), designer.PlaceAsync([(Control("ok"), new Rect(24, 8, 80, 24))]));

        Assert.AreEqual(32, Control("ok").Bounds.Left);
        Assert.IsEmpty(server.Edited);
    }

    [TestMethod]
    public async Task A_move_made_while_the_window_reads_the_changed_file_is_dropped_and_said()
    {
        await designer.OpenAsync();
        files.Put(Document, Boats.Replace("Left=\"8\"", "Left=\"32\""));
        files.GoOn.Reset();

        var look = designer.LookAsync();
        var move = designer.PlaceAsync([(Control("ok"), new Rect(16, 8, 80, 24))]);
        files.GoOn.Set();
        await Task.WhenAll(look, move);

        Assert.AreEqual(32, Control("ok").Bounds.Left);
        Assert.AreEqual(Strings.DesignerFileChanged("Boats.xaml"), designer.Status);
        Assert.IsEmpty(server.Edited);
    }

    [TestMethod]
    public async Task The_form_is_resized_by_its_right_and_bottom_sides_only()
    {
        await designer.OpenAsync();
        var pointer = new DesignPointer(designer);

        Assert.AreEqual(DragSides.Right | DragSides.Bottom, pointer.HandleAt(new Point(400, 300)));
        Assert.IsNull(pointer.HandleAt(new Point(0, 0)));
        Assert.IsNull(pointer.HandleAt(new Point(0, 150)));
    }

    [TestMethod]
    public async Task A_level_line_is_clicked_beside_it_and_stays_level_when_an_end_is_dragged()
    {
        files.Put(Document, "<Line Name=\"line\" Left=\"16\" Top=\"50\" Width=\"80\" Height=\"0\" />\n");
        await designer.OpenAsync();
        var pointer = new DesignPointer(designer);

        pointer.Press(new Point(40, 52), adds: false);
        await pointer.ReleaseAsync();
        Assert.AreEqual("line", designer.Selected.Single().Control?.Name);

        pointer.Press(new Point(96, 50), adds: false);
        pointer.Move(new Point(112, 53), snaps: true);
        Assert.AreEqual(new Rect(16, 50, 96, 0), pointer.Moving.Single().Box);
        pointer.Cancel();
    }

    [TestMethod]
    [DataRow((int)DragSides.Right)]
    [DataRow((int)(DragSides.Right | DragSides.Bottom))]
    public void A_size_that_a_drag_does_not_change_stays_the_very_same_number(int sides)
    {
        const double height = 86.66666666666667;

        var box = DesignGesture.Apply(new Rect(8, 48, 80, height), (DragSides)sides, new Vector(8, 0));

        Assert.AreEqual(new Rect(8, 48, 88, height), box);
        Assert.AreEqual(height, box.Height);
    }

    [TestMethod]
    [DataRow("EFBBBF3C613E", "3C613E", DisplayName = "UTF-8 with its mark")]
    [DataRow("3C613E", "3C613E", DisplayName = "UTF-8")]
    [DataRow("FFFE3C0061003E00", "3C613E", DisplayName = "UTF-16, low byte first")]
    [DataRow("FEFF003C0061003E", "3C613E", DisplayName = "UTF-16, high byte first")]
    public void A_document_is_written_back_in_its_own_encoding(string bytes, string text)
    {
        var document = ProjectText.From(Document, Convert.FromHexString(bytes));

        Assert.AreEqual(Encoding.UTF8.GetString(Convert.FromHexString(text)), document.Text);
        Assert.AreEqual(bytes, Convert.ToHexString(document.With([]).Bytes));
    }

    // The forms' files, whose stamps count their writes.
    private static readonly string NewModule = Path.Combine(Root, "Form1.rdform");
    private static readonly string NewDocument = Path.Combine(Root, "Form1.xaml");

    // Form1's files as New Form has just created them, listed by HexIDE beside the others.
    private async Task<FileChange[]> OpenNewFormAsync()
    {
        files.Put(NewModule, Code);
        files.Put(NewDocument, "<!-- new -->\n");
        var project = host.Project.GetProjects()[0];
        host.Project.GetProjects().Returns([project with { Files = [.. project.Files, new AddinFileInfo("Form1", NewModule, AddinDocumentKind.Module, "Work")] }]);
        FileChange[] made = [new(NewModule, null, files.Bytes(NewModule)), new(NewDocument, null, files.Bytes(NewDocument))];
        Front(Module);
        await designer.OpenNewAsync(NewModule, made);
        return made;
    }

    [TestMethod]
    public async Task A_new_form_is_shown_and_Undo_deletes_both_its_files_tells_the_server_and_leaves_the_form()
    {
        await OpenNewFormAsync();
        await designer.LookAsync();
        Assert.AreEqual("Form1", designer.Form?.Name, "the code in front doesn't take the window from the new form");
        await designer.AddAsync("Button", new Point(1, 1), null);

        await designer.UndoAsync();
        Assert.IsTrue(files.Exists(NewDocument), "the first Undo takes the button back");
        Assert.IsEmpty(server.FilesReported);
        await designer.UndoAsync();

        Assert.IsFalse(files.Exists(NewModule) || files.Exists(NewDocument));
        CollectionAssert.AreEqual(new[] { new Uri(NewModule), new Uri(NewDocument) }, server.FilesReported.Single().Deleted.ToArray());
        Assert.IsEmpty(server.FilesReported.Single().Created);
        Assert.IsNull(designer.Form);
        Assert.AreEqual(1, refreshed);
        Assert.IsEmpty(reloaded, "a deleted module isn't read again");
        Assert.AreEqual("", designer.Status);
    }

    [TestMethod]
    [DataRow("document")]
    [DataRow("module")]
    [DataRow("typed")]
    public async Task A_new_form_that_changed_since_is_not_deleted_by_Undo(string changed)
    {
        await OpenNewFormAsync();
        switch (changed)
        {
            case "document":
                files.Put(NewDocument, "<!-- mine -->\n");
                break;
            case "module":
                files.Put(NewModule, Code + "' mine\r\n");
                break;
            default:
                typed["Form1"] = Code + "' mine\r\n";
                break;
        }

        await designer.UndoAsync();

        Assert.IsTrue(files.Exists(NewModule) && files.Exists(NewDocument));
        Assert.IsEmpty(server.FilesReported);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task An_undone_new_form_that_the_project_still_lists_says_so(bool fails)
    {
        await OpenNewFormAsync();
        if (fails)
        {
            server.Failures[RDCorePlatformProtocol.DesignerFiles] = new InvalidOperationException("gone");
        }
        else
        {
            server.FilesProblem = "the project is read-only";
        }

        await designer.UndoAsync();

        Assert.IsFalse(files.Exists(NewDocument));
        Assert.AreEqual(Strings.NewFormStillListed(fails ? Strings.DesignerNotConnected : "the project is read-only"), designer.Status);
    }

    // The answer of an edit comes while the mouse is down somewhere else: what is taken out of the window loses the click.
    private static List<string> TakenOut(IEnumerable<Control> controls)
    {
        List<string> taken = [];
        foreach (var control in controls)
        {
            control.PropertyChanged += (_, e) =>
            {
                if (e.Property == StyledElement.ParentProperty)
                {
                    taken.Add($"{control.GetType().Name} {control.Tag}");
                }
            };
        }

        return taken;
    }

    // A list given its first row asks for Avalonia's UI thread, which the process gives to whichever test asked first: it is given back,
    // so that the next to ask, this one, has it. Only a test that doesn't run beside others may call this.
    internal static void TakeUiThread() =>
        typeof(Dispatcher).GetMethod("ResetBeforeUnitTests", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, null);

    // A control is of the thread that made it: what the designer awaits comes back to that thread, as it does to the window's in HexIDE.
    private static void OnOneThread(Func<Task> test)
    {
        TakeUiThread();
        using var posted = new BlockingCollection<(SendOrPostCallback Callback, object? State)>();
        var before = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new QueuedContext(posted));
        try
        {
            var running = test();
            _ = running.ContinueWith(_ => posted.CompleteAdding(), TaskScheduler.Default);
            foreach (var (callback, state) in posted.GetConsumingEnumerable())
            {
                callback(state);
            }

            running.GetAwaiter().GetResult();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(before);
        }
    }

    private sealed class QueuedContext(BlockingCollection<(SendOrPostCallback, object?)> posted) : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) => posted.Add((d, state));
    }

    private static Control[] EveryControl(Control of) => [.. of.GetLogicalDescendants().OfType<Control>().Where(control => control is Button or CheckBox or ComboBox or TextBox or Grid or ChoiceBox or ListBoxItem or Expander)];

    private static DesignerProperty[] EveryEditor(string word, bool on) =>
    [
        new() { Name = "Caption", Category = "A", Value = word, Editor = DesignerEditor.Text, IsDefault = !on },
        new() { Name = "Enabled", Category = "A", Value = on ? "True" : "false", Editor = DesignerEditor.YesNo },
        new() { Name = "Mode", Category = "B", Value = word, Editor = DesignerEditor.Choice, Choices = [new() { Value = "one", Label = "One" }, new() { Value = "two", Label = "Two" }] },
        new() { Name = "Pick", Category = "B", Value = word, Editor = DesignerEditor.Text, Choices = [new() { Value = "one", Label = "One" }, new() { Value = "two", Label = "Two" }] },
        new() { Name = "BackColor", Category = "B", Value = on ? "#FF0000" : "#00FF00", Editor = DesignerEditor.Color },
        new() { Name = "Font", Category = "B", Value = word, Display = word + " pt", Editor = DesignerEditor.Font },
        new() { Name = "Kind", Category = "B", Value = word, IsReadOnly = true },
    ];

    private async Task<PropertyList> ListedAsync(bool byCategory)
    {
        await designer.OpenAsync();
        await designer.SelectAsync([Control("ok")]);
        var list = new PropertyList(designer, byCategory ? new FoldedGroups([], _ => { }) : null);
        list.Update();
        return list;
    }

    private async Task AnswerAsync(PropertyList list, params DesignerProperty[] properties)
    {
        server.Properties = properties;
        await designer.SelectAsync(designer.Selected);
        list.Update();
    }

    // A click's action ends before another one that is asked for after it.
    private Task DoneAsync() => designer.ScaleAsync(server.Shown[^1].Scale + 1);

    private static Grid RowOf(PropertyList list, string name) => list.GetLogicalDescendants().OfType<Grid>().Single(row => row.Tag as string == name);

    private static T In<T>(PropertyList list, string name) where T : Control => RowOf(list, name).GetLogicalDescendants().OfType<T>().First();

    private static Button Reset(PropertyList list, string name) => RowOf(list, name).Children.OfType<Button>().Single();

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    [TestMethod]
    [DoNotParallelize]
    [DataRow(false)]
    [DataRow(true)]
    public void An_answer_changes_the_properties_rows_where_they_are_and_takes_nothing_out(bool byCategory) => OnOneThread(async () =>
    {
        server.Properties = EveryEditor("one", on: true);
        var list = await ListedAsync(byCategory);
        var before = EveryControl(list);
        var taken = TakenOut(before);

        await AnswerAsync(list, EveryEditor("two", on: false));

        CollectionAssert.AreEqual(before, EveryControl(list));
        Assert.IsEmpty(taken, string.Join(", ", taken));
        Assert.AreEqual(("two", false, 1, "two", "two pt", "two"), (In<TextBox>(list, "Caption").Text, In<CheckBox>(list, "Enabled").IsChecked,
            In<ComboBox>(list, "Mode").SelectedIndex, In<ChoiceBox>(list, "Pick").Field.Text,
            RowOf(list, "Font").GetLogicalDescendants().OfType<TextBlock>().Last().Text, RowOf(list, "Kind").Children.OfType<TextBlock>().Last().Text));
        StringAssert.Contains(AutomationProperties.GetName(RowOf(list, "BackColor").GetLogicalDescendants().OfType<Button>().First()), "#00FF00");
        Assert.IsFalse(Reset(list, "Caption").IsVisible, "the default has nothing to reset");
        // Putting the values in isn't the user setting them.
        await DoneAsync();
        Assert.IsEmpty(server.Edited);
    });

    [TestMethod]
    [DoNotParallelize]
    public void A_row_that_stays_sends_one_edit_of_the_property_as_it_is_now() => OnOneThread(async () =>
    {
        server.Properties = EveryEditor("one", on: true);
        var list = await ListedAsync(byCategory: true);
        var reset = Reset(list, "Caption");
        // At its default, and no longer.
        await AnswerAsync(list, EveryEditor("two", on: false));
        await AnswerAsync(list, EveryEditor("two", on: true));
        Assert.AreSame(reset, Reset(list, "Caption"));

        Click(reset);
        await DoneAsync();

        Assert.AreEqual(("Caption", null, "ok"), (server.Edited.Single().Action.Property, server.Edited.Single().Action.Value, server.Edited.Single().Action.Controls.Single().Name));
    });

    [TestMethod]
    [DoNotParallelize]
    public void A_refused_value_is_taken_back_in_the_same_row() => OnOneThread(async () =>
    {
        server.Properties = EveryEditor("one", on: true);
        var list = await ListedAsync(byCategory: false);
        var check = In<CheckBox>(list, "Enabled");
        server.Refusal = "no";

        check.IsChecked = false;
        await DoneAsync();
        list.Update();

        Assert.AreSame(check, In<CheckBox>(list, "Enabled"));
        Assert.IsTrue(check.IsChecked);
        Assert.HasCount(1, server.Edited);
    });

    [TestMethod]
    [DoNotParallelize]
    public void Choices_that_change_their_order_set_nothing() => OnOneThread(async () =>
    {
        server.Properties = EveryEditor("one", on: true);
        var list = await ListedAsync(byCategory: false);

        await AnswerAsync(list, [.. EveryEditor("one", on: true).Select(property => property with { Choices = [.. property.Choices.Reverse()] })]);
        await DoneAsync();

        Assert.AreEqual(1, In<ComboBox>(list, "Mode").SelectedIndex);
        Assert.IsEmpty(server.Edited);
    });

    [TestMethod]
    [DoNotParallelize]
    [DataRow(false)]
    [DataRow(true)]
    public void A_property_that_comes_or_goes_leaves_the_other_rows_where_they_are(bool byCategory) => OnOneThread(async () =>
    {
        server.Properties = EveryEditor("one", on: true);
        var list = await ListedAsync(byCategory);
        var before = EveryControl(list);
        var gone = RowOf(list, "Caption");
        var taken = TakenOut(before.Where(control => control != gone));

        await AnswerAsync(list, [.. EveryEditor("one", on: true).Skip(1), new DesignerProperty { Name = "Zoom", Category = "C", Editor = DesignerEditor.Text }]);

        Assert.IsNull(gone.Parent);
        Assert.IsNotNull(RowOf(list, "Zoom"));
        Assert.IsEmpty(taken, string.Join(", ", taken));
    });

    [TestMethod]
    [DoNotParallelize]
    public void Another_control_s_properties_have_rows_of_their_own_and_a_renamed_one_keeps_its_rows() => OnOneThread(async () =>
    {
        server.Properties = EveryEditor("one", on: true);
        var list = await ListedAsync(byCategory: true);
        var row = RowOf(list, "Caption");

        server.Rename = Renaming();
        Assert.IsTrue(await designer.RenameAsync(new DesignerControlName { Name = "ok" }, "go"));
        await AnswerAsync(list, EveryEditor("two", on: true));
        Assert.AreSame(row, RowOf(list, "Caption"));

        await designer.SelectAsync([Control("fra")]);
        list.Update();
        Assert.AreNotSame(row, RowOf(list, "Caption"));
        Assert.IsNull(row.Parent);

        Click(Reset(list, "Caption"));
        await DoneAsync();
        Assert.AreEqual("fra", server.Edited[^1].Action.Controls.Single().Name);
    });

    [TestMethod]
    [DoNotParallelize]
    public void No_row_of_a_form_that_is_gone_stays_in_the_list_or_comes_back() => OnOneThread(async () =>
    {
        server.Properties = EveryEditor("one", on: true);
        var list = await ListedAsync(byCategory: true);
        var row = RowOf(list, "Caption");

        await designer.ShowAsync(designer.Forms[1]);
        await designer.SelectAsync([Control("crew")]);
        list.Update();
        Assert.IsNull(row.Parent);
        Assert.AreNotSame(row, RowOf(list, "Caption"));

        var projects = host.Project.GetProjects();
        host.Project.GetProjects().Returns([]);
        await designer.LookAsync();
        list.Update();
        Assert.IsEmpty(list.GetLogicalDescendants().OfType<Grid>());
        Assert.IsEmpty(list.Children);
        host.Project.GetProjects().Returns(projects);
    });

    [TestMethod]
    [DoNotParallelize]
    public void An_answer_changes_the_events_rows_where_they_are_and_each_still_goes_to_its_procedure_once() => OnOneThread(async () =>
    {
        server.Events = [new DesignerEvent { Name = "Click" }, new DesignerEvent { Name = "Load" }];
        designer.FollowsCode = true;
        await designer.OpenAsync();
        var events = new EventList(designer);
        events.Update();
        var list = events.Children.OfType<ListBox>().Single();
        ListBoxItem[] Rows() => [.. list.Items.OfType<ListBoxItem>()];
        var before = Rows();
        var buttons = before.Select(row => ((DockPanel)row.Content!).Children.OfType<Button>().Single()).ToArray();
        list.SelectedItem = before[1];
        var taken = TakenOut([.. before, .. buttons]);
        var removed = 0;
        ((INotifyCollectionChanged)list.Items).CollectionChanged += (_, e) => removed += e.OldItems?.Count ?? 0;

        server.Events = [new DesignerEvent { Name = "Click", IsHandled = true }, new DesignerEvent { Name = "Load" }, new DesignerEvent { Name = "Move" }];
        await designer.RefreshEventsAsync();
        events.Update();

        CollectionAssert.AreEqual(before, Rows().Take(2).ToArray());
        Assert.AreEqual((0, 0), (removed, taken.Count));
        Assert.AreSame(before[1], list.SelectedItem);
        Assert.AreEqual(FontWeight.Bold, ((DockPanel)before[0].Content!).Children.OfType<TextBlock>().Single().FontWeight);
        Assert.AreEqual(Strings.DesignerGoToEvent("Click"), AutomationProperties.GetName(buttons[0]));

        Click(buttons[0]);
        await DoneAsync();
        Assert.AreEqual("Click", server.HandlersAsked.Single().Event);

        server.Events = [new DesignerEvent { Name = "Move" }];
        await designer.RefreshEventsAsync();
        events.Update();
        Assert.AreEqual("Move", Rows().Single().Tag);
        Assert.IsNull(before[0].Parent);
    });

    internal sealed class MemoryFiles : IFormFiles
    {
        private readonly Dictionary<string, byte[]> contents = [];
        private readonly Dictionary<string, int> writes = [];

        public void Put(string path, string text) => Write(path, Encoding.UTF8.GetBytes(text));

        public string Text(string path) => Encoding.UTF8.GetString(contents[path]);

        public void Remove(string path) => contents.Remove(path);

        public byte[] Read(string path) => contents.TryGetValue(path, out var bytes) ? bytes : throw new FileNotFoundException("no file", path);

        public string? Refuses { get; set; }

        public void Write(string path, byte[] bytes)
        {
            if (path == Refuses)
            {
                throw new IOException("the disk is full");
            }

            contents[path] = bytes;
            writes[path] = writes.GetValueOrDefault(path) + 1;
        }

        public void Create(string path, byte[] bytes)
        {
            if (contents.ContainsKey(path))
            {
                throw new IOException("the file is there");
            }

            Write(path, bytes);
        }

        public void Delete(string path) => contents.Remove(path);

        public bool Exists(string path) => contents.ContainsKey(path);

        public byte[] Bytes(string path) => contents[path];

        public ManualResetEventSlim GoOn { get; } = new(true);

        public string StampOf(string path)
        {
            GoOn.Wait();
            return contents.ContainsKey(path) ? $"{writes[path]}" : string.Empty;
        }
    }
}
