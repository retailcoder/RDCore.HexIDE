using System.Text;

namespace RDCore.HexIDE.Designer;

/// <summary>
/// Where a picture is in the project, and the copy that was made for it, if one was.
/// </summary>
/// <param name="Path">Its path from the project's folder, with <c>/</c> between its names.</param>
/// <param name="Copy">The copy's file; null where the file was in the project already.</param>
internal sealed record PlacedPicture(string Path, string? Copy);

/// <summary>
/// The file the user chooses as a picture, and its path in the project: a file from elsewhere is copied there first. The language server says where
/// pictures go and has the last word on a path.
/// </summary>
internal static class PictureFiles
{
    /// <summary>
    /// The path of a file from a folder, with <c>/</c> between its names; empty for the folder itself, and null when it isn't under it.
    /// </summary>
    /// <param name="folder">The folder.</param>
    /// <param name="file">The file.</param>
    /// <param name="ignoresCase">Whether the file system takes two names that differ only in letter case for one.</param>
    public static string? PathIn(string folder, string file, bool ignoresCase)
    {
        var (above, names) = (NamesOf(folder), NamesOf(file));
        return above.Length <= names.Length && above.Zip(names).All(pair => pair.First == pair.Second || (ignoresCase && Fold(pair.First) == Fold(pair.Second)))
            ? string.Join('/', names[above.Length..])
            : null;
    }

    /// <summary>
    /// The name of a chosen file's copy: its own, in any folder and on any system, with a number from the second try on.
    /// </summary>
    /// <param name="file">The file chosen.</param>
    /// <param name="attempt">The try, from 1.</param>
    public static string CopyName(string file, int attempt)
    {
        var name = string.Concat(file.Split('/', '\\')[^1].Select(each => each < ' ' || ":*?\"<>|".Contains(each) ? '-' : each));
        if (attempt == 1)
        {
            return name;
        }

        var dot = name.LastIndexOf('.');
        return dot > 0 ? $"{name[..dot]}-{attempt}{name[dot..]}" : $"{name}-{attempt}";
    }

    /// <summary>
    /// The path that names a chosen file in the project. A file from outside it is copied under a name that no file of the folder has, unless the
    /// folder has the very same one under its name.
    /// </summary>
    /// <param name="files">The files.</param>
    /// <param name="project">The project's folder.</param>
    /// <param name="copyFolder">The folder, in the project's, that a copy goes to.</param>
    /// <param name="chosen">The file chosen.</param>
    public static PlacedPicture Place(IFormFiles files, string project, string copyFolder, string chosen)
    {
        var ignoresCase = !OperatingSystem.IsLinux();
        if (PathIn(project, chosen, ignoresCase) is { } own)
        {
            return new(own, null);
        }

        var into = PathIn(project, copyFolder, ignoresCase) ?? throw new IOException($"{copyFolder} isn't in {project}");
        string PathOf(string name) => into.Length > 0 ? $"{into}/{name}" : name;
        var content = files.Read(chosen);
        var there = files.List(copyFolder);
        for (var attempt = 1; ; attempt++)
        {
            var name = CopyName(chosen, attempt);
            var taken = there.Where(other => Fold(other.Name) == Fold(name)).ToList();
            if (taken.Count == 0)
            {
                var copy = Path.Combine(copyFolder, name);
                files.Create(copy, content);
                return new(PathOf(name), copy);
            }

            if (taken.FirstOrDefault(other => other.IsFile && files.Read(Path.Combine(copyFolder, other.Name)).AsSpan().SequenceEqual(content)) is { Name: { } same })
            {
                return new(PathOf(same), null);
            }
        }
    }

    /// <summary>
    /// The patterns of a dialog's file names.
    /// </summary>
    /// <param name="extensions">The extensions, without a dot.</param>
    /// <param name="regardsCase">Whether the dialog has regard to letter case, as on Linux.</param>
    public static IReadOnlyList<string> PatternsOf(IReadOnlyList<string> extensions, bool regardsCase) =>
        [.. extensions.Concat(regardsCase ? extensions.Select(each => each.ToUpperInvariant()) : []).Select(each => $"*.{each}")];

    private static string[] NamesOf(string path) =>
        path.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);

    // Names that one file system or another takes for the same: a Mac may write an accent apart from its letter.
    private static string Fold(string name) => name.Normalize(NormalizationForm.FormC).ToLowerInvariant();
}
