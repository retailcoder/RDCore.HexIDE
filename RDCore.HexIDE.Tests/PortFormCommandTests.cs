using System.ComponentModel;
using System.Globalization;
using System.Text;
using HexIDE.Addins;
using HexIDE.IDE;
using NSubstitute;
using RDCore.HexIDE.Platform;
using RDCore.HexIDE.Porting;
using RDCore.HexIDE.Projects;
using RDCore.HexIDE.Resources;
using RDCore.SDK.Client;
using RDCore.SDK.Platform;

namespace RDCore.HexIDE.Tests;

/// <summary>
/// Port to RDForms, over files and code windows a test holds in memory.
/// </summary>
[TestClass]
public sealed class PortFormCommandTests
{
    private const string UserForm = "VERSION 5.00\r\nBegin {C62A69F0-16DC-11CE-9E98-00AA00574A4F} Entry\r\n   OleObjectBlob = \"Entry.frx\":0000\r\nEnd\r\n"
        + "Attribute VB_Name = \"Entry\"\r\n";
    private const string VisualBasic6Form = "VERSION 5.00\r\nBegin VB.Form Main\r\nEnd\r\nAttribute VB_Name = \"Main\"\r\n";
    private const string Module = "Attribute VB_Name = \"Startup\"\r\nSub Main()\r\nEnd Sub\r\n";

    private static readonly string Root = Path.Combine(Path.GetTempPath(), "Ledger");
    private static readonly string FormPath = Path.Combine(Root, "Entry.frm");
    private static readonly string ModulePath = Path.Combine(Root, "Startup.bas");
    private static readonly PlatformRdc Rdc = new(Path.Combine(Path.GetTempPath(), "rdcore", "rdc"), Path.Combine(Path.GetTempPath(), "rdcore"),
        PortFormCommand.LowestRDCore);

    private readonly IHexIdeHost host = Substitute.For<IHexIdeHost>();
    private readonly Prompts prompts = new() { PortAnswer = true };
    private readonly FakeMachine machine = new();
    private readonly Dictionary<string, byte[]> files = [];
    private readonly List<AddinProjectInfo> projects = [];
    // What HexIDE holds of each module, by its project and its name.
    private readonly Dictionary<(string? Project, string Name), AddinDocument> held = [];
    private Func<Task<PlatformRdc>> findRdc = () => Task.FromResult(Rdc);
    private int searches;
    // The porting windows there were when HexIDE last gave a module's text.
    private int shownAsLastCompared;

    public PortFormCommandTests()
    {
        host.Project.GetProjects().Returns(_ => projects.ToArray());
        host.Editor.TryGetDocument(Arg.Any<string>(), Arg.Any<string?>()).Returns(call =>
        {
            shownAsLastCompared = prompts.PortsShown;
            return new AddinDocumentResult(held.GetValueOrDefault((call.ArgAt<string?>(1), call.ArgAt<string>(0))));
        });
        Open("Ledger", Path.Combine(Root, ".rdproj"), (FormPath, UserForm), (ModulePath, Module));
        InFront(FormPath);
    }

    // Opens a project whose modules HexIDE holds as their files are.
    private void Open(string name, string path, params (string Path, string Text)[] modules)
    {
        projects.Add(new AddinProjectInfo(name, path, [.. modules.Select(module =>
            new AddinFileInfo(Path.GetFileNameWithoutExtension(module.Path), module.Path, AddinDocumentKind.Module, name))]));
        foreach (var (file, text) in modules)
        {
            files[file] = Encoding.ASCII.GetBytes(text);
            Hold(file, text, name);
        }
    }

    private void Hold(string path, string text, string project = "Ledger")
    {
        var name = Path.GetFileNameWithoutExtension(path);
        held[(project, name)] = new AddinDocument(name, path, text, AddinDocumentKind.Module, project);
    }

