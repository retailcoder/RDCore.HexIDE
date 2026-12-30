using System.Text;
using HexIDE.Addins;
using HexIDE.IDE;
using RDCore.SDK.Workspace;

namespace RDCore.HexIDE.Projects;

/// <summary>
/// The modules of the projects open in HexIDE: the text HexIDE holds of each one, and whether it is the text of its file. HexIDE doesn't
/// tell an add-in what is unsaved.
/// </summary>
/// <param name="host">HexIDE: its projects and its code windows.</param>
/// <param name="read">Reads a file whole.</param>
internal sealed class OpenModules(IHexIdeHost host, Func<string, byte[]> read)
{
    /// <summary>
    /// The names of the project's modules whose text HexIDE holds isn't their file's. Another open project may hold its own copy of one of
    /// its files.
    /// </summary>
    /// <param name="project">The project.</param>
    /// <param name="open">Every open project, <paramref name="project"/> among them.</param>
    public async Task<IReadOnlyList<string>> UnsavedAsync(AddinProjectInfo project, IReadOnlyList<AddinProjectInfo> open)
    {
        var paths = project.Files.Select(file => file.FilePath).Where(path => path.Length > 0).ToHashSet(WorkspacePaths.Comparer);
        var held = open
            .Where(other => !WorkspacePaths.Comparer.Equals(other.ProjectPath, project.ProjectPath))
            .SelectMany(other => other.Files.Where(file => paths.Contains(file.FilePath)));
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

    /// <summary>
    /// The text HexIDE holds of a module, saved or not; null when HexIDE doesn't give it.
    /// </summary>
    /// <param name="file">The module.</param>
    public async Task<string?> TextAsync(AddinFileInfo file)
    {
        var held = (await host.Editor.TryGetDocument(file.FileName, file.Project)).Document;
        // HexIDE gives the text while its UI thread holds the dispatcher's lock. What ran on from here would hold it too, and HexIDE
        // would freeze at the first paint: the rest is a job of its own.
        await Task.Yield();
        return held?.Content;
    }

    /// <summary>
    /// A file's bytes; null when it can't be read.
    /// </summary>
    /// <param name="path">The file.</param>
    public byte[]? ReadOrNull(string path)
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

    /// <summary>
    /// Whether the text HexIDE holds of a module is its file's. What can't be compared, for HexIDE doesn't give its text or its file can't be read, isn't
    /// known to be saved. A file is read as HexIDE reads a module, so the same bytes are the same text whatever their encoding, or as RDCore does, as
    /// another HexIDE may.
    /// </summary>
    /// <param name="file">The module.</param>
    public async Task<bool> IsSavedAsync(AddinFileInfo file) =>
        await TextAsync(file) is { } held && ReadOrNull(file.FilePath) is { } bytes
            && (IsSame(held, Vb6TextFile.ReadDocument(bytes).Text) || IsSame(held, AsRDCoreReads(file.FilePath, bytes)));

    private static bool IsSame(string held, string? text) =>
        string.Equals(held.ReplaceLineEndings("\n"), text?.ReplaceLineEndings("\n"), StringComparison.Ordinal);

    private static string? AsRDCoreReads(string path, byte[] bytes)
    {
        try
        {
            return ProjectText.From(path, bytes).Text;
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }
}
