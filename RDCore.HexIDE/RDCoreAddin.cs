using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Threading;
using HexIDE.Addins;
using RDCore.HexIDE.Debugging;
using RDCore.HexIDE.Designer;
using RDCore.HexIDE.Platform;
using RDCore.HexIDE.Porting;
using RDCore.HexIDE.Projects;
using RDCore.HexIDE.Resources;
using RDCore.HexIDE.Server;
using RDCore.HexIDE.Testing;
using RDCore.PlatformInstaller;

namespace RDCore.HexIDE;

/// <summary>
/// RDCore for HexIDE: RDCore's language server while an RDCore project is open, its debugger as a way to run one, a command
/// that ports a UserForm to RDForms, the RDForms designer, and the Test Explorer, with the platform they run from installed on the
/// user's say-so.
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

    private FormDesignerViewModel? designer;
    private FormDesignerView? designerView;
    private DesignerWindow? designerWindow;
    private IDisposable? language;
    private IDisposable? designerMenu;
    private IDisposable? designerCommand;

    /// <summary>
    /// Where every menu item of the add-in is: Add-Ins &gt; RDCore.
    /// </summary>
    internal const string MenuPath = "AddIns/RDCore";

    /// <summary>
    /// The RDForms designer's tool window and command.
    /// </summary>
    internal const string FormDesignerId = "rdcore.formDesigner";

    private NewFormCommand? newForm;
    private IDisposable? newFormMenu;
    private IDisposable? newFormCommand;

    /// <summary>
    /// The New Form command, whose id is the one RDCore's VS Code extension has.
    /// </summary>
    internal const string NewFormId = "rdcore.newForm";

    private IDisposable? viewDesignerCommand;

    /// <summary>
    /// The command that shows the designer of the form whose code is in front.
    /// </summary>
    internal const string ViewDesignerId = "rdcore.viewDesigner";

    private TestExplorerViewModel? tests;
    private IDisposable? testsView;
    private IToolWindowHandle? testExplorer;
    private IDisposable? testExplorerMenu;
    private IDisposable? testExplorerCommand;

    /// <summary>
    /// The Test Explorer's tool window and command.
    /// </summary>
    internal const string TestExplorerId = "rdcore.testExplorer";

    /// <inheritdoc/>
    public void Initialize(IHexIdeHost host)
    {
        this.host = host;
        language = IdeLanguage.Follow();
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

        // The RDForms designer, under Add-Ins > RDCore and as a command.
        var formFiles = new FormFiles();
        var panels = new PanelLayout(settings.DesignerPanels ?? new(), left => Keep(() => AddinSettings.SaveDesignerPanels(AddinSettings.DefaultPath, left)));
        designer = new FormDesignerViewModel(host, () => server?.Designer, formFiles, projectType.Reload, Task.Delay,
            projectType.Refresh, panels);
        // New Form, offered while an RDCore project is open: under Add-Ins > RDCore, as a command, and in the designer's window.
        newForm = new NewFormCommand(host, prompts, () => server.Designer, formFiles, projectType.Refresh, Task.Delay, async (module, made) =>
        {
            designerWindow?.Show();
            await designer.OpenNewAsync(module, made);
        }, () => server.Outlook, underWay =>
        {
            // The command may be chosen from the menu, with the designer's window closed: it is shown, to say why nothing happens yet.
            if (underWay is not null)
            {
                designerWindow?.Show();
            }

            designer.UnderWay = underWay;
        });
        Action makeForm = () => Observe(newForm.RunAsync());
        Func<bool> makesForms = () => server?.MakesForms is true;
        var folds = new FoldedGroups(settings.FoldedGroups ?? [], groups => Keep(() => AddinSettings.SaveFoldedGroups(AddinSettings.DefaultPath, groups)));
        designerWindow = new DesignerWindow(
            () => host.ToolWindows.Register(FormDesignerId, Strings.DesignerTitle, null,
                () => designerView ??= new FormDesignerView(designer, folds, panels, makesForms, makeForm)),
            () => designerView is { IsEffectivelyVisible: true } view && TopLevel.GetTopLevel(view) is not null,
            // After what HexIDE does of its own at that time, its layout among it.
            check => Dispatcher.UIThread.Post(check, DispatcherPriority.ApplicationIdle));
        // HexIDE shows a menu's items in the order they are added. New Form keeps its place while no RDCore project is open, and can't be chosen then.
        designerMenu = host.Menus.Add(MenuPath, Strings.DesignerTitle, null, ShowDesigner);
        designerCommand = host.RegisterCommand(FormDesignerId, Strings.DesignerTitle, ShowDesigner);
        // Back from a form's code, as VB6's View Object: anywhere else the key stays HexIDE's.
        viewDesignerCommand = host.RegisterCommand(ViewDesignerId, Strings.DesignerViewDesigner, ShowDesigner, Gestures.ViewDesigner,
            () => designer?.IsFormInFront is true);

        newFormMenu = host.Menus.Add(MenuPath, Strings.NewFormMenu, null, makeForm, makesForms);
        newFormCommand = host.RegisterCommand(NewFormId, Strings.NewFormMenu, makeForm, canExecute: makesForms);

        // The Test Explorer, under Add-Ins > RDCore and as a command, over the test protocol of whichever server is registered.
        tests = new TestExplorerViewModel(() => server?.Tests, new WorkspaceSources(host, File.ReadAllBytes, WorkspaceSources.StampOf),
            change => Dispatcher.UIThread.Post(change));
        testExplorer = host.ToolWindows.Register(TestExplorerId, Strings.TestExplorerTitle, null, () => testsView = new TestExplorerView(tests));
        testExplorerMenu = host.Menus.Add(MenuPath, Strings.TestExplorerTitle, null, testExplorer.Show);
        testExplorerCommand = host.RegisterCommand(TestExplorerId, Strings.TestExplorerTitle, testExplorer.Show);

        portFormRegistration = host.Menus.Add(MenuPath, Strings.PortMenu, null, () => Observe(portForm.RunAsync()));

        host.Events.ProjectLoaded += OnProjectLoaded;
        host.Events.ProjectUnloaded += OnProjectUnloaded;
        // Add-ins initialise once HexIDE is up, after any project it was started with has opened.
        foreach (var project in host.Project.GetProjects())
        {
            Observe(server.ProjectLoadedAsync(project.ProjectPath));
        }
    }

    private void ShowDesigner() => Observe(designer?.OpenAsync(() => designerWindow?.Show()));

    // Writes a setting of the designer: one that can't be written lasts until HexIDE closes.
    private static void Keep(Action write)
    {
        try
        {
            write();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Failures.Record(ex);
        }
    }

    private void OnProjectLoaded(AddinProjectEventArgs project) => Observe(server?.ProjectLoadedAsync(project.ProjectPath));

    private void OnProjectUnloaded(AddinProjectEventArgs project)
    {
        server?.ProjectUnloaded(project.ProjectPath);
        // The last RDCore project closed: its tests went with the server.
        if (server is { Connection: null })
        {
            tests?.Close();
        }
    }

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
        newFormMenu?.Dispose();
        newFormCommand?.Dispose();
        designerCommand?.Dispose();
        viewDesignerCommand?.Dispose();
        designerMenu?.Dispose();
        designerWindow?.Dispose();
        designerView?.Dispose();
        designer?.Dispose();
        tests?.Cancel();
        testExplorerCommand?.Dispose();
        testExplorerMenu?.Dispose();
        testExplorer?.Dispose();
        testsView?.Dispose();
        server?.Dispose();
        portFormRegistration?.Dispose();
        portForm?.Dispose();
        debugLaunchRegistration?.Dispose();
        projectTypeRegistration?.Dispose();
        projectType?.Dispose();
        http?.Dispose();
        language?.Dispose();
    }
}
