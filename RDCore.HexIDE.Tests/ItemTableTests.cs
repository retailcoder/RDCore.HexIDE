using Avalonia.Input;
using RDCore.HexIDE.Designer;
using RDCore.SDK.Platform.Protocol;

namespace RDCore.HexIDE.Tests;

[TestClass]
public sealed class ItemTableTests
{
    private static DesignerProperty Column(string name, string? value = null, DesignerEditor editor = DesignerEditor.Text, bool readOnly = false) =>
        new() { Name = name, Value = value, Editor = editor, IsReadOnly = readOnly };

    private static DesignerItem Item(int? from, params string?[] values) => new()
    {
        From = from,
        Values = new[] { "Text", "Value", "Name", "Tag" }.Select((name, index) => (name, Value: values.ElementAtOrDefault(index))).ToDictionary(cell => cell.name, cell => cell.Value),
    };

    private static DesignerItems ItemsOf(params DesignerItem[] rows) =>
        new() { Columns = [Column("Text", ""), Column("Value"), Column("Name"), Column("Tag")], Rows = rows };

    private static ItemTable Trees() => new(ItemsOf(Item(0, "Oak", "12", "oak"), Item(1, "Pine", "15", null, "evergreen"), Item(2, "Elm")));

    // The items as one line each: the number in the document, then the values, with a null as ~.
    private static string Shape(IEnumerable<DesignerItem> items) =>
        string.Join(" / ", items.Select(item => $"{item.From?.ToString() ?? "new"}:{string.Join(",", item.Values.Values.Select(value => value ?? "~"))}"));

    private static string Texts(ItemTable table) => string.Join(" ", table.Items.Select(item => item.Values["Text"] ?? "~"));

    [TestMethod]
    public void A_table_that_nothing_was_done_to_is_not_changed_and_has_the_values_as_answered()
    {
        var table = new ItemTable(ItemsOf(Item(0, "Oak", "", null, "a\r\nb")));

        Assert.IsFalse(table.IsChanged);
        Assert.AreEqual("0:Oak,,~,a\r\nb", Shape(table.Items));
        Assert.HasCount(2, table.Rows);
        Assert.IsTrue(table.Rows[1].IsNew);
    }

    [TestMethod]
    // A field the user clears is not written, whatever it was answered as.
    [DataRow("12", "", null)]
    [DataRow("", "", "")]
    [DataRow("", "7", "7")]
    [DataRow(null, "7", "7")]
    public void A_typed_value_is_written_and_a_cleared_one_is_not(string? answered, string typed, string? expected)
    {
        var table = new ItemTable(ItemsOf(Item(0, "Oak", answered)));

        table.Type(0, 1, typed);

        Assert.AreEqual(expected, table.Items[0].Values["Value"]);
    }

    [TestMethod]
    [DataRow("12")]
    [DataRow("")]
    public void A_value_typed_over_and_cleared_is_null_even_where_it_was_answered_empty(string answered)
    {
        var table = new ItemTable(ItemsOf(Item(0, "Oak", answered)));

        table.Type(0, 1, "x");
        table.Type(0, 1, "");

        Assert.IsNull(table.Items[0].Values["Value"]);
    }

    [TestMethod]
    public void Typing_back_what_was_there_changes_nothing()
    {
        var table = Trees();

        table.Type(0, 0, "Oa");
        table.Type(0, 0, "Oak");

        Assert.IsFalse(table.IsChanged);
    }

    [TestMethod]
    public void A_line_break_shows_as_an_arrow_and_stays_what_it_was()
    {
        var table = new ItemTable(ItemsOf(Item(0, "a\r\nb")));
        Assert.AreEqual("a↵b", table.TextOf(0, 0));

        table.Type(0, 0, "a↵bc");

        Assert.AreEqual("a\r\nbc", table.Items[0].Values["Text"]);
    }

    [TestMethod]
    public void A_pasted_line_break_stays_one_when_its_item_is_edited()
    {
        var table = new ItemTable(ItemsOf());
        table.Paste(0, 0, ItemTable.Cells("\"red\nblue\""));

        table.Type(0, 0, "red↵blues");

        Assert.AreEqual("red\nblues", table.Items[0].Values["Text"]);
    }

    [TestMethod]
    public void A_column_that_can_t_be_changed_keeps_its_values()
    {
        var table = new ItemTable(new DesignerItems { Columns = [Column("Text"), Column("Name", readOnly: true)], Rows = [Item(0, "Oak", null, "oak")] });

        table.Type(0, 0, "Ash");

        Assert.AreEqual("oak", table.Items[0].Values["Name"]);
    }

    [TestMethod]
    public void Typing_in_the_last_row_makes_it_an_item_with_nothing_but_what_was_typed()
    {
        var table = new ItemTable(ItemsOf());

        table.Type(0, 0, "Fir");

        Assert.AreEqual("new:Fir,~,~,~", Shape(table.Items));
        Assert.HasCount(2, table.Rows);
        Assert.IsTrue(table.Rows[1].IsNew);
    }

