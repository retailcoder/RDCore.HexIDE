using System.ComponentModel;
using HexIDE.Addins;
using HexIDE.IDE;
using RDCore.HexIDE.Platform;
using RDCore.HexIDE.Projects;
using RDCore.HexIDE.Resources;
using RDCore.HexIDE.Server;
using RDCore.SDK.Client;
using RDCore.SDK.Platform;
using RDCore.SDK.Workspace;

namespace RDCore.HexIDE.Porting;

/// <summary>
/// Add-Ins &gt; Port to RDForms: runs <c>rdc port</c> on the UserForm whose code window is in front, once the user agrees.
/// </summary>
/// <remarks>
/// <para>
/// <b>UserForms only.</b> A VB6 form is refused before anything else is looked at: HexIDE's designer opens it, and can't open what
/// the port makes of it.
/// </para>
/// <para>
/// <b>Nothing unsaved is lost.</b> <c>rdc port</c> reads and writes the files, and changes other modules than the form's. HexIDE
/// doesn't tell an add-in what is unsaved, so the text HexIDE holds of every module of the project is compared with its file: before
/// the question, after its answer, and again once there is a platform, with HexIDE's main window held, right before the port starts.
/// </para>
/// <para>
/// <b>HexIDE rereads what the port changed.</b> The files that joined or left the project are in the <c>.rdproj</c>, which
/// <see cref="RDProjectWatcher"/> rereads. The other modules whose files changed are read again too: HexIDE follows only some kinds
/// of files itself, and its next save would write the text it holds over the port's.
/// </para>
/// </remarks>
internal sealed class PortFormCommand : IDisposable
{
    /// <summary>
    /// The oldest RDCore whose <c>rdc port</c> is run: from 0.6.5 the port gives a form's event procedures the names and parameters that
    /// RDForms calls. A prerelease of this version is recent enough.
    /// </summary>
    internal static readonly PlatformVersion LowestRDCore = PlatformVersion.Parse("0.6.5");

    /// <summary>
    /// The longest <c>rdc port</c> may run.
    /// </summary>
    internal static readonly TimeSpan Timeout = TimeSpan.FromMinutes(10);

    private readonly IHexIdeHost host;
    private readonly IUserPrompts prompts;
    private readonly IMachine machine;
    private readonly Func<Task<PlatformRdc>> findRdc;
    private readonly Func<string, byte[]> read;
    private readonly RDCoreProjectType projectType;
    private bool programRuns;
    private bool active;

    /// <param name="host">HexIDE: its code windows, its projects and its runs.</param>
    /// <param name="prompts">What the user is asked and told.</param>
    /// <param name="machine">What runs <c>rdc</c>.</param>
    /// <param name="findRdc">The platform's <c>rdc</c>, as <see cref="PlatformSource.GetRdcAsync"/> finds it.</param>
    /// <param name="read">Reads a file whole.</param>
    /// <param name="projectType">What has HexIDE read the modules the port changed again.</param>
    public PortFormCommand(IHexIdeHost host, IUserPrompts prompts, IMachine machine, Func<Task<PlatformRdc>> findRdc, Func<string, byte[]> read,
        RDCoreProjectType projectType)
    {
        this.host = host;
        this.prompts = prompts;
        this.machine = machine;
        this.findRdc = findRdc;
        this.read = read;
        this.projectType = projectType;
        host.Events.RunStarted += OnRunStarted;
        host.Events.RunStopped += OnRunStopped;
    }

    private void OnRunStarted() => programRuns = true;

    private void OnRunStopped() => programRuns = false;

    /// <summary>
    /// Ports the form in front, or tells the user why it doesn't. Chosen again while it runs, it does nothing.
    /// </summary>
    public async Task RunAsync()
    {
        if (active)
        {
            return;
        }

        active = true;
        try
        {
            await PortAsync();
        }
        finally
        {
            active = false;
        }
    }

