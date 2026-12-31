using Avalonia.Media;
using RDCore.HexIDE.Designer;
using RDCore.SDK.Platform.Protocol;

namespace RDCore.HexIDE.Tests;

[TestClass]
public sealed class ColorPropertyTests
{
    private static readonly DesignerChoice[] Names =
        [.. new[] { "Window", "WindowFrame", "MenuText", "WindowText", "Highlight", "HighlightText" }.Select(name => new DesignerChoice { Value = name, Label = name })];

    private static ChoiceList Opened(string? value)
    {
        var list = new ChoiceList(Names, value);
        list.Open();
        return list;
    }

    private static string Labels(ChoiceList list) => string.Join(" ", list.Listed.Select(choice => choice.Label));

    private static string? Active(ChoiceList list) => list.Active < 0 ? null : list.Listed[list.Active].Label;

    [TestMethod]
    [DataRow("WindowText", "WindowText")]
    [DataRow("#F0F0F0", null)]
    [DataRow(null, null)]
    public void The_list_opened_over_a_color_has_every_color_and_the_one_it_has_now_is_the_active_one(string? value, string? active)
    {
        var list = Opened(value);

        Assert.AreEqual((true, value ?? "", "Window WindowFrame MenuText WindowText Highlight HighlightText", active), (list.IsOpen, list.Text, Labels(list), Active(list)));
    }

    [TestMethod]
    [DataRow("high", "Highlight HighlightText", "Highlight")]
    [DataRow("window", "Window WindowFrame WindowText", "Window")]
    [DataRow("text", "MenuText WindowText HighlightText", "MenuText")]
    [DataRow("#12", "Window WindowFrame MenuText WindowText Highlight HighlightText", null)]
    [DataRow("", "Window WindowFrame MenuText WindowText Highlight HighlightText", null)]
    public void Typing_filters_the_list_and_a_text_no_color_has_or_none_lists_them_all(string typed, string listed, string? active)
    {
        var list = Opened("WindowText");
        list.Type("high");

        list.Type(typed);

        Assert.AreEqual((listed, active), (Labels(list), Active(list)));
    }

    [TestMethod]
    public void Escape_closes_the_list_and_brings_the_value_back_and_leaving_then_sets_nothing()
    {
        var list = Opened("WindowText");
        list.Type("high");

        list.Cancel();

        Assert.AreEqual((false, false, "WindowText"), (list.IsOpen, list.IsTyped, list.Text));
        Assert.IsNull(list.Leave());
    }

    [TestMethod]
    public void The_arrows_stop_at_the_ends_and_Enter_takes_the_active_color_once()
    {
        var list = Opened("WindowText");
        list.Move(1);
        list.Move(1);
        list.Move(1);
        Assert.AreEqual(("HighlightText", "WindowText"), (Active(list), list.Text));
        list.MovePage(down: false);
        Assert.AreEqual("Window", Active(list));

        Assert.AreEqual("Window", list.Take());

        Assert.AreEqual((false, "Window"), (list.IsOpen, list.Text));
        Assert.IsNull(list.Leave());
        list.Open();
        Assert.IsNull(list.Take());
    }

    [TestMethod]
    public void A_click_takes_a_color_of_the_list_as_it_is_filtered()
    {
        var list = Opened("WindowText");
        list.Type("high");

        Assert.AreEqual("HighlightText", list.Take(1));
    }

    [TestMethod]
    [DataRow("#12AB34", "#12AB34")]
    [DataRow("menutext", "MenuText")]
    [DataRow("WindowText", null)]
    [DataRow("windowtext", null)]
    public void A_text_is_set_by_Enter_and_by_leaving_alike_a_color_s_name_whatever_its_case(string typed, string? set)
    {
        foreach (var finish in new Func<ChoiceList, string?>[] { list => list.Take(), list => list.Leave() })
        {
            var list = Opened("WindowText");
            list.Type(typed);

            Assert.AreEqual(set, finish(list));

            Assert.AreEqual((false, set ?? "WindowText"), (list.IsTyped, list.Text));
            Assert.IsNull(list.Leave());
        }
    }

    [TestMethod]
    public void Leaving_the_field_takes_the_text_and_not_the_color_the_list_was_on()
    {
        var list = Opened("Window");
        list.Type("high");
        list.Move(1);

        Assert.AreEqual("high", list.Leave());
    }

    [TestMethod]
    public void A_list_closed_from_outside_leaves_what_is_typed()
    {
        var list = Opened("Window");
        list.Type("#12");

        list.Close();

        Assert.AreEqual((false, true, "#12"), (list.IsOpen, list.IsTyped, list.Text));
        list.Type("#123456");
        Assert.AreEqual("#123456", list.Take());
    }

    [TestMethod]
    [DataRow("#F0a0B0", "#fff0a0b0")]
    [DataRow("Window", null)]
    [DataRow("#F0A", null)]
    [DataRow("#80F0A0B0", null)]
    [DataRow("", null)]
    public void A_swatch_has_the_color_of_a_value_that_is_one(string value, string? color) =>
        Assert.AreEqual(color is null ? null : Color.Parse(color), ColorText.Of(value));

    [TestMethod]
    [DataRow("#F0F0F0", "#A0B0C0", nameof(PickerClosing.Away), "#A0B0C0")]
    [DataRow("#F0F0F0", "#A0B0C0", nameof(PickerClosing.Confirmed), "#A0B0C0")]
    [DataRow("#F0F0F0", "#A0B0C0", nameof(PickerClosing.Cancelled), null)]
    [DataRow("#f0f0f0", "#F0F0F0", nameof(PickerClosing.Confirmed), null)]
    [DataRow("Window", "#FFFFFF", nameof(PickerClosing.Away), null)]
    [DataRow("Window", "#FFFFFF", nameof(PickerClosing.Confirmed), "#FFFFFF")]
    [DataRow("Window", "#FFFFFF", nameof(PickerClosing.Cancelled), null)]
    public void A_closed_picker_sets_its_color_unless_it_was_given_up_or_changed_nothing(string value, string color, string closing, string? set) =>
        Assert.AreEqual(set, ColorText.Chosen(value, Color.Parse(color), Enum.Parse<PickerClosing>(closing)));
}
