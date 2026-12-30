using System.Text;
using HexIDE.Addins;
using RDCore.HexIDE.Platform;
using RDCore.HexIDE.Resources;
using RDCore.HexIDE.Server;
using RDCore.SDK.Client;
using RDCore.SDK.Platform.Protocol;
using RDCore.SDK.Workspace;

namespace RDCore.HexIDE.Designer;

/// <summary>
/// New Form: makes an empty RDForms form in an open RDCore project. The language server names it and writes its files' text; the add-in creates
/// the files, both or neither and never over one, reports them to the server for the project to list them, and opens the designer.
/// </summary>
/// <param name="host">HexIDE: its projects and its code windows.</param>
/// <param name="prompts">What the user is asked and told.</param>
/// <param name="client">The designer's requests while the language server runs; null while it doesn't.</param>
/// <param name="files">The files.</param>
/// <param name="refresh">Has HexIDE told what the projects' files say now.</param>
/// <param name="delay">Waits, between two looks for the form in HexIDE's project.</param>
/// <param name="open">Opens the designer on a form's module, with the files that were created.</param>
internal sealed class NewFormCommand(IHexIdeHost host, IUserPrompts prompts, Func<RDCorePlatformClient?> client, IFormFiles files,
    Action refresh, Func<TimeSpan, Task> delay, Func<string, IReadOnlyList<FileChange>, Task> open)
{
    // HexIDE applies what it is told on a later turn of its UI thread.
    private const int Looks = 50;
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
        if (Where() is not var (folder, shownFolder))
        {
            await prompts.TellAsync(Strings.NewFormNoProject);
            return;
        }

        if (client() is not { } server)
        {
            await prompts.TellAsync(Strings.DesignerNotConnected);
            return;
        }

        var address = new Uri(Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar);
        Task<DesignerNewFormResult> AskAsync(string? name) =>
            server.DesignerNewFormAsync(new DesignerNewFormParams { Folder = address, Name = name }, CancellationToken.None);

        DesignerNewFormResult proposed;
        try
        {
            proposed = await AskAsync(null);
        }
        catch (Exception ex)
        {
            await prompts.TellAsync(Strings.NewFormNotMade(FormDesignerViewModel.ReasonOf(ex)));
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
    private (string Folder, string Shown)? Where()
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
        return (folder, relative == "." ? chosen.ProjectName : Path.Combine(chosen.ProjectName, relative));
    }
}
