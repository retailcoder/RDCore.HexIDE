using System.Text;
using RDCore.SDK.Model.Source;
using RDCore.SDK.Platform.Protocol;
using RDCore.SDK.Workspace;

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
    // What a document is in without a byte order mark, valid or not: XML.
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>
    /// Reads a file from its bytes as RDCore does (<see cref="ModuleFileEncoding"/>). The add-in isn't told when RDCore's
    /// <c>Environment.AnsiCodePage</c> setting names another code page than the default: what it reads differently then is caught where edits are
    /// applied.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="bytes">What it holds.</param>
    /// <exception cref="DecoderFallbackException">It isn't text of that encoding: writing it back would lose something.</exception>
    public static ProjectText From(string path, byte[] bytes)
    {
        var encoding = IsXaml(path) ? ModuleFileEncoding.Of(bytes, Utf8) : ModuleFileEncoding.Of(bytes);
        var mark = encoding.GetPreamble().Length;
        return new ProjectText(path, encoding.GetString(bytes, mark, bytes.Length - mark), encoding, bytes);
    }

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
    /// An insertion at the end of the last line that isn't blank, where another reading of this file or this one has that end, put at this one's;
    /// null for any other edit. The column differs between the two where the line has an accent, the place doesn't.
    /// </summary>
    /// <param name="other">The other text.</param>
    /// <param name="edit">The edit.</param>
    public RefactorTextEdit? AtEndOfCode(string other, RefactorTextEdit edit)
    {
        var (lines, others) = (LinesOf(Text), LinesOf(other));
        var last = lines.FindLastIndex(line => !string.IsNullOrWhiteSpace(line));
        var at = edit.Range.Start;
        return edit.Range.End == at && last >= 0 && at.Line == last && others.FindLastIndex(line => !string.IsNullOrWhiteSpace(line)) == last
            && (at.Character == lines[last].Length || at.Character == others[last].Length)
                ? new RefactorTextEdit { Range = new SourceRange(last, lines[last].Length, last, lines[last].Length), NewText = edit.NewText }
                : null;
    }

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
