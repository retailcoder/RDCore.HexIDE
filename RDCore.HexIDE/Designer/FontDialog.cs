using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using RDCore.HexIDE.Platform;
using RDCore.HexIDE.Resources;
using RDCore.SDK.Platform.Protocol;

namespace RDCore.HexIDE.Designer;

/// <summary>
/// The dialog behind a font's <c>[...]</c>: its name, size, styles, and a sample of them.
/// </summary>
internal sealed class FontDialog : RDCoreDialog
{
    private readonly DesignerFont? original;
    private readonly TextBox name = new();
    private readonly NumericUpDown size;
    private readonly CheckBox bold = new() { Content = Strings.DesignerFontBold };
    private readonly CheckBox italic = new() { Content = Strings.DesignerFontItalic };
    private readonly CheckBox underline = new() { Content = Strings.DesignerFontUnderline };
    private readonly CheckBox strikethrough = new() { Content = Strings.DesignerFontStrikethrough };
    private readonly TextBlock sample = new() { Text = Strings.DesignerFontSample, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button ok = new() { Content = Strings.Ok, IsDefault = true, MinWidth = 80, Margin = new(4) };

    /// <summary>
    /// The dialog over a font, empty where the selected controls differ. It closes with the font chosen, or with null.
    /// </summary>
    /// <param name="original">The font, or null.</param>
    public FontDialog(DesignerFont? original) : base(Strings.DesignerFontTitle)
    {
        this.original = original;
        size = SizeBox(original?.Size);
        // As tall as the name's box, whatever the text's size: the theme's spinner alone is taller.
        size.Bind(HeightProperty, name.GetObservable(BoundsProperty, bounds => bounds.Height > 0 ? bounds.Height : double.NaN));
        Width = 360;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        name.Text = original?.Name ?? string.Empty;
        bold.IsChecked = original?.IsBold ?? false;
        italic.IsChecked = original?.IsItalic ?? false;
        underline.IsChecked = original?.IsUnderline ?? false;
        strikethrough.IsChecked = original?.IsStrikethrough ?? false;

        var installed = new ListBox
        {
            Height = 120,
            ItemsSource = FontManager.Current.SystemFonts.Select(family => family.Name).Order(StringComparer.CurrentCultureIgnoreCase).ToList(),
        };
        installed.SelectedItem = name.Text;
        installed.SelectionChanged += (_, _) =>
        {
            if (installed.SelectedItem is string family)
            {
                name.Text = family;
            }
        };

        var cancel = new Button { Content = Strings.DesignerCancel, IsCancel = true, MinWidth = 80, Margin = new(4) };
        cancel.Click += (_, _) => Close(null);
        ok.Click += (_, _) => Close(Chosen());
        name.TextChanged += (_, _) => Preview();
        size.PropertyChanged += (_, e) =>
        {
            if (e.Property == NumericUpDown.TextProperty)
            {
                Preview();
            }
        };
        foreach (var check in new[] { bold, italic, underline, strikethrough })
        {
            check.IsCheckedChanged += (_, _) => Preview();
        }

        Content = new StackPanel
        {
            Margin = new Thickness(12),
            Spacing = 4,
            Children =
            {
                new Label { Content = Strings.DesignerFontName, Target = name },
                name,
                installed,
                new Label { Content = Strings.DesignerFontSize, Target = size },
                size,
                new WrapPanel { ItemSpacing = 8, LineSpacing = 4, Children = { bold, italic, underline, strikethrough } },
                new Border { Height = 60, Child = sample, ClipToBounds = true },
                new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { ok, cancel } },
            },
        };
        Opened += (_, _) => name.Focus();
        Preview();
    }

