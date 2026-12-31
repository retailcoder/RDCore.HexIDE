using System.Text;
using HexIDE.Addins;
using NSubstitute;
using RDCore.HexIDE.Designer;
using RDCore.HexIDE.Resources;
using RDCore.HexIDE.Server;
using RDCore.SDK.Client;
using RDCore.SDK.Platform.Protocol;

namespace RDCore.HexIDE.Tests;

/// <summary>
/// New Form over a language server that answers its requests (<see cref="StandInDesigner"/>), with the files in memory.
/// </summary>
[TestClass]
public sealed class NewFormCommandTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "Fleet");
    private static readonly string Sub = Path.Combine(Root, "Forms");
    private static readonly string Module = Path.Combine(Root, "Form1.rdform");
    private static readonly string Document = Path.Combine(Root, "Form1.xaml");
    private static readonly string Front = Path.Combine(Sub, "Old.bas");

    private readonly StandInDesigner server = new();
    private readonly IHexIdeHost host = Substitute.For<IHexIdeHost>();
    private readonly FormDesignerTests.MemoryFiles files = new();
    private readonly Prompts prompts = new();
    private readonly List<(string Module, IReadOnlyList<FileChange> Files)> opened = [];
    private readonly List<TimeSpan> waited = [];
    private readonly AddinProjectInfo project = new("Fleet", Path.Combine(Root, ".rdproj"),
        [new AddinFileInfo("Old", Front, AddinDocumentKind.Module, "Fleet")]);
    private readonly NewFormCommand command;
    private RDCorePlatformClient? client;

    // How often HexIDE's project is looked at before it lists the new module; 0 for never.
    private int listedAfter = 1;
    private int refreshed;

    // What happens while the command waits.
    private Action waits = () => { };

    private ServerOutlook outlook;

    // What the designer's window was told is under way, in order.
    private readonly List<string?> statuses = [];

    public NewFormCommandTests()
    {
        var channel = new ConnectionChannel();
        channel.Connect(server);
        client = new RDCorePlatformClient(channel);
        host.Project.GetProjects().Returns([project]);
        host.Project.GetActiveProject().Returns(project);
        prompts.Names.Enqueue("Form1");
        command = new NewFormCommand(host, prompts, () => client, files, () =>
        {
            if (++refreshed == listedAfter)
            {
                var module = new AddinFileInfo("Form1", Module, AddinDocumentKind.Module, "Fleet");
                host.Project.GetProjects().Returns([project with { Files = [.. project.Files, module] }]);
            }
        }, time =>
        {
            waited.Add(time);
            waits();
            return Task.CompletedTask;
        }, (module, made) =>
        {
            opened.Add((module, made));
            return Task.CompletedTask;
        }, () => outlook, statuses.Add);
    }

    private static Uri Folder(string path) => new(path);

    [TestMethod]
    public async Task The_form_is_made_under_the_name_proposed_reported_created_and_opened_once_HexIDE_lists_it()
    {
        listedAfter = 3;

        await command.RunAsync();

        CollectionAssert.AreEqual(new[] { (Folder(Root), null), (Folder(Root), "Form1") },
            server.NewForms.Select(asked => (asked.Folder, asked.Name)).ToArray()!);
        Assert.AreEqual((Strings.NewFormTitle, Strings.NewFormPrompt("Fleet"), "Form1"), prompts.NameAsked.Single());
        Assert.AreEqual(server.ModuleText, files.Text(Module));
        Assert.AreEqual("<!-- new -->\n", files.Text(Document));
        CollectionAssert.AreEqual(new[] { new Uri(Module), new Uri(Document) }, server.FilesReported.Single().Created.ToArray());
        Assert.IsEmpty(server.FilesReported.Single().Deleted);
        Assert.AreEqual(Module, opened.Single().Module);
        CollectionAssert.AreEqual(new[] { Module, Document }, opened.Single().Files.Select(change => change.Path).ToArray());
        Assert.IsTrue(opened.Single().Files.All(change => change.Before is null));
        Assert.HasCount(2, waited);
        Assert.IsEmpty(prompts.Told);
    }

    // HexIDE reads a file without a byte order mark in the system's code page.
    [TestMethod]
    public async Task A_text_that_isn_t_ASCII_is_written_with_a_byte_order_mark_and_an_ASCII_one_without()
    {
        server.ModuleText = "Attribute VB_Name = \"Écran\"\r\n";

        await command.RunAsync();

        CollectionAssert.AreEqual(Encoding.UTF8.Preamble.ToArray().Concat(Encoding.UTF8.GetBytes(server.ModuleText)).ToArray(), files.Bytes(Module));
        CollectionAssert.AreEqual("<!-- new -->\n"u8.ToArray(), files.Bytes(Document));
    }

    [TestMethod]
    public async Task The_form_goes_in_the_folder_of_the_module_in_front()
    {
        host.Editor.GetActiveDocument().Returns(new AddinDocument("Old", Front, "", AddinDocumentKind.Module, "Fleet"));
        listedAfter = 0;

        await command.RunAsync();

        Assert.AreEqual(Folder(Sub), server.NewForms[0].Folder);
        Assert.AreEqual(Strings.NewFormPrompt(Path.Combine("Fleet", "Forms")), prompts.NameAsked.Single().Question);
    }

    [TestMethod]
    public async Task With_no_RDCore_project_open_it_says_so_and_asks_the_server_nothing()
    {
        host.Project.GetProjects().Returns([project with { ProjectPath = Path.Combine(Root, "Fleet.vbp") }]);

        await command.RunAsync();

        CollectionAssert.AreEqual(new[] { Strings.NewFormNoProject }, prompts.Told);
        Assert.IsEmpty(server.NewForms);
    }

    // HexIDE starts a language server with the first module it opens.
    [TestMethod]
    [DataRow(false, DisplayName = "no module is open")]
    [DataRow(true, DisplayName = "a module is open, and the server is starting")]
    public async Task Without_a_server_a_module_is_opened_which_starts_it_and_the_form_is_made_where_it_was_asked_for(bool open)
    {
        var running = client;
        client = null;
        var old = new AddinDocument("Old", Front, "", AddinDocumentKind.Module, "Fleet");
        host.Editor.GetActiveDocument().Returns(open ? old : null);
        host.Editor.TryNavigateTo("Old", 1, 1, "Fleet").Returns(_ =>
        {
            host.Editor.GetActiveDocument().Returns(old);
            return new AddinEditResult(true);
        });
        waits = () => client = waited.Count == 3 ? running : client;

        await command.RunAsync();

        await host.Editor.Received(open ? 0 : 1).TryNavigateTo("Old", 1, 1, "Fleet");
        Assert.AreEqual(Folder(open ? Sub : Root), server.NewForms[0].Folder);
        Assert.IsTrue(files.Exists(Path.Combine(open ? Sub : Root, "Form1.rdform")));
        CollectionAssert.AreEqual(new[] { Strings.NewFormStarting, null }, statuses);
    }

    [TestMethod]
    public async Task A_server_that_never_starts_is_said()
    {
        client = null;

        await command.RunAsync();

        CollectionAssert.AreEqual(new[] { Strings.NewFormNotStarted }, prompts.Told);
        Assert.IsEmpty(prompts.NameAsked);
        CollectionAssert.AreEqual(new[] { Strings.NewFormStarting, null }, statuses);
    }

    [TestMethod]
    [DataRow(false, DisplayName = "it was never set up")]
    [DataRow(true, DisplayName = "its start failed")]
    public async Task A_server_known_not_to_come_is_said_at_once(bool registered)
    {
        client = null;
        outlook = registered ? ServerOutlook.FailedToStart : ServerOutlook.NotSetUp;

        await command.RunAsync();

        CollectionAssert.AreEqual(new[] { registered ? Strings.NewFormNotStarted : Strings.NewFormNoServer }, prompts.Told);
        Assert.IsEmpty(waited);
        Assert.IsEmpty(statuses);
        await host.Editor.DidNotReceiveWithAnyArgs().TryNavigateTo(default!, default, default, default);
    }

    [TestMethod]
    public async Task A_server_still_being_installed_is_said_at_once()
    {
        client = null;
        outlook = ServerOutlook.Installing;

        await command.RunAsync();

        CollectionAssert.AreEqual(new[] { Strings.NewFormInstalling }, prompts.Told);
        Assert.IsEmpty(waited);
    }

    [TestMethod]
    public async Task A_start_that_fails_while_it_is_waited_for_ends_the_wait()
    {
        client = null;
        waits = () => outlook = waited.Count == 2 ? ServerOutlook.FailedToStart : outlook;

        await command.RunAsync();

        CollectionAssert.AreEqual(new[] { Strings.NewFormNotStarted }, prompts.Told);
        Assert.HasCount(2, waited);
        CollectionAssert.AreEqual(new[] { Strings.NewFormStarting, null }, statuses);
    }

    [TestMethod]
    public async Task A_project_closed_while_the_server_is_waited_for_ends_the_wait_without_a_word()
    {
        client = null;
        waits = () => host.Project.GetProjects().Returns([]);

        await command.RunAsync();

        Assert.IsEmpty(prompts.Told);
        Assert.HasCount(1, waited);
        CollectionAssert.AreEqual(new[] { Strings.NewFormStarting, null }, statuses);
        Assert.IsEmpty(server.NewForms);
    }

    [TestMethod]
    public async Task In_a_project_without_a_module_it_says_how_to_start_the_server()
    {
        client = null;
        host.Project.GetProjects().Returns([project with
        {
            Files = [new AddinFileInfo("README.md", Path.Combine(Root, "README.md"), AddinDocumentKind.Module, "Fleet")],
        }]);

        await command.RunAsync();

        CollectionAssert.AreEqual(new[] { Strings.NewFormNoModule("Fleet") }, prompts.Told);
        Assert.IsEmpty(waited);
    }

    [TestMethod]
    public async Task A_server_without_the_request_is_said_to_need_the_version_that_has_it()
    {
        server.Failures[RDCorePlatformProtocol.DesignerNewForm] = await StandInDesigner.UnknownAsync(RDCorePlatformProtocol.DesignerNewForm);

        await command.RunAsync();

        CollectionAssert.AreEqual(new[] { Strings.NewFormNotSupported }, prompts.Told);
    }

    [TestMethod]
    public async Task A_name_that_is_refused_is_said_beside_it_and_the_box_takes_another()
    {
        server.Taken["Form 1"] = "not a name";
        prompts.Names.Clear();
        prompts.Names.Enqueue("Form 1");
        prompts.Names.Enqueue("Form1");

        await command.RunAsync();

        CollectionAssert.AreEqual(new[] { "not a name" }, prompts.NameRefused);
        Assert.HasCount(1, prompts.NameAsked);
        Assert.HasCount(1, opened);
    }

    [TestMethod]
    public async Task A_box_that_is_closed_makes_nothing()
    {
        prompts.Names.Clear();

        await command.RunAsync();

        Assert.IsFalse(files.Exists(Module) || files.Exists(Document));
        Assert.IsEmpty(server.FilesReported);
        Assert.IsEmpty(prompts.Told);
    }

    [TestMethod]
    public async Task A_file_that_is_there_is_never_written_over_and_the_other_isn_t_made()
    {
        files.Put(Document, "mine");

        await command.RunAsync();

        Assert.AreEqual("mine", files.Text(Document));
        Assert.IsFalse(files.Exists(Module));
        CollectionAssert.AreEqual(new[] { Strings.NewFormFileExists }, prompts.NameRefused);
        Assert.IsEmpty(server.FilesReported);
    }

    [TestMethod]
    public async Task A_file_that_can_t_be_written_leaves_neither()
    {
        files.Refuses = Document;

        await command.RunAsync();

        Assert.IsFalse(files.Exists(Module) || files.Exists(Document));
        Assert.AreEqual(Strings.NewFormNotMade(FormDesignerViewModel.ReasonOf(new IOException("the disk is full"))), prompts.NameRefused.Single());
        Assert.IsEmpty(server.FilesReported);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task A_project_that_doesn_t_list_the_form_is_said_and_the_files_stay(bool fails)
    {
        if (fails)
        {
            server.Failures[RDCorePlatformProtocol.DesignerFiles] = new InvalidOperationException("gone");
        }
        else
        {
            server.FilesProblem = "the project is read-only";
        }

        await command.RunAsync();

        Assert.IsTrue(files.Exists(Module) && files.Exists(Document));
        CollectionAssert.AreEqual(new[] { Strings.NewFormNotListed(fails ? Strings.DesignerNotConnected : "the project is read-only") }, prompts.Told);
        Assert.IsEmpty(opened);
    }

    [TestMethod]
    public async Task A_form_HexIDE_never_lists_is_said_and_not_opened()
    {
        listedAfter = 0;

        await command.RunAsync();

        CollectionAssert.AreEqual(new[] { Strings.NewFormNotShown("Form1") }, prompts.Told);
        Assert.IsEmpty(opened);
    }

    [TestMethod]
    public async Task Chosen_again_while_it_asks_for_the_name_it_does_nothing()
    {
        var typing = new TaskCompletionSource();
        prompts.Typing = typing.Task;

        var first = command.RunAsync();
        await command.RunAsync();
        typing.SetResult();
        await first;

        Assert.HasCount(1, prompts.NameAsked);
    }
}
