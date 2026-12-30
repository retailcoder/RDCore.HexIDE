using HexIDE.Addins;
using HexIDE.Lsp;
using RDCore.HexIDE.Platform;
using RDCore.HexIDE.Resources;
using RDCore.HexIDE.Testing;
using RDCore.SDK.Client;
using RDCore.SDK.Platform;
using RDCore.SDK.Platform.Protocol;
using RDCore.SDK.Workspace;
using StreamJsonRpc;

namespace RDCore.HexIDE.Server;

/// <summary>
/// Whether RDCore's language server, when it isn't running, is still to be expected. HexIDE tells an add-in of no start that fails: this is what the
/// add-in sees of one.
/// </summary>
internal enum ServerOutlook
{
    /// <summary>It runs, or may yet: it is being set up, or starts with the first module opened.</summary>
    Coming,

    /// <summary>It was never registered in HexIDE: the platform was declined or can't be used.</summary>
    NotSetUp,

    /// <summary>Its last start failed, before its process was launched or in the add-in's hello. HexIDE doesn't start it again by itself.</summary>
    FailedToStart,
}

/// <summary>
/// RDCore's language server in HexIDE, registered only while an RDCore project (<c>.rdproj</c>) is open: when the first one
/// opens, and taken out when the last one closes. HexIDE's own client keeps the connection; the add-in says hello on it
/// (<c>rdcore/platform/initialize</c>) after each start, and runs the commands RDCore's code actions and code lenses send for the
/// client to run itself (<see cref="ClientCommands"/>).
/// </summary>
/// <remarks>
/// HexIDE fixes a server's launch when it is registered, so the platform it runs from is found, or installed with the user's
/// consent, first (<see cref="PlatformSource"/>). An RDCore project opened while that is under way joins the same
/// registration.
/// </remarks>
internal sealed class RDCoreServer(IHexIdeHost host, PlatformSource platform, IUserPrompts prompts) : IDisposable
{
    /// <summary>The registration's id in HexIDE's Language Servers window.</summary>
    public const string Id = "rdcore";

    /// <summary>A start that has to deploy the platform again may download it whole, which takes a while on a slow link.</summary>
    public static readonly TimeSpan BeforeLaunchTimeout = TimeSpan.FromMinutes(15);

    private readonly HashSet<string> openProjects = new(WorkspacePaths.Comparer);
    private readonly object leasing = new();
    private CancellationTokenSource? registering;
    private IAddinServerConnection? connection;
    private RDCorePlatformClient? designer;
    private TestClient? tests;
    private IDisposable? lease;
    private bool disposed;

    /// <summary>The connection while the server is registered; null otherwise.</summary>
    public IAddinServerConnection? Connection => connection;

    /// <summary>
    /// The form designer's requests on the connection while the server runs and knows the add-in; null otherwise.
    /// </summary>
    public RDCorePlatformClient? Designer => connection is { IsRunning: true } ? designer : null;

    /// <summary>
    /// Whether the server, when it isn't running, is still to be expected. A process HexIDE fails to launch isn't seen.
    /// </summary>
    public ServerOutlook Outlook { get; private set; }

    /// <summary>
    /// Whether an RDCore project is open whose server can make new forms. One that hasn't started is taken to, as HexIDE starts it with the first
    /// module opened; one that has started and lacks the request, which came with RDCore 0.7.3, doesn't.
    /// </summary>
    public bool MakesForms { get; private set; }

    /// <summary>
    /// <see cref="MakesForms"/> changed. Raised on any thread.
    /// </summary>
    public event Action? MakesFormsChanged;

    /// <summary>
    /// The unit testing extension's test protocol on the connection while the server runs; null otherwise.
    /// </summary>
    public TestClient? Tests => connection is { IsRunning: true } ? tests : null;

    /// <summary>Whether <paramref name="projectPath"/> is an RDCore project's file.</summary>
    public static bool IsRDCoreProject(string projectPath) =>
        string.Equals(Path.GetFileName(projectPath), ProjectFile.FileName, StringComparison.OrdinalIgnoreCase);

    /// <summary>A project opened: the first RDCore project registers the server.</summary>
    public Task ProjectLoadedAsync(string projectPath)
    {
        if (disposed || !IsRDCoreProject(projectPath) || !openProjects.Add(projectPath) || openProjects.Count > 1)
        {
            return Task.CompletedTask;
        }

        SetMakesForms(true);
        return RegisterAsync(projectPath);
    }