    /// <summary>
    /// The box of the size, in points: its buttons and the Up and Down keys step by one point, above 0 and up to the most a font takes. What is typed is
    /// read from its text, in the user's number format, so a fraction stays as it is.
    /// </summary>
    /// <param name="points">The size it starts with; null where the selected controls differ.</param>
    internal static FontSizeBox SizeBox(double? points)
    {
        var box = new FontSizeBox
        {
            // The box puts its limits on a text once it is left: a size under 1 stays as it was typed.
            Minimum = 0,
            Maximum = (decimal)FontChoice.LargestSize,
            Increment = 1,
            NumberFormat = CultureInfo.CurrentCulture.NumberFormat,
            // As the text is read for the font: no separator of thousands, so "8,5" is not 85 where the comma is one.
            ParsingNumberStyle = NumberStyles.Float,
            Value = (decimal?)points,
            Text = points?.ToString(CultureInfo.CurrentCulture) ?? string.Empty,
        };
        AutomationProperties.SetName(box, Strings.DesignerFontSize);
        return box;
    }

    /// <summary>
    /// Asks for a font; null when the user cancels.
    /// </summary>
    public static Task<DesignerFont?> AskAsync(Window owner, DesignerFont? font) => new FontDialog(font).ShowDialog<DesignerFont?>(owner);

    private DesignerFont? Chosen() => FontChoice.Of(original, name.Text, size.Text,
        bold.IsChecked is true, italic.IsChecked is true, underline.IsChecked is true, strikethrough.IsChecked is true);

    private void Preview()
    {
        var font = Chosen();
        ok.IsEnabled = font is not null;
        if (font is null)
        {
            return;
        }

        sample.FontFamily = new FontFamily(font.Name);
        // A point is a 72nd of an inch, and a unit of Avalonia a 96th.
        sample.FontSize = font.Size * 96 / 72;
        sample.FontWeight = (FontWeight)font.Weight;
        sample.FontStyle = font.IsItalic ? FontStyle.Italic : FontStyle.Normal;
        var decorations = new TextDecorationCollection();
        if (font.IsUnderline)
        {
            decorations.AddRange(TextDecorations.Underline);
        }

        if (font.IsStrikethrough)
        {
            decorations.AddRange(TextDecorations.Strikethrough);
        }

        sample.TextDecorations = decorations;
    }
}

/// <summary>
/// A box of a font's size: a step never leaves the sizes a font takes.
/// </summary>
internal sealed class FontSizeBox : NumericUpDown
{
    // The theme's template is a NumericUpDown's.
    protected override Type StyleKeyOverride => typeof(NumericUpDown);

    /// <summary>
    /// A step up or down, as a button or a key makes it.
    /// </summary>
    /// <param name="direction">Which way.</param>
    public void Step(SpinDirection direction) => OnSpin(new SpinEventArgs(Spinner.SpinEvent, direction));

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        // The theme puts room around the field in the box's own edge: without it the box is as tall as the name's box above it.
        if (e.NameScope.Find<TextBox>("PART_TextBox") is { } field)
        {
            field.Margin = default;
            // The field takes the keyboard: a screen reader says its name, not the box's.
            AutomationProperties.SetName(field, AutomationProperties.GetName(this));
        }
    }

    protected override void OnSpin(SpinEventArgs e)
    {
        if (Value is null)
        {
            // Nothing shown, as where the selected controls differ: the first step is 1 point.
            Value = 1;
        }
        else if (e.Direction is SpinDirection.Increase || Value > Increment)
        {
            base.OnSpin(e);
        }
    }
}

/// <summary>
/// The font a dialog's fields say.
/// </summary>
internal static class FontChoice
{
    /// <summary>The largest size of a font, in points.</summary>
    public const double LargestSize = 2048;

    /// <summary>
    /// The font of the fields, or null while the name is empty or the size isn't a size. The weight is the original one's unless bold was
    /// toggled: then 700 or 400.
    /// </summary>
    public static DesignerFont? Of(DesignerFont? original, string? name, string? size, bool bold, bool italic, bool underline, bool strikethrough)
    {
        if (string.IsNullOrWhiteSpace(name) || !double.TryParse(size, NumberStyles.Float, CultureInfo.CurrentCulture, out var points)
            || points is not (> 0 and <= LargestSize))
        {
            return null;
        }

        return new DesignerFont
        {
            Name = name.Trim(),
            Size = points,
            Weight = original is not null && original.IsBold == bold ? original.Weight : bold ? 700 : 400,
            IsBold = bold,
            IsItalic = italic,
            IsUnderline = underline,
            IsStrikethrough = strikethrough,
        };
    }
}
