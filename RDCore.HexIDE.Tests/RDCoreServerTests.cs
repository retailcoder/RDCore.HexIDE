using System.Globalization;
using System.Text.Json;
using HexIDE.Addins;
using HexIDE.Lsp;
using NSubstitute;
using RDCore.HexIDE.Designer;
using RDCore.HexIDE.Platform;
using RDCore.HexIDE.Resources;
using RDCore.HexIDE.Server;
using RDCore.PlatformInstaller;
using RDCore.PlatformInstaller.Tests;
using RDCore.SDK.Client;
using RDCore.SDK.Platform;
using RDCore.SDK.Semantics.Refactoring;
using RDCore.UnitTesting.Protocol;
using StreamJsonRpc;

namespace RDCore.HexIDE.Tests;

[TestClass]
public sealed class RDCoreServerTests : IDisposable
{
    private readonly string folder = TempFolders.New("rdcore-addin-");
    private readonly IHexIdeHost host = Substitute.For<IHexIdeHost>();
    private readonly IAddinServerConnection connection = Substitute.For<IAddinServerConnection>();
    private readonly Prompts prompts = new();
    private AddinLanguageServer? registered;

    public RDCoreServerTests()
    {
        host.RegisterLanguageServer(Arg.Do<AddinLanguageServer>(server => registered = server)).Returns(connection);
    }

    public TestContext TestContext { get; set; } = null!;

    public void Dispose()
    {
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (DirectoryNotFoundException)
        {
            // Nothing was written.
        }
    }

    private string ProjectFile(string project = "Ledger") => Path.Combine(folder, project, ".rdproj");

    // A built platform, as a development override names one.
    private string BuiltPlatform()
    {
        var root = Path.Combine(folder, "rdcore-dev");
        Directory.CreateDirectory(Path.Combine(root, "RDCore.LanguageServer"));
        File.WriteAllText(Path.Combine(root, "rdcore.json"), """{ "langService": "RDCore.LanguageServer/RDCore.LanguageServer.exe" }""");
        File.WriteAllText(Path.Combine(root, "RDCore.LanguageServer", "RDCore.LanguageServer.exe"), "");
        return root;
    }

    private RDCoreServer Server(string? platformRoot = null, FakeGitHub? github = null)
    {
        var installer = new PlatformInstaller.PlatformInstaller(new PlatformInstallerOptions
        {
            Root = Path.Combine(folder, "installed"),
            Channel = ReleaseChannel.Preview,
            RuntimeIdentifier = "win-x64",
        }, new HttpClient(github ?? new FakeGitHub()));
        return new RDCoreServer(host, new PlatformSource(new AddinSettings { PlatformRoot = platformRoot }, Path.Combine(folder, "settings.json"),
            installer, prompts, new FakeMachine()), prompts);
    }

    [TestMethod]
    public async Task The_first_RDCore_project_registers_the_server_to_run_from_its_platform_with_HexIDE_filling_the_rest()
    {
        var root = BuiltPlatform();
        using var server = Server(root);

        await server.ProjectLoadedAsync(ProjectFile());

        Assert.IsNotNull(registered);
        var entry = registered.Entry;
        Assert.AreEqual(RDCoreServer.Id, entry.Id);
        Assert.AreEqual(Path.Combine(root, "RDCore.LanguageServer", "RDCore.LanguageServer.exe"), entry.Command);
        Assert.AreEqual(Path.Combine(root, "RDCore.LanguageServer"), entry.WorkingDirectory);
        Assert.AreEqual(root, entry.Environment![RDCoreLanguageServerLaunch.PlatformRootEnvironmentVariable]);
        Assert.AreEqual("pipe", entry.Transport);
        Assert.AreEqual("connect", entry.PipeRole);
        Assert.IsTrue(entry.PipeName!.StartsWith("rdc-", StringComparison.Ordinal) && entry.PipeName.Length <= PlatformPipeName.MaxLength,
            $"a pipe name the platform makes, short enough for a macOS socket path: {entry.PipeName}");
        CollectionAssert.AreEqual(
            new[] { "--pipe-name", "{pipe}", "--workspace", "{workspaceUri}", "--client-process-id", "{pid}" }, entry.Arguments!.List);
        // RD-VBA's modules, the code of an RDForms form among them, VB6's designed modules, and VBScript's scripts.
        CollectionAssert.AreEquivalent(new[] { ".bas", ".cls", ".frm", ".doccls", ".rdform", ".ctl", ".pag", ".dob", ".vbs" }, entry.Extensions);
        Assert.AreEqual("vba", entry.LanguageId, "one entry for every module the server takes, a script too: the server tells a script by its extension");
        Assert.AreEqual(RDCoreServer.BeforeLaunchTimeout, registered.BeforeLaunchTimeout);
        Assert.AreEqual("rdcore/", registered.MessagePrefix);
        CollectionAssert.AreEquivalent(
            new[]
            {
                RDCorePlatformProtocol.SessionMessageBox, RDCorePlatformProtocol.SessionInputBox,
                RDCorePlatformProtocol.RubberduckIndenterSettings, RDCorePlatformProtocol.RubberduckIndenterSettingsApply,
                RDCorePlatformProtocol.ListSettingValue,
                TestRequests.Result,
            },
            registered.ServerMethods.Keys.ToArray(), "every server-to-client method RDCore's protocol has, and the test results it relays");
        Assert.AreEqual("rdcore.", registered.CommandPrefix);
        CollectionAssert.AreEquivalent(new[] { RefactoringCommands.Rename, RefactoringCommands.GoToLocation, RefactoringCommands.ShowReferences },
            registered.ClientCommands.Keys.ToArray(), "the client-side commands RDCore's code actions and code lenses send");
        Assert.AreSame(connection, server.Connection);
    }

