using System.Text;
using System.Text.Unicode;
using RDCore.SDK.Platform.Protocol;

namespace RDCore.HexIDE.Projects;

/// <summary>
/// The text of a project's file as it is on disk, a module or a form's <c>.xaml</c>, with what writing it back needs: its encoding, and the
/// bytes it was read from, which tell whether the file changed since. The language server's edits of a file count its lines and columns in this
/// text, never in the one HexIDE holds, which HexIDE may have read in another encoding.
/// </summary>
/// <param name="Path">The file.</param>
/// <param name="Text">Its text, without a byte order mark.</param>
/// <param name="Encoding">Its encoding, which writes the byte order mark the file has, and refuses what it can't write.</param>
/// <param name="Bytes">What the file held.</param>
internal sealed record ProjectText(string Path, string Text, Encoding Encoding, byte[] Bytes)
{
    // The one RDCore reads a module in when it is neither marked nor valid UTF-8, unless its Environment.AnsiCodePage setting names another. The
    // add-in isn't told of the setting: what it reads differently then is caught where edits are applied.
    private const int AnsiCodePage = 1252;

    /// <summary>
    /// Reads a file from its bytes as RDCore does (<c>ModuleFileText.Decode</c> in its SDK, which the add-in can't reference): in the encoding its
    /// byte order mark names; else in UTF-8, or, for a module that isn't valid UTF-8, in the ANSI code page. The system's code page has no part in it.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="bytes">What it holds.</param>
    /// <exception cref="DecoderFallbackException">It isn't text of that encoding: writing it back would lose something.</exception>
    public static ProjectText From(string path, byte[] bytes)
    {
        Encoding encoding = bytes switch
        {
            [0xEF, 0xBB, 0xBF, ..] => new UTF8Encoding(encoderShouldEmitUTF8Identifier: true, throwOnInvalidBytes: true),
            [0xFF, 0xFE, 0x00, 0x00, ..] => new UTF32Encoding(bigEndian: false, byteOrderMark: true, throwOnInvalidCharacters: true),
            [0xFF, 0xFE, ..] => new UnicodeEncoding(bigEndian: false, byteOrderMark: true, throwOnInvalidBytes: true),
            [0xFE, 0xFF, ..] => new UnicodeEncoding(bigEndian: true, byteOrderMark: true, throwOnInvalidBytes: true),
            _ when Utf8.IsValid(bytes) || IsXaml(path) => new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true),
            _ => CodePagesEncodingProvider.Instance.GetEncoding(AnsiCodePage, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback)!,
        };
        var mark = encoding.GetPreamble().Length;
        return new ProjectText(path, encoding.GetString(bytes, mark, bytes.Length - mark), encoding, bytes);
    }

    // XML that isn't marked is UTF-8.
    private static bool IsXaml(string path) => string.Equals(System.IO.Path.GetExtension(path), ".xaml", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The same file with edits made, in the same encoding.
    /// </summary>
    /// <param name="edits">The edits, each of the text before any of them.</param>
    /// <exception cref="ArgumentOutOfRangeException">An edit is at a place the text hasn't.</exception>
    /// <exception cref="EncoderFallbackException">The encoding can't write the new text.</exception>
    public ProjectText With(IReadOnlyList<RefactorTextEdit> edits)
    {
        var text = RefactorTextEdit.Apply(Text, edits);
        return this with { Text = text, Bytes = [.. Encoding.GetPreamble(), .. Encoding.GetBytes(text)] };
    }

    /// <summary>
    /// Whether an edit is at the same place in another reading of this file: its line is the same there, up to where the edit ends.
    /// </summary>
    /// <param name="other">The other text.</param>
    /// <param name="edit">The edit.</param>
    /// <exception cref="ArgumentOutOfRangeException">One of the two hasn't the place.</exception>
    public bool IsSamePlaceIn(string other, RefactorTextEdit edit) =>
        LinesOf(Text)[edit.Range.End.Line][..edit.Range.End.Character] == LinesOf(other)[edit.Range.End.Line][..edit.Range.End.Character];

    /// <summary>
    /// What an edit replaces on the line it starts on.
    /// </summary>
    /// <param name="edit">The edit.</param>
    /// <exception cref="ArgumentOutOfRangeException">The text hasn't the place.</exception>
    public string ReplacedBy(RefactorTextEdit edit)
    {
        var line = LinesOf(Text)[edit.Range.Start.Line];
        return line[edit.Range.Start.Character..(edit.Range.End.Line == edit.Range.Start.Line ? edit.Range.End.Character : line.Length)];
    }

    private static List<string> LinesOf(string text) => [.. text.Split(["\r\n", "\n", "\r"], StringSplitOptions.None)];

    /// <summary>
    /// Whether the file still holds what was read.
    /// </summary>
    /// <param name="bytes">What it holds now.</param>
    public bool IsSameAs(byte[] bytes) => Bytes.AsSpan().SequenceEqual(bytes);
}