    private void InFront(string? path) => host.Editor.GetActiveDocument().Returns(path is null ? null
        : new AddinDocument(Path.GetFileNameWithoutExtension(path), path, "", AddinDocumentKind.Module, "Ledger"));

    private PortFormCommand Command() => new(host, prompts, machine, () =>
    {
        searches++;
        return findRdc();
    }, path => files.TryGetValue(path, out var bytes) ? bytes : throw new FileNotFoundException(null, path), new RDCoreProjectType(prompts));

    private void AssertRefusedUnasked(string message)
    {
        Assert.AreEqual(message, prompts.Told.Single());
        Assert.AreEqual(0, prompts.PortAsked.Count, "asked");
        AssertNothingStarted();
    }

    private void AssertNothingStarted()
    {
        Assert.AreEqual(0, machine.Runs.Count, "started rdc");
        Assert.AreEqual(0, prompts.PortResults.Count, "told how a port ended");
        Assert.AreEqual(0, prompts.PortsShown, "left the porting window open");
    }

    [TestMethod]
    public async Task A_UserForm_is_ported_once_the_user_agrees_by_rdc_port_on_its_file_told_the_platform_s_root()
    {
        machine.Output = "Forms ported: 1 of 1. Warnings: 0.";
        machine.Running = () => Assert.AreEqual(1, prompts.PortsShown, "the port runs under its window");

        await Command().RunAsync();

        Assert.AreEqual("Entry.frm", prompts.PortAsked.Single());
        var (executable, arguments, environment) = machine.Runs.Single();
        Assert.AreEqual(Rdc.Executable, executable);
        CollectionAssert.AreEqual(new[] { "port", FormPath }, arguments);
        Assert.AreEqual(Rdc.Root, environment[RDCoreLanguageServerLaunch.PlatformRootEnvironmentVariable]);
        Assert.AreEqual((Strings.PortDone("Entry.frm"), machine.Output), prompts.PortResults.Single());
        Assert.AreEqual(0, prompts.PortsShown, "the window closes with the port");
        Assert.AreEqual(0, prompts.Told.Count);
    }

    [TestMethod]
    public async Task The_last_comparison_is_made_once_the_porting_window_holds_HexIDE()
    {
        await Command().RunAsync();

        Assert.AreEqual(1, machine.Runs.Count);
        Assert.AreEqual(1, shownAsLastCompared, "what is typed between the comparison and the window would be lost");
    }

    [TestMethod]
    [DataRow(1)]
    [DataRow(2)]
    [DataRow(-1)]
    public async Task A_port_that_doesn_t_exit_with_0_is_never_said_to_be_done(int exitCode)
    {
        machine.ExitCode = exitCode;
        machine.Output = "why";

        await Command().RunAsync();

        var expected = exitCode == 1 ? Strings.PortRefused("Entry.frm") : Strings.PortUnfinished("Entry.frm");
        Assert.AreEqual((expected, "why"), prompts.PortResults.Single());
    }

    [TestMethod]
    public async Task A_port_stopped_for_its_length_is_said_not_to_have_finished()
    {
        machine.Failure = new TimeoutException();

        await Command().RunAsync();

        Assert.AreEqual((Strings.PortUnfinished("Entry.frm"), ""), prompts.PortResults.Single());
        Assert.AreEqual(0, prompts.PortsShown, "the window closes with the port");
    }

    [TestMethod]
    public async Task An_rdc_that_can_t_start_is_said_to_be_the_platform_s_fault_and_not_a_port_half_done()
    {
        machine.Failure = new Win32Exception(2);

        await Command().RunAsync();

        Assert.AreEqual(Strings.PlatformRootUnusable(Rdc.Root, Strings.UnexpectedFailure(nameof(Win32Exception))), prompts.PortResults.Single().Message);
    }

    [TestMethod]
    [DataRow(null, DisplayName = "no code window in front")]
    [DataRow("Startup.bas", DisplayName = "a module")]
    [DataRow("Elsewhere.frm", DisplayName = "a form of no open project")]
    public async Task With_no_form_s_code_in_front_the_user_is_told_what_to_open(string? file)
    {
        InFront(file is null ? null : Path.Combine(Root, file));

        await Command().RunAsync();

        AssertRefusedUnasked(Strings.PortNoForm);
    }

