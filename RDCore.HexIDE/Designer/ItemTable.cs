using System.Collections.ObjectModel;
using System.Text;
using Avalonia.Input;
using RDCore.SDK.Platform.Protocol;

namespace RDCore.HexIDE.Designer;

/// <summary>
/// A row of the table: an item, or the last row, which becomes an item when something is typed in it.
/// </summary>
/// <param name="from">The item's number in the document; null for one the user adds.</param>
/// <param name="level">How deep the item is.</param>
/// <param name="values">Its values, in the columns' order.</param>
internal sealed class TableRow(int? from, int level, string?[] values)
{
    public int? From => from;

    public int Level => level;

    public string?[] Values => values;

    /// <summary>The values as the row came to the table.</summary>
    public IReadOnlyList<string?> Original { get; } = [.. values];

    /// <summary>Whether it is the last row, which is no item yet.</summary>
    public bool IsNew { get; set; }
}

/// <summary>
/// A cell of the table.
/// </summary>
/// <param name="Row">The row, from 0.</param>
/// <param name="Column">The column, from 0.</param>
internal readonly record struct ItemCell(int Row, int Column);

/// <summary>
/// The items of a property as the items dialog changes them. It knows the columns the language server lists, and nothing of what the items are.
/// </summary>
/// <remarks>
/// A value that wasn't touched goes back as it was answered. One the user clears, or never types, is null: an empty one is a value of its own in
/// the document, and only one that came empty is sent empty.
/// </remarks>
internal sealed class ItemTable
{
    private const string Break = "↵";

    private readonly DesignerItems items;

    /// <param name="items">The items, which <see cref="CanEdit"/> says a dialog can change.</param>
    public ItemTable(DesignerItems items)
    {
        this.items = items;
        Rows = [.. items.Rows.Select(item => new TableRow(item.From, item.Level, [.. items.Columns.Select(column => item.Values.GetValueOrDefault(column.Name))])), Blank()];
    }

    /// <summary>The columns, in the order shown.</summary>
    public IReadOnlyList<DesignerProperty> Columns => items.Columns;

    /// <summary>The items, then the new row.</summary>
    public ObservableCollection<TableRow> Rows { get; }

    /// <summary>
    /// Whether a dialog has a field for every column that can be changed, and no item is under another: else a view shows the value only.
    /// </summary>
    /// <param name="items">The items; null where the selected controls differ.</param>
    public static bool CanEdit(DesignerItems? items) => items is { MaxLevel: 0, Columns.Count: > 0 }
        && items.Columns.All(column => column.IsReadOnly || column.Editor is DesignerEditor.Text or DesignerEditor.Number);

    /// <summary>
    /// Whether two answers have the same items under the same columns.
    /// </summary>
    public static bool Same(DesignerItems? one, DesignerItems? other) => one is not null && other is not null
        && one.Columns.Select(column => column.Name).SequenceEqual(other.Columns.Select(column => column.Name))
        && one.Rows.Count == other.Rows.Count
        && one.Rows.Zip(other.Rows).All(pair => pair.First.From == pair.Second.From && pair.First.Level == pair.Second.Level
            && pair.First.Values.Count == pair.Second.Values.Count
            && pair.First.Values.All(value => pair.Second.Values.TryGetValue(value.Key, out var same) && same == value.Value));

    /// <summary>Whether a column's cells can be changed.</summary>
    public bool Writable(int column) => !Columns[column].IsReadOnly;

    /// <summary>The column the typing starts in.</summary>
    public int FirstWritable => Enumerable.Range(0, Columns.Count).FirstOrDefault(Writable);

    /// <summary>
    /// The text of a cell as it is shown: a line break is <c>↵</c>.
    /// </summary>
    public string TextOf(int row, int column) => Shown(Rows[row].Values[column]);

    /// <summary>
    /// Takes what the user typed in a cell. Typing in the new row makes it an item.
    /// </summary>
    /// <param name="row">The row.</param>
    /// <param name="column">The column.</param>
    /// <param name="text">The text of the cell, as shown.</param>
    public void Type(int row, int column, string text)
    {
        if (!Writable(column) || text == TextOf(row, column))
        {
            return;
        }

        var item = Rows[row];
        var original = item.Original[column];
        item.Values[column] = text.Length == 0 ? null
            : text == Shown(original) ? original
            // The sign is how a line break is shown: one in the cell's value now, or as it came, stays a line break.
            : (LineBreakOf(item.Values[column]) ?? LineBreakOf(original)) is { } end ? text.Replace(Break, end)
            : text;
        BecomeItem(item);
    }