    private async Task PortAsync()
    {
        if (host.Editor.GetActiveDocument()?.FilePath is not { } path
            || !string.Equals(Path.GetExtension(path), ".frm", StringComparison.OrdinalIgnoreCase) || ProjectOf(path) is null)
        {
            await prompts.TellAsync(Strings.PortNoForm);
            return;
        }

        var form = Path.GetFileName(path);
        if (ReadOrNull(path) is { } bytes && RDProject.IsVisualBasic6Designer(ProjectModuleKinds.ReadText(bytes)))
        {
            await prompts.TellAsync(Strings.PortVisualBasic6Form(form));
            return;
        }

        if (await RefusalAsync(path) is { } refused)
        {
            await prompts.TellAsync(refused);
            return;
        }

        if (!await prompts.ConfirmPortAsync(form))
        {
            return;
        }

        // The question isn't always in front of every window of HexIDE, so what was saved may not be any more.
        if (await RefusalAsync(path) is { } changed)
        {
            await prompts.TellAsync(changed);
            return;
        }

        PlatformRdc rdc;
        try
        {
            rdc = await findRdc();
        }
        catch (PlatformUnavailableException unavailable)
        {
            // "Not now" is the user's own answer: there is nothing to tell them.
            if (!unavailable.Declined)
            {
                await prompts.TellAsync(unavailable.Message);
            }
            return;
        }

        // A development build that names no version is taken to be recent enough.
        if (rdc.Version is { } version && version.Core < LowestRDCore.Core)
        {
            await prompts.TellAsync(Strings.PortNeedsNewerRDCore(LowestRDCore.Text, version.Text, rdc.Root));
            return;
        }

        string? late;
        var result = (Message: "", Output: "");
        using (prompts.ShowPorting(form))
        {
            // Finding the platform may have taken a download, during which HexIDE is usable.
            late = await RefusalAsync(path);
            if (late is null)
            {
                var before = ProjectOf(path)!.Files.Select(file => file.FilePath).Distinct(WorkspacePaths.Comparer)
                    .ToDictionary(file => file, ReadOrNull, WorkspacePaths.Comparer);
                result = await RunPortAsync(rdc, path, form);
                // However it ended. None of them had unsaved changes, so HexIDE has nothing to lose by reading them again.
                projectType.Reload(before.Where(file => ReadOrNull(file.Key) is { } now && !now.AsSpan().SequenceEqual(file.Value))
                    .Select(file => file.Key).ToHashSet(WorkspacePaths.Comparer));
            }
        }

        if (late is not null)
        {
            await prompts.TellAsync(late);
            return;
        }
        prompts.ShowPortResult(result.Message, result.Output);
    }

    private async Task<(string Message, string Output)> RunPortAsync(PlatformRdc rdc, string path, string form)
    {
        try
        {
            var run = await machine.RunAsync(rdc.Executable, ["port", path],
                new Dictionary<string, string> { [RDCoreLanguageServerLaunch.PlatformRootEnvironmentVariable] = rdc.Root },
                Timeout, CancellationToken.None);
            return (run.ExitCode switch
            {
                0 => Strings.PortDone(form),
                1 => Strings.PortRefused(form),
                _ => Strings.PortUnfinished(form),
            }, run.Output);
        }
        catch (Win32Exception ex)
        {
            // It didn't start, so it changed nothing.
            return (Strings.PlatformRootUnusable(rdc.Root, Failures.Describe(ex)), "");
        }
        catch (Exception ex)
        {
            Failures.Record(ex);
            return (Strings.PortUnfinished(form), "");
        }
    }

    // Why the form can't be ported as things are, or null when it can.
    private async Task<string?> RefusalAsync(string path)
    {
        if (programRuns)
        {
            return Strings.PortWhileRunning;
        }

        if (ProjectOf(path) is not { } project)
        {
            return Strings.PortNoForm;
        }

        var unsaved = await UnsavedAsync(project);
        return unsaved.Count > 0 ? Strings.PortUnsaved(string.Join(", ", unsaved)) : null;
    }

    private AddinProjectInfo? ProjectOf(string path) => host.Project.GetProjects().FirstOrDefault(project =>
        RDCoreServer.IsRDCoreProject(project.ProjectPath) && project.Files.Any(file => WorkspacePaths.Comparer.Equals(file.FilePath, path)));

    // The names of the project's modules whose text HexIDE holds isn't their file's. Another open project may hold its own copy of one
    // of its files.
    private async Task<List<string>> UnsavedAsync(AddinProjectInfo project)
    {
        var paths = project.Files.Select(file => file.FilePath).Where(path => path.Length > 0).ToHashSet(WorkspacePaths.Comparer);
        var held = host.Project.GetProjects()
            .Where(open => !WorkspacePaths.Comparer.Equals(open.ProjectPath, project.ProjectPath))
            .SelectMany(open => open.Files.Where(file => paths.Contains(file.FilePath)));
        List<string> unsaved = [];
        foreach (var file in project.Files.Concat(held))
        {
            var name = file.FilePath.Length > 0 ? Path.GetFileName(file.FilePath) : file.FileName;
            if (!await IsSavedAsync(file) && !unsaved.Contains(name))
            {
                unsaved.Add(name);
            }
        }
        return unsaved;
    }

    // What can't be compared, for HexIDE doesn't give its text or its file can't be read, isn't known to be saved.
    private async Task<bool> IsSavedAsync(AddinFileInfo file)
    {
        var held = (await host.Editor.TryGetDocument(file.FileName, file.Project)).Document;
        // HexIDE gives the text while its UI thread holds the dispatcher's lock. A port that ran on from here would hold it too, and HexIDE
        // would freeze at the first paint: the rest is a job of its own.
        await Task.Yield();
        // Read as HexIDE reads a module, so the same bytes are the same text whatever their encoding.
        return held is not null && ReadOrNull(file.FilePath) is { } bytes
            && string.Equals(held.Content.ReplaceLineEndings("\n"), Vb6TextFile.ReadDocument(bytes).Text.ReplaceLineEndings("\n"), StringComparison.Ordinal);
    }

    private byte[]? ReadOrNull(string path)
    {
        try
        {
            return read(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    public void Dispose()
    {
        host.Events.RunStarted -= OnRunStarted;
        host.Events.RunStopped -= OnRunStopped;
    }
}
