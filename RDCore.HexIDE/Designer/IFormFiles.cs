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
    public void Write(string path, byte[] bytes)
    {
        // Written beside the file, then put in its place, so a full disk or a crash never leaves half a form.
        var written = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllBytes(written, bytes);
            File.Move(written, path, overwrite: true);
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