    /// <summary>
    /// What a key of the table does, from a cell.
    /// </summary>
    /// <param name="key">The key.</param>
    /// <param name="modifiers">Those held with it.</param>
    /// <param name="at">The cell that has the keyboard.</param>
    /// <returns>The cell to go to; null for a key the table has no use for.</returns>
    public ItemCell? Press(Key key, KeyModifiers modifiers, ItemCell at)
    {
        var (row, column) = at;
        return (key, modifiers) switch
        {
            // Down the column, to type the next one; nowhere from a new row that has nothing.
            (Key.Enter, KeyModifiers.None) => row + 1 < Rows.Count ? at with { Row = row + 1 } : at,
            // Nowhere, and not to the OK button, which Enter presses whatever is held with it. Ctrl+Enter is OK.
            (Key.Enter, not KeyModifiers.Control) => at,
            (Key.Up, KeyModifiers.None) => at with { Row = Math.Max(0, row - 1) },
            (Key.Down, KeyModifiers.None) => at with { Row = Math.Min(Rows.Count - 1, row + 1) },
            (Key.Up, KeyModifiers.Alt) => at with { Row = Move(row, -1) },
            (Key.Down, KeyModifiers.Alt) => at with { Row = Move(row, 1) },
            (Key.Delete, KeyModifiers.Control) => at with { Row = Delete(row) },
            // Cell by cell, row after row. Past either end the key is the window's, which leaves the table.
            (Key.Tab, KeyModifiers.None) => column + 1 < Columns.Count ? at with { Column = column + 1 }
                : row + 1 < Rows.Count ? new ItemCell(row + 1, 0) : null,
            (Key.Tab, KeyModifiers.Shift) => column > 0 ? at with { Column = column - 1 }
                : row > 0 ? new ItemCell(row - 1, Columns.Count - 1) : null,
            _ => null,
        };
    }

    /// <summary>Whether a row is an item, which can be deleted.</summary>
    public bool CanDelete(int row) => row >= 0 && !Rows[row].IsNew;

    /// <summary>Whether a row is an item with another item that way, to move past.</summary>
    public bool CanMove(int row, int by) => CanDelete(row) && row + by >= 0 && row + by < Rows.Count - 1;

    /// <summary>Deletes an item; the new row stays.</summary>
    /// <returns>The row to go to.</returns>
    public int Delete(int row)
    {
        if (CanDelete(row))
        {
            Rows.RemoveAt(row);
        }

        return row;
    }

    /// <summary>Moves an item among the items.</summary>
    /// <returns>Where it is now.</returns>
    public int Move(int row, int by)
    {
        if (!CanMove(row, by))
        {
            return row;
        }

        Rows.Move(row, row + by);
        return row + by;
    }

    /// <summary>
    /// Takes pasted lines at a cell. In the first column that can be typed in, each line is a new item after the row, or in its place when it
    /// is empty. In a later column, the lines fill that column downwards from the row, and the columns to its right, as a worksheet does, with
    /// new items past the last one; an empty line clears the cells.
    /// </summary>
    /// <param name="row">The row that has the keyboard.</param>
    /// <param name="column">The column that has the keyboard.</param>
    /// <param name="lines">The lines, each with its cells (<see cref="Cells"/>).</param>
    /// <returns>The last row pasted.</returns>
    public int Paste(int row, int column, IReadOnlyList<IReadOnlyList<string>> lines)
    {
        if (lines.Count == 0)
        {
            return row;
        }

        if (column > FirstWritable)
        {
            return Fill(row, column, lines);
        }

        var empty = Enumerable.Range(0, Columns.Count).All(column => !Writable(column) || Rows[row].Values[column] == Columns[column].Value
            || TextOf(row, column).Length == 0);
        var start = empty ? row : row + 1;
        if (empty && !Rows[row].IsNew)
        {
            Rows.RemoveAt(row);
        }

        for (var line = 0; line < lines.Count; line++)
        {
            var item = Blank();
            item.IsNew = false;
            for (var cell = 0; cell < Math.Min(Columns.Count, lines[line].Count); cell++)
            {
                if (Writable(cell) && lines[line][cell].Length > 0)
                {
                    item.Values[cell] = lines[line][cell];
                }
            }

            Rows.Insert(start + line, item);
        }

        return start + lines.Count - 1;
    }

    private int Fill(int row, int column, IReadOnlyList<IReadOnlyList<string>> lines)
    {
        var width = lines.Max(line => line.Count);
        for (var line = 0; line < lines.Count; line++)
        {
            var at = row + line;
            if (at >= Rows.Count - 1)
            {
                var added = Blank();
                added.IsNew = false;
                Rows.Insert(at, added);
            }

            IReadOnlyList<string> cells = lines[line] is [""] ? [.. Enumerable.Repeat(string.Empty, width)] : lines[line];
            for (var cell = 0; cell < cells.Count && column + cell < Columns.Count; cell++)
            {
                var to = column + cell;
                if (!Writable(to))
                {
                    continue;
                }

                if (cells[cell].Length > 0)
                {
                    Rows[at].Values[to] = cells[cell];
                }
                else if (TextOf(at, to).Length > 0)
                {
                    Rows[at].Values[to] = null;
                }
            }
        }

        return row + lines.Count - 1;
    }

