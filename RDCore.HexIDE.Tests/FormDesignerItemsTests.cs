using Avalonia.Controls;
using Avalonia.LogicalTree;
using RDCore.HexIDE.Designer;
using RDCore.HexIDE.Resources;
using RDCore.SDK.Platform.Protocol;

namespace RDCore.HexIDE.Tests;

// The items of a list, as the dialog that stays open saves them.
public sealed partial class FormDesignerTests
{
    private static DesignerProperty ItemsProperty(params string[] texts) => new()
    {
        Name = "Items",
        Value = "",
        Editor = DesignerEditor.Items,
        Items = new DesignerItems
        {
            Columns = [new DesignerProperty { Name = "Text", Value = "", Editor = DesignerEditor.Text }],
            Rows = [.. texts.Select((text, from) => new DesignerItem { From = from, Values = new Dictionary<string, string?> { ["Text"] = text } })],
        },
    };

    private static IReadOnlyList<DesignerItem> Typed(string text) => [new DesignerItem { Values = new Dictionary<string, string?> { ["Text"] = text } }];

    // Opens the dialog of the items listed; what it saves with is kept until the test ends it.
    private async Task<(Func<IReadOnlyList<DesignerItem>, Task<string?>> Save, TaskCompletionSource Close, Task Choosing)> OpenItemsAsync()
    {
        server.Properties = [ItemsProperty("Oak")];
        await designer.OpenAsync();
        await designer.SelectAsync([Control("ok")]);
        Func<IReadOnlyList<DesignerItem>, Task<string?>>? save = null;
        var close = new TaskCompletionSource();
        var choosing = designer.ChooseItemsAsync(designer.Form, designer.PropertiesOf, designer.Properties.Single(), (_, apply) =>
        {
            save = apply;
            return close.Task;
        });
        return (save!, close, choosing);
    }

    [TestMethod]
    public async Task The_items_are_set_whole_by_one_action_which_one_Undo_takes_back()
    {
        var (save, _, _) = await OpenItemsAsync();

        Assert.IsNull(await save(Typed("Fir")));

        var action = server.Edited.Single().Action;
        Assert.AreEqual((DesignerActionKind.Set, "Items", "ok", "Fir"), (action.Kind, action.Property, action.Controls.Single().Name, action.Items!.Single().Values["Text"]));
        Assert.IsNull(action.Value);
        Assert.AreNotEqual(Boats, files.Text(Document));
        await designer.UndoAsync();
        Assert.AreEqual(Boats, files.Text(Document));
        Assert.IsFalse(designer.CanUndo);
    }

    [TestMethod]
    public async Task A_refusal_is_what_the_dialog_is_told_and_nothing_is_written()
    {
        var (save, _, _) = await OpenItemsAsync();
        server.Refusal = "two items are named oak";

        Assert.AreEqual("two items are named oak", await save(Typed("Fir")));

        Assert.AreEqual(Boats, files.Text(Document));
        server.Refusal = null;
        Assert.IsNull(await save(Typed("Fir")));
        Assert.AreNotEqual(Boats, files.Text(Document));
    }

    [TestMethod]
    [DataRow(false)]
    // The window has looked at the file since, and read its new text by itself.
    [DataRow(true)]
    public async Task A_text_that_changed_with_the_same_items_takes_the_new_ones(bool looked)
    {
        var (save, _, _) = await OpenItemsAsync();
        files.Put(Document, Boats + "<!-- mine -->\n");
        if (looked)
        {
            await designer.LookAsync();
        }

        var asked = server.Asked.Count;

        Assert.IsNull(await save(Typed("Fir")));

        Assert.IsTrue(server.Asked.Count > asked);
        Assert.Contains("<!-- mine -->", server.Edited.Single().Text);
        Assert.Contains("<!-- mine -->", files.Text(Document));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task A_text_that_changed_with_other_items_takes_none_each_time_it_is_asked(bool looked)
    {
        var (save, _, _) = await OpenItemsAsync();
        files.Put(Document, Boats + "<!-- mine -->\n");
        server.Properties = [ItemsProperty("Oak", "Pine")];
        if (looked)
        {
            await designer.LookAsync();
        }

        Assert.AreEqual(Strings.DesignerItemsChanged, await save(Typed("Fir")));
        Assert.AreEqual(Strings.DesignerItemsChanged, await save(Typed("Fir")));

        Assert.IsEmpty(server.Edited);
        Assert.AreEqual(Boats + "<!-- mine -->\n", files.Text(Document));
    }

    [TestMethod]
    public async Task Items_listed_before_the_text_changed_are_checked_against_it()
    {
        server.Properties = [ItemsProperty("Oak")];
        await designer.OpenAsync();
        await designer.SelectAsync([Control("ok")]);
        var listed = designer.Properties.Single();
        // With none the dialog never opens, and the wait for its callback below would never end.
        Assert.IsNotNull(listed.Items, "the server gave no items to edit");
        var later = new TaskCompletionSource();
        server.PropertiesGoOn = later.Task;
        files.Put(Document, Boats + "<!-- mine -->\n");
        server.Properties = [ItemsProperty("Oak", "Pine")];
        var looking = designer.LookAsync();
        string? why = null;

        var choosing = designer.ChooseItemsAsync(designer.Form, designer.PropertiesOf, listed, async (_, save) =>
        {
            later.SetResult();
            why = await save(Typed("Fir"));
        });
        await looking;
        await choosing;

        Assert.AreEqual(Strings.DesignerItemsChanged, why);
        Assert.IsEmpty(server.Edited);
    }

    [TestMethod]
    public async Task Items_saved_once_another_form_is_shown_are_set_on_neither()
    {
        var (save, _, _) = await OpenItemsAsync();
        await designer.ShowAsync(designer.Forms[1]);

        Assert.AreEqual(Strings.DesignerItemsChanged, await save(Typed("Fir")));

        Assert.IsEmpty(server.Edited);
    }

    // The row of a property that is a collection: its count, and its button where a dialog has a field for every column.
    [TestMethod]
    [DoNotParallelize]
    [DataRow(DesignerEditor.Text, true)]
    [DataRow(DesignerEditor.Picture, false)]
    public void The_row_of_the_items_has_a_button_where_the_dialog_has_its_fields(DesignerEditor column, bool button) => OnOneThread(async () =>
    {
        var items = ItemsProperty("Oak");
        server.Properties = [items with { Display = "1 item", Items = items.Items! with { Columns = [items.Items.Columns[0] with { Editor = column }] } }];
        await designer.OpenAsync();
        var list = new PropertyList(designer, folds: null);

        list.Update();

        var row = list.Children.OfType<Grid>().Single();
        var controls = row.GetLogicalDescendants().ToList();
        Assert.Contains("1 item", controls.OfType<TextBlock>().Select(text => text.Text));
        Assert.IsEmpty(controls.OfType<TextBox>());
        Assert.AreEqual(button, controls.OfType<Button>().Any(each => Equals(each.Content, "…")));
    });
}
