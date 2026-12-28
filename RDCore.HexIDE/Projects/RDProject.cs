using System.Security.Cryptography;
using System.Text.Json;
using HexIDE.Addins;
using RDCore.SDK.Workspace;

namespace RDCore.HexIDE.Projects;

/// <summary>A member of an RDCore project as the add-in last read it: where it is, what it is, and what its file held.</summary>
/// <param name="Path">Its full path.</param>
/// <param name="Kind">What it is.</param>
/// <param name="Digest">Its file's SHA-256 when it was read, or null when it couldn't be: how a move is told from a remove.</param>
internal sealed record RDProjectMember(string Path, AddinMemberKind Kind, string? Digest);

/// <summary>
/// An RDCore project file (<c>.rdproj</c>) read for HexIDE: the language server is its only writer, and the add-in only reads it.
/// </summary>
/// <param name="Name">The project's name.</param>
/// <param name="Members">Its modules and other files, in the order the file lists them.</param>
/// <param name="References">Its references, in priority order.</param>
/// <param name="Folders">Its folders, relative to the project file's folder.</param>
internal sealed record RDProject(string Name, IReadOnlyList<RDProjectMember> Members,
    IReadOnlyList<AddinProjectReference> References, IReadOnlyList<string> Folders)
{
    /// <summary>What HexIDE is given of it.</summary>
    public AddinProjectContent Content => new(Name)
    {
        Members = [.. Members.Select(member => new AddinProjectMember(member.Path, member.Kind))],
        References = References,
        Folders = Folders,
    };

    /// <summary>Reads the project file at <paramref name="path"/>.</summary>
    /// <exception cref="InvalidDataException">It isn't a project file.</exception>
    /// <exception cref="IOException">It can't be read.</exception>
    public static RDProject Read(string path)
    {
        var root = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path))!;
        ProjectFile file;
        try
        {
            // Read whole first, so the platform's reader runs over memory and finishes before it returns.
            using var content = new MemoryStream(File.ReadAllBytes(path), writable: false);
            file = ProjectFile.ReadAsync(content, new Uri(root).AbsoluteUri).GetAwaiter().GetResult();
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"{path} isn't an RDCore project file: {ex.Message}", ex);
        }

        var project = file.ProjectInfo;
        var name = string.IsNullOrWhiteSpace(project.Name) ? System.IO.Path.GetFileName(root) : project.Name;
        // A file the project lists twice, under any spelling of its path, is one member: the first the file lists. Paths compare as the
        // platform compares them (WorkspacePaths), by the operating system and not by the disk: on a case-insensitive macOS disk, a.bas
        // and A.bas are two members, which HexIDE lists twice, wrong but harmless.
        var listed = new HashSet<string>(WorkspacePaths.Comparer);
        List<RDProjectMember> members = [];
        foreach (var module in project.Modules)
        {
            if (Within(root, module.RelativeUri) is { } full && listed.Add(full))
            {
                var (source, digest) = ReadMember(full);
                members.Add(new RDProjectMember(full, KindOf(module, source), digest));
            }
        }
        foreach (var other in project.OtherFiles)
        {
            if (Within(root, other.RelativeUri) is { } full && listed.Add(full))
            {
                members.Add(new RDProjectMember(full, AddinMemberKind.Other, ReadMember(full).Digest));
            }
        }

        return new RDProject(name, members,
            [.. project.References.Select(reference => new AddinProjectReference(reference.Name, reference.Guid, reference.Major,
                reference.Minor, reference.AbsolutePath))],
            [.. project.Folders.Where(folder => Within(root, folder) is not null).Select(folder => folder.Replace('\\', '/'))]);
    }

    /// <summary>
    /// The path of a form's RDForms document, the <c>.xaml</c> beside its module.
    /// </summary>
    internal static string DocumentOf(string module) => System.IO.Path.ChangeExtension(module, ".xaml");

    /// <summary>
    /// The full path of a path the project file gives relative to its folder, or null when it leads outside that folder: a
    /// project file never makes HexIDE read, or write on save, a file that isn't in its project.
    /// </summary>
    internal static string? Within(string root, string relative)
    {
        // A NUL is no path at all: Path.GetFullPath refuses it.
        if (string.IsNullOrWhiteSpace(relative) || relative.Contains('\0') || System.IO.Path.IsPathRooted(relative))
        {
            return null;
        }

        var full = System.IO.Path.GetFullPath(System.IO.Path.Combine(root,
            relative.Replace('\\', System.IO.Path.DirectorySeparatorChar).Replace('/', System.IO.Path.DirectorySeparatorChar)));
        var prefix = System.IO.Path.TrimEndingDirectorySeparator(root) + System.IO.Path.DirectorySeparatorChar;
        return full.StartsWith(prefix, WorkspacePaths.Comparison) ? full : null;
    }

    /// <summary>What a module is, by the platform's own rule (<see cref="ProjectModuleKinds"/>), as HexIDE names it.</summary>
    internal static AddinMemberKind KindOf(RDCoreModule module, string? source) => ProjectModuleKinds.Of(module, source) switch
    {
        ProjectModuleKind.Document => AddinMemberKind.DocumentModule,
        ProjectModuleKind.Class => DesignerKindOf(source) ?? AddinMemberKind.ClassModule,
        _ => AddinMemberKind.StandardModule,
    };

    /// <summary>
    /// Whether a module's source is a Visual Basic 6.0 designer's: a form, an MDI form, a UserControl or a PropertyPage. A VBA UserForm
    /// isn't one.
    /// </summary>
    /// <param name="source">The file's text, as <see cref="ProjectModuleKinds.ReadText"/> reads it.</param>
    internal static bool IsVisualBasic6Designer(string? source) => DesignerKindOf(source) is not null;

    // A Visual Basic 6.0 designer's module, by the class its designer line names, read as the platform reads a module's header. A VBA
    // UserForm, another designer, a designer line that cannot be read and a designer block that is never closed, from which the platform
    // reads no designer either, are code modules: HexIDE has no MSForms designer, and a designer file kept as a code module is one it does
    // not save faithfully (UnfaithfulSaveCause.DesignerFileAsModule).
    private static AddinMemberKind? DesignerKindOf(string? source) =>
        ModuleHeader.DesignerOf(source) is { EndLine: not null, Class: { ClassId: null, Library: var library, Name: var name } }
            && string.Equals(library, "VB", StringComparison.OrdinalIgnoreCase)
            ? name?.ToUpperInvariant() switch
            {
                "FORM" or "MDIFORM" => AddinMemberKind.Form,
                "USERCONTROL" => AddinMemberKind.UserControl,
                "PROPERTYPAGE" => AddinMemberKind.PropertyPage,
                _ => null,
            }
            : null;

    // Decoded as the environment host and the language server decode a module, so its kind is the one they find.
    private static (string? Source, string? Digest) ReadMember(string path)
    {
        try
        {
            var bytes = File.ReadAllBytes(path);
            return (ProjectModuleKinds.ReadText(bytes), Convert.ToHexStringLower(SHA256.HashData(bytes)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // HexIDE says which member it couldn't read when it loads the project.
            return (null, null);
        }
    }
}
