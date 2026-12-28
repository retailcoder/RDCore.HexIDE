using System.Text;

namespace RDCore.HexIDE.Designer;

/// <summary>
/// The text of a form's <c>.xaml</c> as it was read, with what writing it back needs: its encoding, and the bytes it was read from, which
/// tell whether the file changed since.
/// </summary>
/// <param name="Path">The file.</param>
/// <param name="Text">Its text, without a byte order mark.</param>
/// <param name="Encoding">Its encoding, which writes the byte order mark the file has.</param>
/// <param name="Bytes">What the file held.</param>
internal sealed record FormDocument(string Path, string Text, Encoding Encoding, byte[] Bytes)
{
    /// <summary>
    /// Reads a document from a file's bytes: UTF-8, unless a byte order mark says UTF-16.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="bytes">What it holds.</param>
    /// <exception cref="DecoderFallbackException">It isn't text of that encoding: writing it back would lose something.</exception>
    public static FormDocument From(string path, byte[] bytes)
    {
        Encoding encoding = bytes switch
        {
            [0xEF, 0xBB, 0xBF, ..] => new UTF8Encoding(encoderShouldEmitUTF8Identifier: true, throwOnInvalidBytes: true),
            [0xFF, 0xFE, ..] => new UnicodeEncoding(bigEndian: false, byteOrderMark: true, throwOnInvalidBytes: true),
            [0xFE, 0xFF, ..] => new UnicodeEncoding(bigEndian: true, byteOrderMark: true, throwOnInvalidBytes: true),
            _ => new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true),
        };
        var mark = encoding.GetPreamble().Length;
        return new FormDocument(path, encoding.GetString(bytes, mark, bytes.Length - mark), encoding, bytes);
    }

    /// <summary>
    /// The same file with another text, in the same encoding.
    /// </summary>
    /// <param name="text">The text.</param>
    public FormDocument With(string text) => this with { Text = text, Bytes = [.. Encoding.GetPreamble(), .. Encoding.GetBytes(text)] };

    /// <summary>
    /// Whether the file still holds what was read.
    /// </summary>
    /// <param name="bytes">What it holds now.</param>
    public bool IsSameAs(byte[] bytes) => Bytes.AsSpan().SequenceEqual(bytes);
}