    [TestMethod]
    public async Task A_form_of_a_vbp_project_is_not_ported()
    {
        projects.Clear();
        Open("Ledger", Path.Combine(Root, "Ledger.vbp"), (FormPath, UserForm));

        await Command().RunAsync();

        AssertRefusedUnasked(Strings.PortNoForm);
    }

    [TestMethod]
    public async Task A_VB6_form_is_refused_for_what_it_is_before_anything_else_is_looked_at()
    {
        files[FormPath] = Encoding.ASCII.GetBytes(VisualBasic6Form);
        Hold(ModulePath, Module + "' typed");
        using var command = Command();
        host.Events.RunStarted += Raise.Event<Action>();

        await command.RunAsync();

        AssertRefusedUnasked(Strings.PortVisualBasic6Form("Entry.frm"));
        Assert.AreEqual(0, searches, "looked for a platform");
    }

    [TestMethod]
    public async Task While_a_program_runs_no_form_is_ported_and_once_it_ends_one_is()
    {
        using var command = Command();
        host.Events.RunStarted += Raise.Event<Action>();

        await command.RunAsync();

        AssertRefusedUnasked(Strings.PortWhileRunning);

        host.Events.RunStopped += Raise.Event<Action>();
        await command.RunAsync();

        Assert.AreEqual(1, machine.Runs.Count);
    }

    [TestMethod]
    [DataRow("Entry.frm")]
    [DataRow("Startup.bas")]
    public async Task A_module_of_the_project_with_unsaved_changes_refuses_the_port_by_name(string file)
    {
        var path = Path.Combine(Root, file);
        Hold(path, Encoding.ASCII.GetString(files[path]) + "' typed");

        await Command().RunAsync();

        AssertRefusedUnasked(Strings.PortUnsaved(file));
    }

    [TestMethod]
    public async Task Each_unsaved_file_is_named_once()
    {
        files.Remove(ModulePath);
        held.Clear();

        await Command().RunAsync();

        // HexIDE gives the text of neither, and one has no file: neither is known to be saved.
        AssertRefusedUnasked(Strings.PortUnsaved("Entry.frm, Startup.bas"));
    }

    [TestMethod]
    public async Task A_file_that_can_t_be_read_is_not_taken_to_be_saved()
    {
        files.Remove(ModulePath);

        await Command().RunAsync();

        AssertRefusedUnasked(Strings.PortUnsaved("Startup.bas"));
    }

    [TestMethod]
    public async Task Unsaved_changes_another_open_project_holds_to_a_file_of_the_project_refuse_the_port_and_its_own_files_don_t()
    {
        var own = Path.Combine(Root, "..", "Other", "Own.bas");
        Open("Other", Path.Combine(Root, "..", "Other", ".rdproj"), (ModulePath, Module), (own, Module));
        Hold(own, "typed", "Other");
        var command = Command();

        await command.RunAsync();
        Assert.AreEqual(1, machine.Runs.Count, "only the other project's own file is unsaved");

        Hold(ModulePath, "typed", "Other");
        await command.RunAsync();

        Assert.AreEqual(Strings.PortUnsaved("Startup.bas"), prompts.Told.Single());
        Assert.AreEqual(1, machine.Runs.Count);
    }

