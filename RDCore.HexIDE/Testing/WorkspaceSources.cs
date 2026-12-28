using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using HexIDE.Addins;
using RDCore.HexIDE.Projects;
using RDCore.HexIDE.Server;
using RDCore.SDK.Workspace;

namespace RDCore.HexIDE.Testing;

/// <summary>
/// The code the workspace's tests run: which of it is unsaved, whether it is still what it was at an earlier moment, and where a line of
/// it is in HexIDE.
/// </summary>
/// <remarks>
/// HexIDE raises no event when a module's text changes, so the code is compared with a digest of what it was. A project open in HexIDE is
/// compared by the text HexIDE holds, and each project of the workspace, open or not, by the size and the time of its files, which are not
/// read. A file saved with the same text counts as changed: a result looks old too early rather than too late.
/// </remarks>
/// <param name="host">HexIDE: its projects and its code windows.</param>
/// <param name="read">Reads a file whole.</param>
/// <param name="stamp">A file's size and time, or anything else that changes when it is written; it doesn't throw.</param>
internal sealed class WorkspaceSources(IHexIdeHost host, Func<string, byte[]> read, Func<string, string> stamp)
{
    private readonly OpenModules modules = new(host, read);

    /// <summary>
    /// A file's time and size, empty when it has none.
    /// </summary>
    /// <param name="path">The file.</param>
    public static string StampOf(string path)
    {
        try
        {
            return new FileInfo(path) is { Exists: true } file ? $"{file.LastWriteTimeUtc.Ticks} {file.Length}" : string.Empty;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return string.Empty;
        }
    }

    /// <summary>
    /// The names of the files of the open RDCore projects whose changes aren't saved.
    /// </summary>
    public Task<IReadOnlyList<string>> UnsavedAsync()
    {
        // HexIDE's projects are read on the caller's thread, which is HexIDE's own; the files are read on another.
        var open = host.Project.GetProjects();
        return Task.Run<IReadOnlyList<string>>(async () =>
        {
            List<string> unsaved = [];
            foreach (var project in open.Where(IsRDCore))
            {
                unsaved.AddRange(await modules.UnsavedAsync(project, open));
            }

            return [.. unsaved.Distinct()];
        });
    }

    /// <summary>
    /// A digest of the code as it is, which differs once the code has changed.
    /// </summary>
    /// <param name="projectFiles">The paths of the project files of the workspace.</param>
    public Task<string> DigestAsync(IEnumerable<string> projectFiles)
    {
        var open = host.Project.GetProjects().Where(IsRDCore).ToList();
        var projects = projectFiles.Concat(open.Select(project => project.ProjectPath)).Distinct(WorkspacePaths.Comparer).ToList();
        return Task.Run(async () =>
        {
            using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            foreach (var file in open.SelectMany(project => project.Files))
            {
                Add(digest, file.FileName);
                Add(digest, await modules.TextAsync(file));
            }

            foreach (var path in projects.SelectMany(project => ModulesOf(project).Prepend(project)))
            {
                Add(digest, path);
                Add(digest, stamp(path));
            }

            return Convert.ToHexString(digest.GetHashAndReset());
        });
    }

    /// <summary>
    /// Shows a line of a module in its code window.
    /// </summary>
    /// <param name="document">The module's address.</param>
    /// <param name="line">The line, from 1.</param>
    /// <param name="column">The column, from 1.</param>
    /// <returns>False when no open project has the module, or HexIDE can't go to the line.</returns>
    public async Task<bool> GoToAsync(Uri document, int line, int column)
    {
        // HexIDE names a document by its module's name and its project, never by its path.
        var file = host.Project.GetProjects().SelectMany(project => project.Files)
            .FirstOrDefault(file => WorkspacePaths.Comparer.Equals(file.FilePath, document.LocalPath));
        return file is not null && (await host.Editor.TryNavigateTo(file.FileName, line, column, file.Project)).Succeeded;
    }

    private static bool IsRDCore(AddinProjectInfo project) => RDCoreServer.IsRDCoreProject(project.ProjectPath);

    // The paths of a project's modules, as its file lists them, and of its RDForms forms' documents, which hold the controls the code
    // uses; none when it can't be read, which its own stamp shows once it changes.
    private IEnumerable<string> ModulesOf(string projectFile)
    {
        if (Path.GetDirectoryName(projectFile) is not { } root || modules.ReadOrNull(projectFile) is not { } bytes)
        {
            return [];
        }

        try
        {
            using var content = new MemoryStream(bytes, writable: false);
            var project = ProjectFile.ReadAsync(content, new Uri(root).AbsoluteUri).GetAwaiter().GetResult();
            return [.. project.ProjectInfo.Modules.Select(module => RDProject.Within(root, module.RelativeUri)).OfType<string>()
                .SelectMany<string, string>(module => string.Equals(Path.GetExtension(module), ".rdform", StringComparison.OrdinalIgnoreCase)
                    ? [module, RDProject.DocumentOf(module)] : [module])];
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException)
        {
            return [];
        }
    }

    // Each text after its length, so two texts never read as one.
    private static void Add(IncrementalHash digest, string? text)
    {
        digest.AppendData(BitConverter.GetBytes(text?.Length ?? -1));
        digest.AppendData(MemoryMarshal.AsBytes(text.AsSpan()));
    }
}
