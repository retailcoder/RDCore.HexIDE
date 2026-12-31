using Avalonia.Controls;
using RDCore.HexIDE.Designer;

namespace RDCore.HexIDE.Tests;

[TestClass]
public sealed class FormDesignerViewTests
{
    [TestMethod]
    public void The_properties_are_in_the_wide_column_and_the_splitter_in_the_narrow_one()
    {
        var (tools, form, splitter, properties) = (new Panel(), new Panel(), new Panel(), new Panel());

        var body = FormDesignerView.Body(tools, form, splitter, properties);

        Assert.AreEqual(GridLength.Auto, WidthOf(tools));
        Assert.AreEqual(GridLength.Star, WidthOf(form));
        Assert.AreEqual(new GridLength(4), WidthOf(splitter));
        Assert.AreEqual(new GridLength(220), WidthOf(properties));

        CollectionAssert.AreEquivalent(new[] { tools, form, splitter, properties }, body.Children);

        GridLength WidthOf(Control part) => body.ColumnDefinitions[Grid.GetColumn(part)].Width;
    }
}