    [TestMethod]
    public async Task The_server_shares_VB6_modules_with_HexIDE_s_bundled_VB6_server_and_ranks_above_it()
    {
        using var server = Server(BuiltPlatform());

        await server.ProjectLoadedAsync(ProjectFile());

        var entry = registered!.Entry;
        // HexIDE offers a document to every server that claims its extension.
        CollectionAssert.AreEquivalent(new[] { ".bas", ".cls", ".frm", ".ctl", ".pag", ".dob" },
            entry.Extensions!.Intersect(DocumentLanguage.Vb6Extensions, StringComparer.OrdinalIgnoreCase).ToArray(),
            "the modules both servers are offered: a Designer (.dsr) isn't a module, and stays the bundled server's alone");
        Assert.IsTrue(DocumentLanguage.EstablishesVb6(entry.Extensions!, entry.LanguageId),
            "HexIDE offers a project's class modules only to a server that serves VB6");
        Assert.IsTrue(entry.Priority > LanguageServerRegistration.BundledPriority,
            "where HexIDE takes one server's answer (hover, definition, rename, formatting), it takes RDCore's");
    }

    [TestMethod]
    public async Task A_claimed_command_runs_on_the_connection_HexIDE_gave_the_registration()
    {
        using var server = Server(BuiltPlatform());
        await server.ProjectLoadedAsync(ProjectFile());
        connection.StartRenameAsync(default!, default!, default).ReturnsForAnyArgs(true);
        var arguments = JsonDocument.Parse("""["file:///C:/Ledger/Module1.bas", { "line": 4, "character": 12 }]""").RootElement.EnumerateArray().ToArray();

        await registered!.ClientCommands[RefactoringCommands.Rename](arguments, TestContext.CancellationToken);

        await connection.Received(1).StartRenameAsync("file:///C:/Ledger/Module1.bas", new global::HexIDE.Lsp.Messages.Position(4, 12), Arg.Any<CancellationToken>());
    }

    [TestMethod]
    public async Task A_project_that_isn_t_an_RDCore_project_registers_nothing()
    {
        using var server = Server(BuiltPlatform());

        await server.ProjectLoadedAsync(Path.Combine(folder, "Ledger", "Ledger.vbp"));
        await server.ProjectLoadedAsync(Path.Combine(folder, "Ledger", "Ledger.rdproj"));

        host.DidNotReceiveWithAnyArgs().RegisterLanguageServer(default!);
    }

    [TestMethod]
    public async Task The_server_stays_while_an_RDCore_project_is_open_and_goes_with_the_last_one()
    {
        using var server = Server(BuiltPlatform());

        await server.ProjectLoadedAsync(ProjectFile("Ledger"));
        await server.ProjectLoadedAsync(ProjectFile("Invoices"));
        server.ProjectUnloaded(ProjectFile("Ledger"));
        connection.DidNotReceive().Dispose();
        server.ProjectUnloaded(ProjectFile("Invoices"));

        host.ReceivedWithAnyArgs(1).RegisterLanguageServer(default!);
        connection.Received(1).Dispose();
        Assert.IsNull(server.Connection);
    }

