namespace RDCore.HexIDE.Designer;

/// <summary>
/// The files of the forms, as the designer reads and writes them.
/// </summary>
internal interface IFormFiles
{
    /// <summary>
    /// Reads a file whole.
    /// </summary>
    /// <param name="path">The file.</param>
    byte[] Read(string path);

    /// <summary>
    /// Replaces a file whole: a failure leaves it as it was.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="bytes">What it will hold.</param>
    void Write(string path, byte[] bytes);

    /// <summary>
    /// Writes a new file whole. It never writes over one that is there, and a failure leaves none.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="bytes">What it will hold.</param>
    void Create(string path, byte[] bytes);

    /// <summary>
    /// Deletes a file.
    /// </summary>
    /// <param name="path">The file.</param>
    void Delete(string path);

    /// <summary>
    /// Whether there is a file.
    /// </summary>
    /// <param name="path">The file.</param>
    bool Exists(string path);

    /// <summary>
    /// What a folder has, which is made when it isn't there. A link isn't a file, whatever it leads to.
    /// </summary>
    /// <param name="folder">The folder.</param>
    IReadOnlyList<(string Name, bool IsFile)> List(string folder);

    /// <summary>
    /// A file's size and time, empty when it has none: it differs once the file was written. It doesn't throw.
    /// </summary>
    /// <param name="path">The file.</param>
    string StampOf(string path);
}

/// <summary>
/// The disk.
/// </summary>
internal sealed class FormFiles : IFormFiles
{
    /// <inheritdoc/>
    public byte[] Read(string path) => File.ReadAllBytes(path);

    /// <inheritdoc/>
    public void Write(string path, byte[] bytes) => Put(path, bytes, overwrite: true);

    /// <inheritdoc/>
    public void Create(string path, byte[] bytes) => Put(path, bytes, overwrite: false);

    /// <inheritdoc/>
    public void Delete(string path) => File.Delete(path);

    /// <inheritdoc/>
    public bool Exists(string path) => File.Exists(path);

    /// <inheritdoc/>
    public IReadOnlyList<(string Name, bool IsFile)> List(string folder) =>
        [.. Directory.CreateDirectory(folder).EnumerateFileSystemInfos().Select(each => (each.Name, each is FileInfo && each.LinkTarget is null))];

    private static void Put(string path, byte[] bytes, bool overwrite)
    {
        // Written beside the file, then put in its place, so a full disk or a crash never leaves half a form.
        var written = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllBytes(written, bytes);
            File.Move(written, path, overwrite);
        }
        catch
        {
            File.Delete(written);
            throw;
        }
    }

    /// <inheritdoc/>
    public string StampOf(string path)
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
}