    // A module as it is on disk, and the text HexIDE holds of it once it has opened it.
    private static IEnumerable<object[]> SavedModules()
    {
        const string accents = "' été à Noël\r\n";
        const string wide = "' cœur…\r\n";
        var ansi = Vb6TextEncoding.Ansi.GetEncoding();
        var bom = Encoding.UTF8.GetPreamble();
        yield return ["the machine's ANSI code page", ansi.GetBytes("' \u00e9\r\n"), "' \u00e9\r\n"];
        yield return ["UTF-8 with a byte order mark", (byte[])[.. bom, .. Encoding.UTF8.GetBytes(accents)], accents];
        yield return ["UTF-8 with no byte order mark, which a character above U+00FF tells", Encoding.UTF8.GetBytes(wide), wide];
        // HexIDE takes these bytes for the ANSI code page's.
        yield return ["UTF-8 with no byte order mark, which nothing tells", Encoding.UTF8.GetBytes("' \u00e9\r\n"),
            ansi.GetString(Encoding.UTF8.GetBytes("' \u00e9\r\n"))];
        yield return ["LF line endings, held as CRLF", Encoding.ASCII.GetBytes(Module.Replace("\r\n", "\n")), Module];
        yield return ["CRLF line endings, held as LF", Encoding.ASCII.GetBytes(Module), Module.Replace("\r\n", "\n")];
    }

    [TestMethod]
    [DynamicData(nameof(SavedModules))]
    public async Task A_saved_module_never_refuses_the_port_whatever_its_encoding_and_line_endings(string file, byte[] bytes, string text)
    {
        files[ModulePath] = bytes;
        Hold(ModulePath, text);

        await Command().RunAsync();

        Assert.AreEqual(1, machine.Runs.Count, $"{file}: {string.Join(" ", prompts.Told)}");
    }

    [TestMethod]
    public async Task A_port_the_user_doesn_t_agree_to_starts_nothing()
    {
        prompts.PortAnswer = false;

        await Command().RunAsync();

        Assert.AreEqual(1, prompts.PortAsked.Count);
        Assert.AreEqual(0, searches, "looked for a platform");
        Assert.AreEqual(0, prompts.Told.Count);
        AssertNothingStarted();
    }

    [TestMethod]
    public async Task A_change_made_while_the_user_is_asked_refuses_the_port_before_a_platform_is_looked_for()
    {
        prompts.PortAsking = () => Hold(ModulePath, Module + "' typed");

        await Command().RunAsync();

        Assert.AreEqual(Strings.PortUnsaved("Startup.bas"), prompts.Told.Single());
        Assert.AreEqual(0, searches, "looked for a platform");
        AssertNothingStarted();
    }