    // No server runs before a module is opened. The one that starts answers the designer's version with initialize, which an add-in doesn't see: it
    // has the request for a new form, or it hasn't.
    [TestMethod]
    [DataRow("answers", true)]
    [DataRow("refuses", true)]
    [DataRow("lacks", false)]
    public async Task New_Form_is_in_the_Add_Ins_menu_and_the_commands_while_a_project_is_open_unless_its_server_lacks_it(string newForm, bool offered)
    {
        using var server = Server(BuiltPlatform());
        var item = Substitute.For<IDisposable>();
        var command = Substitute.For<IDisposable>();
        AddinTitle? title = null;
        host.Menus.Add("AddIns/RDCore", Arg.Do<AddinTitle>(given => title = given), Arg.Any<object?>(), Arg.Any<Action>(), Arg.Any<Func<bool>?>()).Returns(item);
        host.RegisterCommand(NewFormMenu.CommandId, Arg.Any<AddinTitle>(), Arg.Any<Action>(), Arg.Any<string?>(), Arg.Any<Func<bool>?>()).Returns(command);
        using var menu = new NewFormMenu(host, server, () => { }, change => change());
        await server.ProjectLoadedAsync(ProjectFile());
        var unknown = await StandInDesigner.UnknownAsync(RDCorePlatformProtocol.DesignerNewForm);
        connection.RequestAsync(default!, default, default, default).ReturnsForAnyArgs(JsonDocument.Parse("{}").RootElement);
        connection.IsRunning.Returns(true);
        if (newForm != "answers")
        {
            connection.RequestAsync(RDCorePlatformProtocol.DesignerNewForm, Arg.Any<JsonElement?>(), Arg.Any<TimeSpan?>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromException<JsonElement?>(newForm == "lacks" ? unknown : new RemoteInvocationException("no folder", -32000, errorData: null)));
        }

        Assert.AreEqual(("New Form...", "Nouveau formulaire..."), (title?.Text, title?.Translations?["fr"]), "before the server has started");
        Assert.IsNull(server.Designer, "HexIDE says the server runs before the add-in has its connection");
        await registered!.AfterStart!(connection, TestContext.CancellationToken);

        Assert.IsNotNull(server.Designer);
        Assert.AreEqual(offered, server.MakesForms);
        item.Received(offered ? 0 : 1).Dispose();
        server.ProjectUnloaded(ProjectFile());
        Assert.IsFalse(server.MakesForms);
        item.Received(1).Dispose();
        command.Received(1).Dispose();
    }

    [TestMethod]
    public async Task After_each_start_the_add_in_says_hello_to_the_platform_over_HexIDE_s_connection()
    {
        using var server = Server(BuiltPlatform());
        await server.ProjectLoadedAsync(ProjectFile());
        connection.RequestAsync(default!, default, default, default).ReturnsForAnyArgs(JsonDocument.Parse("{}").RootElement);

        await registered!.AfterStart!(connection, TestContext.CancellationToken);

        await connection.Received(1).RequestAsync(RDCorePlatformProtocol.PlatformInitialize, Arg.Any<JsonElement?>(),
            Timeout.InfiniteTimeSpan, Arg.Any<CancellationToken>());
    }

