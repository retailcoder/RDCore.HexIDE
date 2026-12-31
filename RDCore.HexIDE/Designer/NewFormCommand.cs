using System.Text;
using HexIDE.Addins;
using RDCore.HexIDE.Platform;
using RDCore.HexIDE.Resources;
using RDCore.HexIDE.Server;
using RDCore.SDK.Client;
using RDCore.SDK.Platform.Protocol;
using RDCore.SDK.Workspace;
using StreamJsonRpc;

namespace RDCore.HexIDE.Designer;

/// <summary>
/// New Form: makes an empty RDForms form in an open RDCore project. The language server names it and writes its files' text; the add-in creates
/// the files, both or neither and never over one, reports them to the server for the project to list them, and opens the designer. A server that
/// doesn't run yet is started by opening a module, as HexIDE starts one with the first document it serves.
/// </summary>
/// <param name="host">HexIDE: its projects and its code windows.</param>
/// <param name="prompts">What the user is asked and told.</param>
/// <param name="client">The designer's requests while the language server runs; null while it doesn't.</param>
/// <param name="files">The files.</param>
/// <param name="refresh">Has HexIDE told what the projects' files say now.</param>
/// <param name="delay">Waits, between two looks for the server, or for the form in HexIDE's project.</param>
/// <param name="open">Opens the designer on a form's module, with the files that were created.</param>
/// <param name="outlook">Whether the language server is still to be expected.</param>
/// <param name="status">Says in the designer's window what is under way; null once nothing is.</param>
internal sealed class NewFormCommand(IHexIdeHost host, IUserPrompts prompts, Func<RDCorePlatformClient?> client, IFormFiles files,
    Action refresh, Func<TimeSpan, Task> delay, Func<string, IReadOnlyList<FileChange>, Task> open,
    Func<ServerOutlook> outlook, Action<string?> status)
{
    // HexIDE applies what it is told on a later turn of its UI thread.
    private const int Looks = 50;
    // A server starts in seconds, or doesn't.
    private const int LooksForServer = 300;
    private static readonly TimeSpan Between = TimeSpan.FromMilliseconds(100);

    private bool active;

    /// <summary>
    /// Makes a form, or tells the user why it doesn't. Chosen again while it runs, it does nothing.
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
            await MakeAsync();
        }
        finally
        {
            active = false;
        }
    }

    private async Task MakeAsync()
    {
        if (Where() is not var (project, folder, shownFolder))
        {
            await prompts.TellAsync(Strings.NewFormNoProject);
            return;
        }

        if ((client() ?? await StartServerAsync(project)) is not { } server)
        {
            return;
        }

        // Without a separator at its end: the server puts a slash there, and the files' paths must be the ones HexIDE lists.
        var address = new Uri(Path.TrimEndingDirectorySeparator(folder));
        Task<DesignerNewFormResult> AskAsync(string? name) =>
            server.DesignerNewFormAsync(new DesignerNewFormParams { Folder = address, Name = name }, CancellationToken.None);

        DesignerNewFormResult proposed;
        try
        {
            proposed = await AskAsync(null);
        }
        catch (Exception ex)
        {
            await prompts.TellAsync(ex is RemoteMethodNotFoundException
                ? Strings.NewFormNotSupported : Strings.NewFormNotMade(FormDesignerViewModel.ReasonOf(ex)));
            return;
        }

        if (proposed.Problem is { } refused)
        {
            await prompts.TellAsync(refused);
            return;
        }

        (string Name, string Module, IReadOnlyList<FileChange> Files)? made = null;
        await prompts.AskNameAsync(Strings.NewFormTitle, Strings.NewFormPrompt(shownFolder), proposed.Name, async name =>
        {
            try
            {
                var answer = await AskAsync(name);
                if (answer.Problem is { } problem)
                {
                    return problem;
                }

                FileChange[] created = [.. answer.Files.Select(file => new FileChange(file.Uri!.LocalPath, null, Encode(file.Text)))];
                var module = Path.ChangeExtension(answer.Open!.LocalPath, ProjectModuleKinds.RDFormsModuleExtension);
                if (!await Task.Run(() => FileChanges.Write(files, created)))
                {
                    return Strings.NewFormFileExists;
                }

                made = (answer.Name, module, created);
                return null;
            }
            catch (Exception ex)
            {
                return Strings.NewFormNotMade(FormDesignerViewModel.ReasonOf(ex));
            }
        });

        if (made is not var (formName, modulePath, written))
        {
            return;
        }

        string? unlisted;
        try
        {
            unlisted = (await server.DesignerFilesAsync(
                new DesignerFilesParams { Created = [.. written.Select(change => new Uri(change.Path))] }, CancellationToken.None)).Problem;
        }
        catch (Exception ex)
        {
            unlisted = FormDesignerViewModel.ReasonOf(ex);
        }

        if (unlisted is not null)
        {
            await prompts.TellAsync(Strings.NewFormNotListed(unlisted));
            return;
        }

        for (var look = 0; look < Looks; look++)
        {
            refresh();
            if (IsListed(modulePath))
            {
                await open(modulePath, written);
                return;
            }

            await delay(Between);
        }

        await prompts.TellAsync(Strings.NewFormNotShown(formName));
    }

    // The server, once HexIDE has started it; null when it can't be, and the user is told unless the project was closed.
    private async Task<RDCorePlatformClient?> StartServerAsync(AddinProjectInfo project)
    {
        if (WhyNoServer() is { } failed)
        {
            await prompts.TellAsync(failed);
            return null;
        }

        // With a module in front, HexIDE has started the server already, or is starting it.
        AddinFileInfo? toOpen = null;
        if (host.Editor.GetActiveDocument() is not { } front || !IsModule(front.FilePath))
        {
            if (project.Files.FirstOrDefault(file => IsModule(file.FilePath)) is not { } module)
            {
                await prompts.TellAsync(Strings.NewFormNoModule(project.ProjectName));
                return null;
            }

            toOpen = module;
        }

        RDCorePlatformClient? server;
        string? why;
        status(Strings.NewFormStarting);
        try
        {
            (server, why) = await WaitForServerAsync(project, toOpen);
        }
        finally
        {
            status(null);
        }

        if (why is not null)
        {
            await prompts.TellAsync(why);
        }

        return server;
    }

    // Opens the module that starts the server, when there is one to open, and waits for the server. Neither a server nor why: the project was closed.
    private async Task<(RDCorePlatformClient? Server, string? Why)> WaitForServerAsync(AddinProjectInfo project, AddinFileInfo? toOpen)
    {
        if (toOpen is not null)
        {
            await host.Editor.TryNavigateTo(toOpen.FileName, 1, 1, toOpen.Project);
            // HexIDE may answer while it holds its dispatcher's lock: the rest is a job of its own.
            await Task.Yield();
        }

        for (var look = 0; look < LooksForServer; look++)
        {
            if (!host.Project.GetProjects().Any(open => WorkspacePaths.Comparer.Equals(open.ProjectPath, project.ProjectPath)))
            {
                return (null, null);
            }

            if (client() is { } started)
            {
                return (started, null);
            }

            if (WhyNoServer() is { } failed)
            {
                return (null, failed);
            }

            await delay(Between);
        }

        return (null, Strings.NewFormNotStarted);
    }

    // Why no server is coming; null while one may.
    private string? WhyNoServer() => outlook() switch
    {
        ServerOutlook.Installing => Strings.NewFormInstalling,
        ServerOutlook.NotSetUp => Strings.NewFormNoServer,
        ServerOutlook.FailedToStart => Strings.NewFormNotStarted,
        _ => null,
    };

    // Whether HexIDE gives the server a file, and starts it with the first one.
    private static bool IsModule(string path) => RDCoreServer.ModuleExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    // UTF-8, as the platform reads a module. HexIDE reads a file without a byte order mark in the system's code page, so a text that isn't ASCII
    // gets the mark.
    private static byte[] Encode(string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        return Ascii.IsValid(text) ? bytes : [.. Encoding.UTF8.Preamble, .. bytes];
    }

    private bool IsListed(string module) => host.Project.GetProjects().SelectMany(project => project.Files)
        .Any(file => WorkspacePaths.Comparer.Equals(file.FilePath, module));

    // The folder of the module in front, when an RDCore project has it; else that of the startup project, or of the first RDCore one.
    private (AddinProjectInfo Project, string Folder, string Shown)? Where()
    {
        var projects = host.Project.GetProjects().Where(project => RDCoreServer.IsRDCoreProject(project.ProjectPath)).ToList();
        var front = host.Editor.GetActiveDocument()?.FilePath;
        var holds = projects.FirstOrDefault(project => project.Files.Any(file => WorkspacePaths.Comparer.Equals(file.FilePath, front ?? string.Empty)));
        var active = host.Project.GetActiveProject()?.ProjectPath;
        var chosen = holds ?? projects.FirstOrDefault(project => WorkspacePaths.Comparer.Equals(project.ProjectPath, active ?? string.Empty))
            ?? projects.FirstOrDefault();
        if (chosen is null)
        {
            return null;
        }

        var root = Path.GetDirectoryName(Path.GetFullPath(chosen.ProjectPath))!;
        var folder = holds is null ? root : Path.GetDirectoryName(Path.GetFullPath(front!))!;
        var relative = Path.GetRelativePath(root, folder);
        return (chosen, folder, relative == "." ? chosen.ProjectName : Path.Combine(chosen.ProjectName, relative));
    }
}