    [TestMethod]
    public void A_column_that_can_t_be_changed_takes_no_typing_and_no_paste()
    {
        var table = new ItemTable(new DesignerItems { Columns = [Column("Text"), Column("Name", readOnly: true)], Rows = [] });

        table.Type(0, 1, "x");
        Assert.HasCount(1, table.Rows);
        table.Paste(0, 0, ItemTable.Cells("a\tb"));

        Assert.AreEqual(("a", null), (table.Items[0].Values["Text"], table.Items[0].Values["Name"]));
    }

    [TestMethod]
    [DataRow(Key.Enter, KeyModifiers.None, 0, 1, 1, 1)]
    [DataRow(Key.Enter, KeyModifiers.Shift, 0, 1, 0, 1)]
    [DataRow(Key.Enter, KeyModifiers.None, 3, 0, 3, 0)]
    [DataRow(Key.Up, KeyModifiers.None, 0, 2, 0, 2)]
    [DataRow(Key.Up, KeyModifiers.None, 2, 2, 1, 2)]
    [DataRow(Key.Down, KeyModifiers.None, 3, 1, 3, 1)]
    [DataRow(Key.Tab, KeyModifiers.None, 0, 0, 0, 1)]
    [DataRow(Key.Tab, KeyModifiers.None, 0, 3, 1, 0)]
    [DataRow(Key.Tab, KeyModifiers.Shift, 1, 0, 0, 3)]
    public void A_key_goes_from_a_cell_to_another(Key key, KeyModifiers modifiers, int row, int column, int toRow, int toColumn)
    {
        var table = Trees();

        Assert.AreEqual(new ItemCell(toRow, toColumn), table.Press(key, modifiers, new ItemCell(row, column)));
        Assert.IsFalse(table.IsChanged);
    }

    [TestMethod]
    [DataRow(Key.Tab, KeyModifiers.Shift, 0, 0)]
    [DataRow(Key.Tab, KeyModifiers.None, 3, 3)]
    [DataRow(Key.Escape, KeyModifiers.None, 0, 0)]
    [DataRow(Key.Delete, KeyModifiers.None, 0, 0)]
    [DataRow(Key.A, KeyModifiers.None, 0, 0)]
    public void A_key_the_table_has_no_use_for_is_left_to_the_window(Key key, KeyModifiers modifiers, int row, int column) =>
        Assert.IsNull(Trees().Press(key, modifiers, new ItemCell(row, column)));

    [TestMethod]
    [DataRow(Key.Up, 1, 0, "Pine Oak Elm")]
    [DataRow(Key.Down, 0, 1, "Pine Oak Elm")]
    [DataRow(Key.Up, 0, 0, "Oak Pine Elm")]
    // Nothing goes past the last row.
    [DataRow(Key.Down, 2, 2, "Oak Pine Elm")]
    [DataRow(Key.Up, 3, 3, "Oak Pine Elm")]
    public void Alt_with_an_arrow_moves_the_item_and_the_keyboard_with_it(Key key, int row, int to, string order)
    {
        var table = Trees();

        Assert.AreEqual(to, table.Press(key, KeyModifiers.Alt, new ItemCell(row, 1))?.Row);
        Assert.AreEqual(order, Texts(table));
    }

    [TestMethod]
    [DataRow(1, "Oak Elm")]
    [DataRow(3, "Oak Pine Elm")]
    public void Ctrl_with_Delete_deletes_the_item_and_never_the_last_row(int row, string left)
    {
        var table = Trees();

        table.Press(Key.Delete, KeyModifiers.Control, new ItemCell(row, 0));

        Assert.AreEqual(left, Texts(table));
        Assert.IsTrue(table.Rows[^1].IsNew);
    }

    [TestMethod]
    [DataRow(0, false, true, true)]
    [DataRow(1, true, true, true)]
    [DataRow(2, true, false, true)]
    // The last row is no item yet.
    [DataRow(3, false, false, false)]
    public void A_command_is_off_where_it_can_t_act(int row, bool up, bool down, bool delete)
    {
        var table = Trees();

        Assert.AreEqual((up, down, delete), (table.CanMove(row, -1), table.CanMove(row, 1), table.CanDelete(row)));
    }

    [TestMethod]
    [DataRow("a\r\nb\r\n", "a|b")]
    [DataRow("a\nb", "a|b")]
    [DataRow("a\n\nb", "a||b")]
    [DataRow("a\r\n", "a")]
    [DataRow("a\tb\tc\r\nd", "a,b,c|d")]
    [DataRow("a\t\r\n", "a,")]
    // Empty lines at the end add nothing.
    [DataRow("a\n\r\n\t\r\n", "a")]
    [DataRow("\r\n\r\n", "")]
    [DataRow("\"one\ntwo\"\t5\r\n", "one\ntwo,5")]
    [DataRow("\"say \"\"hi\"\"\nthen\"", "say \"hi\"\nthen")]
    // Quotes that hold no line break or tab are the cell's own.
    [DataRow("\"Hello\"\r\n", "\"Hello\"")]
    [DataRow("\"a\" tree\nb", "\"a\" tree|b")]
    [DataRow("\"never closed\nb", "\"never closed|b")]
    public void A_pasted_text_is_lines_of_cells(string text, string cells) =>
        Assert.AreEqual(cells, string.Join("|", ItemTable.Cells(text).Select(line => string.Join(",", line))));