    // A code action that disables a diagnostic asks the add-in to list it, which it writes in the server's settings in HexIDE.
    [TestMethod]
    public async Task The_add_in_says_it_lists_a_setting_s_value_and_writes_the_server_s_settings_when_asked()
    {
        using var server = Server(BuiltPlatform());
        await server.ProjectLoadedAsync(ProjectFile());
        JsonElement? hello = null;
        connection.RequestAsync(default!, default, default, default).ReturnsForAnyArgs(call =>
        {
            if (call.ArgAt<string>(0) == RDCorePlatformProtocol.PlatformInitialize)
            {
                hello = call.ArgAt<JsonElement?>(1)?.Clone();
            }

            return JsonDocument.Parse("{}").RootElement;
        });
        JsonElement? stored = null;
        connection.SetSettingsAsync(Arg.Do<JsonElement>(settings => stored = settings.Clone()), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);

        await registered!.AfterStart!(connection, TestContext.CancellationToken);
        var answer = await registered.ServerMethods[RDCorePlatformProtocol.ListSettingValue](
            JsonDocument.Parse("""{ "key": "Analysis.DisabledDiagnostics", "value": "RDC01001", "scope": 0 }""").RootElement, TestContext.CancellationToken);

        Assert.IsTrue(Property(hello!.Value, "listSettingValue") is { } capability && Property(capability, "isSupported")?.GetBoolean() == true,
            hello.Value.GetRawText());
        Assert.IsTrue(Property(answer!.Value, "applied")?.GetBoolean());
        Assert.AreEqual("""{"rdcore":{"Analysis":{"DisabledDiagnostics":["RDC01001"]}}}""", stored?.GetRawText());
    }