    /// <summary>The items as OK leaves them, each with the number it had in the document.</summary>
    public IReadOnlyList<DesignerItem> Items => [.. Rows.Where(row => !row.IsNew).Select(row => new DesignerItem
    {
        From = row.From,
        Level = row.Level,
        Values = Columns.Select((column, index) => (column.Name, Value: row.Values[index])).ToDictionary(cell => cell.Name, cell => cell.Value),
    })];

    /// <summary>Whether OK would change anything.</summary>
    public bool IsChanged => !Same(items, items with { Rows = Items });

    /// <summary>
    /// The items as text for the clipboard, a line to an item and a tab between its cells, which <see cref="Cells"/> reads back.
    /// </summary>
    public string Copied() => string.Concat(Rows.Where(row => !row.IsNew).Select(row =>
        string.Join('\t', row.Values.Select(value => value is null ? string.Empty
            : value.AsSpan().IndexOfAny('\t', '\r', '\n') >= 0 ? $"\"{value.Replace("\"", "\"\"")}\""
            : value)) + "\r\n"));

    /// <summary>
    /// The lines and cells of a pasted text, as a worksheet copies them: tabs between cells, and quotes around a cell that holds a line break
    /// or a tab. Empty lines at the end, a line end at the very end among them, add none.
    /// </summary>
    /// <param name="text">The text.</param>
    public static IReadOnlyList<IReadOnlyList<string>> Cells(string text)
    {
        var lines = new List<IReadOnlyList<string>>();
        var line = new List<string>();
        var at = 0;
        while (true)
        {
            if (Quoted(text, ref at) is { } quoted)
            {
                line.Add(quoted);
            }
            else
            {
                var end = text.AsSpan(at).IndexOfAny('\t', '\r', '\n');
                end = end < 0 ? text.Length : at + end;
                line.Add(text[at..end]);
                at = end;
            }

            if (at >= text.Length)
            {
                break;
            }

            if (text[at] == '\t')
            {
                at++;
                continue;
            }

            at += string.CompareOrdinal(text, at, "\r\n", 0, 2) == 0 ? 2 : 1;
            if (at >= text.Length)
            {
                break;
            }

            lines.Add(line);
            line = [];
        }

        lines.Add(line);
        while (lines.Count > 0 && lines[^1].All(cell => cell.Length == 0))
        {
            lines.RemoveAt(lines.Count - 1);
        }

        return lines;
    }

    /// <summary>
    /// The text that goes into the cell where it is pasted: one line of one cell, without a line break or a tab; null for what makes items.
    /// </summary>
    /// <param name="lines">What was pasted (<see cref="Cells"/>).</param>
    public static string? OneCell(IReadOnlyList<IReadOnlyList<string>> lines) =>
        lines is [[var one]] && one.AsSpan().IndexOfAny('\t', '\r', '\n') < 0 ? one : null;

    // A quoted cell at a place, with the place moved past it; null where the quotes are the cell's own text.
    private static string? Quoted(string text, ref int at)
    {
        if (at >= text.Length || text[at] != '"')
        {
            return null;
        }

        var cell = new StringBuilder();
        for (var next = at + 1; next < text.Length; next++)
        {
            if (text[next] != '"')
            {
                cell.Append(text[next]);
            }
            else if (next + 1 < text.Length && text[next + 1] == '"')
            {
                cell.Append('"');
                next++;
            }
            else
            {
                var value = cell.ToString();
                if ((next + 1 < text.Length && text[next + 1] is not ('\t' or '\r' or '\n')) || value.AsSpan().IndexOfAny('\t', '\r', '\n') < 0)
                {
                    return null;
                }

                at = next + 1;
                return value;
            }
        }

        return null;
    }

    private static string Shown(string? value) => value?.Replace("\r\n", Break).Replace("\r", Break).Replace("\n", Break) ?? string.Empty;

    private static string? LineBreakOf(string? value) => value is null ? null
        : value.Contains("\r\n", StringComparison.Ordinal) ? "\r\n"
        : value.Contains('\n') ? "\n"
        : value.Contains('\r') ? "\r"
        : null;

    // What a new item has, where an empty one is nothing.
    private TableRow Blank() => new(null, 0, [.. Columns.Select(column => column.Value is { Length: > 0 } value ? value : null)]) { IsNew = true };

    private void BecomeItem(TableRow row)
    {
        if (row.IsNew)
        {
            row.IsNew = false;
            Rows.Add(Blank());
        }
    }
}