    /// <summary>A project closed: the last RDCore project to close takes the server out.</summary>
    public void ProjectUnloaded(string projectPath)
    {
        if (!openProjects.Remove(projectPath) || openProjects.Count > 0)
        {
            return;
        }

        TakeOut();
    }

    private async Task RegisterAsync(string projectPath)
    {
        var attempt = registering = new CancellationTokenSource();
        Outlook = ServerOutlook.Coming;
        var choice = await platform.GetAsync(attempt.Token);
        // Closed while the platform was found or installed: there is nothing to register for.
        if (attempt.IsCancellationRequested || openProjects.Count == 0)
        {
            return;
        }

        if (choice is null)
        {
            Outlook = ServerOutlook.NotSetUp;
            return;
        }

        RDCoreLanguageServerLaunch launch;
        try
        {
            // Held while the server is registered, so no installer removes the version it runs from.
            lease = choice.Installed is { } installed ? SharedPlatformRoot.Hold(installed) : null;
            launch = RDCoreLanguageServerLaunch.Prepare(new RDCoreLanguageServerLaunchOptions
            {
                PlatformRoot = choice.Root,
                Workspace = new Uri(Path.GetDirectoryName(Path.GetFullPath(projectPath)) + Path.DirectorySeparatorChar).AbsoluteUri,
            });
        }
        catch (Exception ex)
        {
            ReleaseLease();
            Failures.Record(ex);
            Outlook = ServerOutlook.NotSetUp;
            await prompts.TellAsync(Strings.PlatformRootUnusable(choice.Root, Failures.Unusable(ex)));
            return;
        }

        try
        {
            var channel = new ConnectionChannel();
            var client = new RDCorePlatformClient(channel);
            // Answered from the start, as the handshake says the add-in expects it.
            client.OnListSettingValue(new SettingsLists(() => connection).ApplyAsync);
            tests = new TestClient(channel);
            var commands = new ClientCommands(() => connection);
            connection = host.RegisterLanguageServer(new AddinLanguageServer(Entry(launch))
            {
                BeforeLaunch = token => BeforeLaunchAsync(choice, token),
                BeforeLaunchTimeout = BeforeLaunchTimeout,
                AfterStart = async (current, token) =>
                {
                    channel.Connect(current);
                    await NotingFailureAsync(() => client.InitializeAsync(CoreServerComponent.LanguageServer,
                        new CorePlatformClientCapabilities { LanguageServer = new() { ListSettingValue = new(IsSupported: true) } }, token));
                    // HexIDE says the server runs before it gives the add-in the connection.
                    if (attempt.IsCancellationRequested)
                    {
                        return;
                    }

                    designer = client;
                    // Not awaited: HexIDE's start of the server doesn't wait for it.
                    _ = AskWhetherItMakesFormsAsync(client, projectPath);
                },
                MessagePrefix = "rdcore/",
                ServerMethods = channel.ServerMethods,
                CommandPrefix = ClientCommands.Prefix,
                ClientCommands = commands.Handlers,
            });
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            // The entry was refused, or another server has the id: HexIDE's Language Servers window says which too.
            Outlook = ServerOutlook.NotSetUp;
            ReleaseLease();
            await prompts.TellAsync(Strings.ServerNotRegistered(ex.Message));
        }
        catch (Exception ex)
        {
            // Anything else is the add-in's own failure, such as an assembly its package doesn't carry: HexIDE was never asked.
            Outlook = ServerOutlook.NotSetUp;
            ReleaseLease();
            await prompts.TellAsync(Strings.ServerNotSetUp(Failures.Describe(ex)));
        }
    }

    // HexIDE gives an add-in no answer to initialize, where the designer's version is: a proposed name, which writes nothing, is asked for.
    private async Task AskWhetherItMakesFormsAsync(RDCorePlatformClient client, string projectPath)
    {
        bool makes;
        try
        {
            var folder = Path.GetDirectoryName(Path.GetFullPath(projectPath)) + Path.DirectorySeparatorChar;
            await client.DesignerNewFormAsync(new DesignerNewFormParams { Folder = new Uri(folder) }, CancellationToken.None);
            makes = true;
        }
        catch (RemoteInvocationException)
        {
            // It has the request, and couldn't answer this one.
            makes = true;
        }
        catch (RemoteMethodNotFoundException)
        {
            makes = false;
        }
        catch (Exception ex)
        {
            Failures.Record(ex);
            return;
        }

        // Taken out meanwhile.
        if (client == designer)
        {
            SetMakesForms(makes);
        }
    }