    // The property of that name anywhere in the element, compared without regard to case.
    private static JsonElement? Property(JsonElement element, string name)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    return property.Value;
                }

                if (Property(property.Value, name) is { } found)
                {
                    return found;
                }
            }
        }

        return element.ValueKind == JsonValueKind.Array ? element.EnumerateArray().Select(item => Property(item, name)).FirstOrDefault(found => found is not null) : null;
    }

    [TestMethod]
    public async Task With_no_platform_the_newest_release_is_downloaded_once_the_user_agrees_and_the_server_runs_from_it()
    {
        var github = new FakeGitHub().Release("v0.1.0-alpha", prerelease: true);
        prompts.Answer = true;
        using var server = Server(github: github);

        await server.ProjectLoadedAsync(ProjectFile());

        Assert.AreEqual("0.1.0-alpha", prompts.Asked.Single().Version.Text);
        Assert.IsNotNull(registered);
        StringAssert.StartsWith(registered.Entry.Command, Path.Combine(folder, "installed", "versions", "0.1.0-alpha"));
        Assert.IsTrue(prompts.InstallShown);
    }

    [TestMethod]
    public async Task A_declined_download_downloads_nothing_and_registers_nothing_and_says_nothing_more()
    {
        var github = new FakeGitHub().Release("v0.1.0");
        prompts.Answer = false;
        using var server = Server(github: github);

        await server.ProjectLoadedAsync(ProjectFile());

        Assert.AreEqual(1, prompts.Asked.Count);
        Assert.IsFalse(github.Requests.Any(request => request.AbsolutePath.EndsWith(".zip")));
        host.DidNotReceiveWithAnyArgs().RegisterLanguageServer(default!);
        Assert.AreEqual(0, prompts.Told.Count);
    }

    [TestMethod]
    public async Task With_no_release_to_download_the_user_is_told_and_nothing_is_registered()
    {
        using var server = Server(github: new FakeGitHub());

        await server.ProjectLoadedAsync(ProjectFile());

        Assert.AreEqual(0, prompts.Asked.Count);
        Assert.AreEqual(1, prompts.Told.Count);
        host.DidNotReceiveWithAnyArgs().RegisterLanguageServer(default!);
    }

    [TestMethod]
    public async Task A_project_closed_while_the_user_is_asked_downloads_nothing_whatever_the_answer()
    {
        var github = new FakeGitHub().Release("v0.1.0");
        prompts.Pending = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var server = Server(github: github);

        var loading = server.ProjectLoadedAsync(ProjectFile());
        server.ProjectUnloaded(ProjectFile());
        prompts.Pending.SetResult(true);
        await Assert.ThrowsAsync<OperationCanceledException>(() => loading);

        Assert.IsFalse(github.Requests.Any(request => request.AbsolutePath.EndsWith(".zip")));
        Assert.IsFalse(Directory.Exists(Path.Combine(folder, "installed")), "nothing was installed, nor begun");
        host.DidNotReceiveWithAnyArgs().RegisterLanguageServer(default!);
    }

    [TestMethod]
    public async Task A_platform_root_that_isn_t_one_is_reported_and_registers_nothing()
    {
        Directory.CreateDirectory(Path.Combine(folder, "empty"));
        using var server = Server(Path.Combine(folder, "empty"));

        await server.ProjectLoadedAsync(ProjectFile());

        Assert.AreEqual(1, prompts.Told.Count);
        host.DidNotReceiveWithAnyArgs().RegisterLanguageServer(default!);
        Assert.AreEqual(ServerOutlook.NotSetUp, server.Outlook);
    }

    // What New Form says at once, rather than wait for a server that isn't coming.
    [TestMethod]
    public async Task A_start_that_fails_is_noted_until_one_succeeds()
    {
        var root = BuiltPlatform();
        using var server = Server(root);
        await server.ProjectLoadedAsync(ProjectFile());
        Assert.AreEqual(ServerOutlook.Coming, server.Outlook);

        connection.RequestAsync(default!, default, default, default).ReturnsForAnyArgs(Task.FromException<JsonElement?>(new IOException("gone")));
        await Assert.ThrowsAsync<Exception>(() => registered!.AfterStart!(connection, TestContext.CancellationToken));
        Assert.AreEqual(ServerOutlook.FailedToStart, server.Outlook, "the hello failed");

        connection.RequestAsync(default!, default, default, default).ReturnsForAnyArgs(JsonDocument.Parse("{}").RootElement);
        await registered!.AfterStart!(connection, TestContext.CancellationToken);
        Assert.AreEqual(ServerOutlook.Coming, server.Outlook);

        Directory.Delete(Path.Combine(root, "RDCore.LanguageServer"), recursive: true);
        await Assert.ThrowsAsync<InvalidOperationException>(() => registered!.BeforeLaunch!(TestContext.CancellationToken));
        Assert.AreEqual(ServerOutlook.FailedToStart, server.Outlook, "the gate before the launch failed");

        server.ProjectUnloaded(ProjectFile());
        Assert.AreEqual(ServerOutlook.Coming, server.Outlook);
    }

    [TestMethod]
    [DataRow("no folder")]
    [DataRow("no manifest")]
    [DataRow("no language server named")]
    [DataRow("no language server there")]
    public async Task Why_a_platform_root_can_t_be_used_is_told_in_the_user_s_language_and_not_in_the_exception_s(string flaw)
    {
        var root = BuiltPlatform();
        switch (flaw)
        {
            case "no folder":
                Directory.Delete(root, recursive: true);
                break;
            case "no manifest":
                File.Delete(Path.Combine(root, "rdcore.json"));
                break;
            case "no language server named":
                File.WriteAllText(Path.Combine(root, "rdcore.json"), "{}");
                break;
            case "no language server there":
                Directory.Delete(Path.Combine(root, "RDCore.LanguageServer"), recursive: true);
                break;
        }

        var before = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = new CultureInfo("fr-CA");
        try
        {
            using var server = Server(root);
            await server.ProjectLoadedAsync(ProjectFile());

            var reason = flaw switch
            {
                "no folder" => Strings.FolderMissing,
                "no manifest" => Strings.NoManifest,
                "no language server named" => Strings.ManifestUnusable,
                _ => Strings.LanguageServerMissing,
            };
            Assert.AreEqual(Strings.PlatformRootUnusable(root, reason), prompts.Told.Single());
            StringAssert.StartsWith(prompts.Told[0], "La plateforme RDCore");
            host.DidNotReceiveWithAnyArgs().RegisterLanguageServer(default!);
        }
        finally
        {
            CultureInfo.CurrentUICulture = before;
        }
    }

    [TestMethod]
    public async Task A_project_reopened_while_the_user_is_asked_is_asked_nothing_more_and_gets_the_one_server()
    {
        var github = new FakeGitHub().Release("v0.1.0");
        prompts.Pending = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var server = Server(github: github);

        var first = server.ProjectLoadedAsync(ProjectFile());
        server.ProjectUnloaded(ProjectFile());
        var again = server.ProjectLoadedAsync(ProjectFile());
        prompts.Pending.SetResult(true);
        await Assert.ThrowsAsync<OperationCanceledException>(() => first);
        await again;

        Assert.AreEqual(1, prompts.Asked.Count, "one question, for both");
        host.ReceivedWithAnyArgs(1).RegisterLanguageServer(default!);
    }

    [TestMethod]
    public async Task Not_now_holds_until_HexIDE_restarts()
    {
        prompts.Answer = false;
        using var server = Server(github: new FakeGitHub().Release("v0.1.0"));

        await server.ProjectLoadedAsync(ProjectFile());
        server.ProjectUnloaded(ProjectFile());
        await server.ProjectLoadedAsync(ProjectFile("Invoices"));

        Assert.AreEqual(1, prompts.Asked.Count);
        host.DidNotReceiveWithAnyArgs().RegisterLanguageServer(default!);
        Assert.AreEqual(ServerOutlook.NotSetUp, server.Outlook);
    }

    [TestMethod]
    public async Task A_server_HexIDE_won_t_take_is_reported_to_the_user()
    {
        host.RegisterLanguageServer(Arg.Any<AddinLanguageServer>()).Returns(_ => throw new InvalidOperationException("the id is taken"));
        using var server = Server(BuiltPlatform());

        await server.ProjectLoadedAsync(ProjectFile());

        Assert.AreEqual(Strings.ServerNotRegistered("the id is taken"), prompts.Told.Single());
        Assert.IsNull(server.Connection);
        Assert.AreEqual(ServerOutlook.NotSetUp, server.Outlook);
    }

    [TestMethod]
    public async Task An_assembly_missing_from_the_add_in_is_reported_to_the_user_by_name()
    {
        host.RegisterLanguageServer(Arg.Any<AddinLanguageServer>()).Returns(_ => throw MissingAssembly());
        using var server = Server(BuiltPlatform());

        await server.ProjectLoadedAsync(ProjectFile());

        Assert.AreEqual(Strings.ServerNotSetUp(Strings.AddinIncomplete("OmniSharp.Extensions.LanguageProtocol")), prompts.Told.Single());
        Assert.IsNull(server.Connection);
        Assert.AreEqual(ServerOutlook.NotSetUp, server.Outlook);
    }

    // Only Windows keeps a file that is open from being deleted, which is how this sees the lease.
    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    public async Task A_server_the_add_in_fails_to_set_up_holds_no_installed_version()
    {
        prompts.Answer = true;
        host.RegisterLanguageServer(Arg.Any<AddinLanguageServer>()).Returns(_ => throw MissingAssembly());
        using var server = Server(github: new FakeGitHub().Release("v0.1.0"));

        await server.ProjectLoadedAsync(ProjectFile());

        File.Delete(Path.Combine(folder, "installed", "versions", "0.1.0", "rdcore.json"));
    }

    // What .NET throws where a type that needs an assembly the package doesn't carry first initializes.
    private static TypeInitializationException MissingAssembly() => new("RDCore.SDK.Workspace.SupportedLanguages", new FileNotFoundException(
        "Could not load file or assembly 'OmniSharp.Extensions.LanguageProtocol, Version=0.19.0.0, Culture=neutral, PublicKeyToken=null'.",
        "OmniSharp.Extensions.LanguageProtocol, Version=0.19.0.0, Culture=neutral, PublicKeyToken=null"));

    // Only Windows keeps a file that is open from being deleted, which is how this sees the lease.
    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    public async Task The_installed_version_a_server_is_registered_from_is_held_until_the_server_goes()
    {
        prompts.Answer = true;
        using var server = Server(github: new FakeGitHub().Release("v0.1.0"));
        await server.ProjectLoadedAsync(ProjectFile());
        var manifest = Path.Combine(folder, "installed", "versions", "0.1.0", "rdcore.json");

        Assert.ThrowsExactly<IOException>(() => File.Delete(manifest));
        server.ProjectUnloaded(ProjectFile());
        File.Delete(manifest);
    }

    // The lease is what would keep the version's folder from being replaced, and only Windows enforces it against a plain delete.
    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    public async Task A_held_version_that_lost_its_language_server_is_deployed_again_before_the_server_starts_and_held_again()
    {
        prompts.Answer = true;
        using var server = Server(github: new FakeGitHub().Release("v0.1.0"));
        await server.ProjectLoadedAsync(ProjectFile());
        var version = Path.Combine(folder, "installed", "versions", "0.1.0");
        File.Delete(Path.Combine(version, "RDCore.LanguageServer", "RDCore.LanguageServer.exe"));
        Assert.IsNotNull(registered?.BeforeLaunch);

        await registered.BeforeLaunch(TestContext.CancellationToken);

        Assert.IsTrue(File.Exists(Path.Combine(version, "RDCore.LanguageServer", "RDCore.LanguageServer.exe")));
        Assert.ThrowsExactly<IOException>(() => File.Delete(Path.Combine(version, "rdcore.json")), "held again");
    }
}