    [TestMethod]
    [DataRow("Fir", "Fir")]
    [DataRow("Fir\r\n", "Fir")]
    [DataRow("Fir\nLarch", null)]
    [DataRow("Fir\t3", null)]
    [DataRow("\"a\nb\"", null)]
    public void One_cell_goes_into_the_cell_and_anything_more_makes_items(string text, string? cell) =>
        Assert.AreEqual(cell, ItemTable.OneCell(ItemTable.Cells(text)));

    [TestMethod]
    public void Pasted_lines_are_new_items_after_the_row_that_has_the_keyboard()
    {
        var table = Trees();

        var last = table.Paste(0, 0, ItemTable.Cells("Fir\t3\r\nLarch\r\n"));

        Assert.AreEqual("Oak Fir Larch Pine Elm", Texts(table));
        Assert.AreEqual(2, last);
        Assert.AreEqual("new:Fir,3,~,~", Shape([table.Items[1]]));
    }

    [TestMethod]
    public void Lines_pasted_in_the_last_row_go_at_the_end_and_the_last_row_stays()
    {
        var table = Trees();

        table.Paste(3, 0, ItemTable.Cells("Fir\nLarch"));

        Assert.AreEqual("Oak Pine Elm Fir Larch", Texts(table));
        Assert.IsTrue(table.Rows[^1].IsNew);
        Assert.HasCount(6, table.Rows);
    }

    [TestMethod]
    public void Lines_pasted_in_an_empty_item_take_its_place_as_new_items()
    {
        var table = new ItemTable(ItemsOf(Item(0, "Oak"), Item(1, ""), Item(2, "Elm")));

        table.Paste(1, 0, ItemTable.Cells("Fir\nLarch"));

        Assert.AreEqual("0:Oak,~,~,~ / new:Fir,~,~,~ / new:Larch,~,~,~ / 2:Elm,~,~,~", Shape(table.Items));
    }

    [TestMethod]
    // Past the last row the lines are new items, and the last row stays.
    public void Lines_pasted_in_a_column_after_the_first_fill_it_downwards()
    {
        var table = Trees();

        var last = table.Paste(0, 1, ItemTable.Cells("7\n\n9\n8\n6\n\n"));

        Assert.AreEqual("0:Oak,7,oak,~ / 1:Pine,~,~,evergreen / 2:Elm,9,~,~ / new:~,8,~,~ / new:~,6,~,~", Shape(table.Items));
        Assert.AreEqual(4, last);
        Assert.IsTrue(table.Rows[^1].IsNew);
    }

    [TestMethod]
    public void Columns_pasted_after_the_first_fill_the_columns_to_the_right_and_an_empty_line_clears_them()
    {
        var table = Trees();

        table.Paste(0, 2, ItemTable.Cells("n0\tt0\n\nn2\tt2\tmore"));

        Assert.AreEqual("0:Oak,12,n0,t0 / 1:Pine,15,~,~ / 2:Elm,~,n2,t2", Shape(table.Items));
    }

    [TestMethod]
    public void A_copied_row_pasted_back_is_a_new_item_and_a_number_is_there_once()
    {
        var table = new ItemTable(ItemsOf(Item(0, "a\nb", "say \"x\"", null, "t\tu")));

        table.Paste(1, 0, ItemTable.Cells(table.Copied()));

        Assert.AreEqual("0:a\nb,say \"x\",~,t\tu / new:a\nb,say \"x\",~,t\tu", Shape(table.Items));
    }

    [TestMethod]
    [DataRow(DesignerEditor.Text, false, 0, true)]
    [DataRow(DesignerEditor.Number, false, 0, true)]
    [DataRow(DesignerEditor.None, false, 0, false)]
    [DataRow(DesignerEditor.Picture, false, 0, false)]
    [DataRow(DesignerEditor.YesNo, false, 0, false)]
    // One that can't be changed needs no field.
    [DataRow(DesignerEditor.None, true, 0, true)]
    [DataRow(DesignerEditor.Text, false, 1, false)]
    public void A_dialog_opens_over_columns_it_has_a_field_for_and_items_under_no_other(DesignerEditor editor, bool readOnly, int maxLevel, bool opens) =>
        Assert.AreEqual(opens, ItemTable.CanEdit(new DesignerItems { Columns = [Column("Text"), Column("Other", editor: editor, readOnly: readOnly)], MaxLevel = maxLevel }));

    [TestMethod]
    public void No_dialog_opens_where_the_controls_differ() => Assert.IsFalse(ItemTable.CanEdit(null));
}
