using System.Diagnostics;
using Avalonia.Threading;
using HexIDE.Addins;
using RDCore.HexIDE.Debugging;
using RDCore.HexIDE.Platform;
using RDCore.HexIDE.Porting;
using RDCore.HexIDE.Projects;
using RDCore.HexIDE.Resources;
using RDCore.HexIDE.Server;
using RDCore.HexIDE.Testing;
using RDCore.PlatformInstaller;

namespace RDCore.HexIDE;

/// <summary>
/// RDCore for HexIDE: RDCore's language server while an RDCore project is open, its debugger as a way to run one, and a command
/// that ports a UserForm to RDForms, with the platform they run from installed on the user's say-so.
/// </summary>
public sealed class RDCoreAddin : IAddin
{
    private IHexIdeHost? host;
    private HttpClient? http;
    private RDCoreServer? server;
    private RDCoreProjectType? projectType;
    private IDisposable? projectTypeRegistration;
    private IDisposable? debugLaunchRegistration;
    private PortFormCommand? portForm;
    private IDisposable? portFormRegistration;

    private IToolWindowHandle? testExplorer;
    private IDisposable? testExplorerMenu;
    private IDisposable? testExplorerCommand;

    /// <summary>The Test Explorer's tool window and command.</summary>
    internal const string TestExplorerId = "rdcore.testExplorer";

    /// <inheritdoc/>
    public void Initialize(IHexIdeHost host)
    {
        this.host = host;
        var prompts = new AvaloniaPrompts();
        // HexIDE opens a .rdproj through the add-in, as a project whose file RDCore's language server writes.
        projectType = new RDCoreProjectType(prompts);
        projectTypeRegistration = host.RegisterProjectType(projectType.Type);

        var settings = AddinSettings.Load(AddinSettings.DefaultPath);
        http = settings.DevelopmentFeed is { Length: > 0 } feed ? new HttpClient(new DevelopmentFeed(feed)) : new HttpClient();
        var installer = new PlatformInstaller.PlatformInstaller(
            new PlatformInstallerOptions
            {
                Root = PlatformInstallerOptions.DefaultRoot,
                Channel = settings.EffectiveChannel,
                ProtocolsVersion = AddinSettings.ProtocolsVersion,
            }, http);
        // One source, so the server and a run share the one question and its answer.
        var machine = new Machine();
        var platform = new PlatformSource(settings, AddinSettings.DefaultPath, installer, prompts, machine);
        server = new RDCoreServer(host, platform, prompts);
        debugLaunchRegistration = host.RegisterDebugLaunch(new RDCoreDebugLaunch(platform).Launch);
        portForm = new PortFormCommand(host, prompts, machine, () => platform.GetRdcAsync(CancellationToken.None), File.ReadAllBytes,
            projectType);
        portFormRegistration = host.Menus.Add("AddIns", Strings.PortMenu, null, () => Observe(portForm.RunAsync()));

        // The Test Explorer, under Add-ins > RDCore and as a command, over the test protocol of whichever server is registered.
        var explorer = new TestExplorerViewModel(() => server?.Tests, change => Dispatcher.UIThread.Post(change));
        testExplorer = host.ToolWindows.Register(TestExplorerId, Strings.TestExplorerTitle, null, () => new TestExplorerView(explorer,
            (document, line, column) => host.Editor.NavigateTo(document.LocalPath, line, column, null)));
        testExplorerMenu = host.Menus.Add("AddIns/RDCore", Strings.TestExplorerTitle, null, testExplorer.Show);
        testExplorerCommand = host.RegisterCommand(TestExplorerId, Strings.TestExplorerTitle, testExplorer.Show);

        host.Events.ProjectLoaded += OnProjectLoaded;
        host.Events.ProjectUnloaded += OnProjectUnloaded;
        // Add-ins initialise once HexIDE is up, after any project it was started with has opened.
        foreach (var project in host.Project.GetProjects())
        {
            Observe(server.ProjectLoadedAsync(project.ProjectPath));
        }
    }

    private void OnProjectLoaded(AddinProjectEventArgs project) => Observe(server?.ProjectLoadedAsync(project.ProjectPath));

    private void OnProjectUnloaded(AddinProjectEventArgs project) => server?.ProjectUnloaded(project.ProjectPath);

    // HexIDE raises its events without awaiting them, so a failure is logged here rather than lost.
    private static void Observe(Task? task) => task?.ContinueWith(
        failed => Trace.TraceError($"RDCore for HexIDE: {failed.Exception}"),
        CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);

    /// <inheritdoc/>
    public void Dispose()
    {
        if (host is not null)
        {
            host.Events.ProjectLoaded -= OnProjectLoaded;
            host.Events.ProjectUnloaded -= OnProjectUnloaded;
        }
        testExplorerCommand?.Dispose();
        testExplorerMenu?.Dispose();
        testExplorer?.Dispose();
        server?.Dispose();
        portFormRegistration?.Dispose();
        portForm?.Dispose();
        debugLaunchRegistration?.Dispose();
        projectTypeRegistration?.Dispose();
        projectType?.Dispose();
        http?.Dispose();
    }
}