    private void SetMakesForms(bool makes)
    {
        if (MakesForms != makes)
        {
            MakesForms = makes;
            MakesFormsChanged?.Invoke();
        }
    }

    // A version that isn't whole any more is deployed again without the lease, which would keep its folder from being
    // replaced: nothing runs from it before this start. It is held again once it is back, while the server is still registered.
    private Task BeforeLaunchAsync(PlatformChoice choice, CancellationToken cancellationToken) =>
        NotingFailureAsync(() => DeployAgainAsync(choice, cancellationToken));

    // A step of a start. One that fails is the start's failure; one that is called off isn't.
    private async Task NotingFailureAsync(Func<Task> step)
    {
        Outlook = ServerOutlook.Coming;
        try
        {
            await step();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Outlook = ServerOutlook.FailedToStart;
            throw;
        }
    }

    private async Task DeployAgainAsync(PlatformChoice choice, CancellationToken cancellationToken)
    {
        if (SharedPlatformRoot.IsWhole(choice.Root))
        {
            return;
        }

        ReleaseLease();
        await platform.EnsureStillThereAsync(choice, cancellationToken);
        lock (leasing)
        {
            if (connection is not null && lease is null && choice.Installed is { } installed)
            {
                lease = SharedPlatformRoot.Hold(installed);
            }
        }
    }

    private void ReleaseLease()
    {
        lock (leasing)
        {
            lease?.Dispose();
            lease = null;
        }
    }

    /// <summary>
    /// The extensions of the documents HexIDE gives the server: the modules of an RD-VBA project, of a VB6 one and of a VBScript one, as
    /// the platform lists them (<see cref="SupportedLanguages.RDVBA"/>, <see cref="SupportedLanguages.VB6"/>, <see cref="SupportedLanguages.VBScript"/>,
    /// <see cref="SupportedLanguage.ModuleFileTypes"/>).
    /// </summary>
    /// <remarks>
    /// HexIDE offers a document to every server that claims its extension, its bundled VB6 server among them, and the claims of
    /// <c>.bas</c> and <c>.frm</c> make it read this entry as one that serves VB6, so a project's class modules reach it too. The
    /// entry's priority puts the server ahead of the bundled one where HexIDE takes one server's answer. A script (<c>.vbs</c>) is in
    /// the same entry, with the same language id: the server tells a script from a module by its extension.
    /// </remarks>
    internal static string[] ModuleExtensions =>
        [.. new[] { SupportedLanguages.RDVBA, SupportedLanguages.VB6, SupportedLanguages.VBScript }
            .SelectMany(language => language.ModuleFileTypes)
            .Select(pattern => Path.GetExtension(pattern))
            .Where(extension => !string.IsNullOrEmpty(extension))
            .Distinct(StringComparer.OrdinalIgnoreCase)];

    /// <summary>
    /// The entry HexIDE launches the server from. The pipe, HexIDE's process and the workspace are HexIDE's to fill in at each
    /// start, so the workspace the server is told is the one HexIDE's client names in <c>initialize</c>.
    /// </summary>
    internal static LanguageServerEntry Entry(RDCoreLanguageServerLaunch launch) => new()
    {
        Id = Id,
        DisplayName = "RDCore",
        Extensions = ModuleExtensions,
        LanguageId = "vba",
        Transport = "pipe",
        PipeName = launch.PipeName,
        PipeRole = "connect",
        Command = launch.ExecutablePath,
        Arguments = new ServerArguments(null, ["--pipe-name", "{pipe}", "--workspace", "{workspaceUri}", "--client-process-id", "{pid}"]),
        Environment = new Dictionary<string, string>(launch.Environment),
        WorkingDirectory = launch.WorkingDirectory,
        Priority = 10,
    };

    private void TakeOut()
    {
        registering?.Cancel();
        registering = null;
        connection?.Dispose();
        connection = null;
        designer = null;
        Outlook = ServerOutlook.Coming;
        SetMakesForms(false);
        tests?.Dispose();
        tests = null;
        ReleaseLease();
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        disposed = true;
        openProjects.Clear();
        TakeOut();
    }
}