    [TestMethod]
    [DataRow("typed")]
    [DataRow("run")]
    [DataRow("closed")]
    public async Task What_the_user_does_while_the_platform_is_obtained_refuses_the_port(string what)
    {
        findRdc = () =>
        {
            switch (what)
            {
                case "typed":
                    Hold(ModulePath, Module + "' typed");
                    break;
                case "run":
                    host.Events.RunStarted += Raise.Event<Action>();
                    break;
                default:
                    projects.Clear();
                    break;
            }
            return Task.FromResult(Rdc);
        };

        await Command().RunAsync();

        Assert.AreEqual(what switch
        {
            "typed" => Strings.PortUnsaved("Startup.bas"),
            "run" => Strings.PortWhileRunning,
            _ => Strings.PortNoForm,
        }, prompts.Told.Single());
        AssertNothingStarted();
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task With_no_platform_nothing_starts_and_the_user_is_told_why_unless_they_declined_it(bool declined)
    {
        findRdc = () => Task.FromException<PlatformRdc>(new PlatformUnavailableException("why") { Declined = declined });

        await Command().RunAsync();

        CollectionAssert.AreEqual(declined ? [] : new[] { "why" }, prompts.Told);
        AssertNothingStarted();
    }

    // RDCore 0.6.1 can delete a .frx that still holds data. A prerelease of the lowest version has the cure, as its release has.
    [TestMethod]
    [DataRow("0.6.1", false)]
    [DataRow("0.6.1-alpha", false)]
    [DataRow("0.6.2-alpha", true)]
    [DataRow("0.6.2", true)]
    [DataRow("0.7.0-alpha", true)]
    [DataRow(null, true, DisplayName = "a development build that names no version")]
    public async Task An_RDCore_that_can_delete_data_it_didn_t_carry_over_never_ports_a_form(string? version, bool ports)
    {
        var rdc = Rdc with { Version = version is null ? null : PlatformVersion.Parse(version) };
        findRdc = () => Task.FromResult(rdc);

        await Command().RunAsync();

        if (ports)
        {
            Assert.AreEqual(1, machine.Runs.Count, string.Join(" ", prompts.Told));
            return;
        }
        Assert.AreEqual(Strings.PortNeedsNewerRDCore(PortFormCommand.LowestRDCore.Text, version!, Rdc.Root), prompts.Told.Single());
        AssertNothingStarted();
    }

    [TestMethod]
    public void Chosen_again_while_a_port_goes_on_the_command_does_nothing()
    {
        var ui = new UiThread();
        var platform = new TaskCompletionSource<PlatformRdc>();
        findRdc = () => platform.Task;
        var command = Command();

        var first = ui.Run(command.RunAsync);
        ui.Run(command.RunAsync);
        Assert.AreEqual(1, prompts.PortAsked.Count);

        platform.SetResult(Rdc);
        ui.Run(() => first);
        ui.Run(command.RunAsync);

        Assert.AreEqual(2, machine.Runs.Count, "one port each time the command was chosen with none going on");
    }

    // HexIDE's UI thread holds a lock while it gives a module's text, and freezes when the port runs before it lets go.
    [TestMethod]
    public void No_part_of_the_port_runs_inside_HexIDE_s_call_that_gives_a_module_s_text()
    {
        var ui = new UiThread();
        host.Editor.TryGetDocument(Arg.Any<string>(), Arg.Any<string?>()).Returns(call =>
        {
            var given = new TaskCompletionSource<AddinDocumentResult>();
            var document = held[(call.ArgAt<string?>(1), call.ArgAt<string>(0))];
            ui.Post(_ =>
            {
                var before = Done();
                given.SetResult(new AddinDocumentResult(document));
                Assert.AreEqual(before, Done(), "went on inside HexIDE's call");
            }, null);
            return given.Task;
        });
        SynchronizationContext? portedOn = null;
        machine.Running = () => portedOn = SynchronizationContext.Current;

        var port = ui.Run(Command().RunAsync);

        Assert.IsTrue(port.IsCompletedSuccessfully, "the port ends");
        Assert.AreSame(ui, portedOn, "the port left HexIDE's UI thread");
        Assert.AreEqual(Strings.PortDone("Entry.frm"), prompts.PortResults.Single().Message);

        (int Asked, int Searches, int Shown, int Runs) Done() => (prompts.PortAsked.Count, searches, prompts.PortsShown, machine.Runs.Count);
    }

    // A UI thread's jobs, run one after the other on the test's own thread.
    private sealed class UiThread : SynchronizationContext
    {
        private readonly Queue<(SendOrPostCallback Job, object? State)> jobs = [];

        public override void Post(SendOrPostCallback d, object? state) => jobs.Enqueue((d, state));

        // Runs the work, then every job, until there are none left.
        public Task Run(Func<Task> work)
        {
            var was = Current;
            SetSynchronizationContext(this);
            try
            {
                var running = work();
                while (jobs.TryDequeue(out var next))
                {
                    next.Job(next.State);
                }
                return running;
            }
            finally
            {
                SetSynchronizationContext(was);
            }
        }
    }

    [TestMethod]
    [DataRow("en")]
    [DataRow("fr-CA")]
    public void The_question_names_each_file_the_port_renames_creates_or_deletes(string culture)
    {
        var was = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = new CultureInfo(culture);
        try
        {
            var question = Strings.PortQuestion("Entry.frm");

            foreach (var file in new[] { "Entry.frm", "Entry.rdform", "Entry.xaml", "Entry.frx" })
            {
                Assert.Contains(file, question);
            }
        }
        finally
        {
            CultureInfo.CurrentUICulture = was;
        }
    }
}
