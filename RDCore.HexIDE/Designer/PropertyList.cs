using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using RDCore.HexIDE.Platform;
using RDCore.HexIDE.Resources;
using RDCore.SDK.Platform.Protocol;

namespace RDCore.HexIDE.Designer;

/// <summary>
/// The properties of the selection, by category or by name. It shows them and passes what the user does to the view model, and nothing else of
/// the designer knows how.
/// </summary>
internal sealed class PropertyList : StackPanel
{
    private readonly FormDesignerViewModel designer;
    private readonly FoldedGroups? folds;

    // Kept from one list to the next: a new group isn't in the window yet, and nothing in it could take the keyboard.
    private readonly Dictionary<string, FoldingGroup> groups = [];
    private IEnumerable<Grid> rows = [];
    private IReadOnlyList<DesignerProperty> listed = [];
    private bool editable;
    private bool reaching;

    // A property's text the user is typing, or whose list or picker is open: the properties aren't listed again until the user is done.
    private Control? typing;

    /// <param name="designer">The designer.</param>
    /// <param name="folds">The folded groups; null for a list by name, without groups.</param>
    public PropertyList(FormDesignerViewModel designer, FoldedGroups? folds)
    {
        this.designer = designer;
        this.folds = folds;
        Margin = new(2);
    }

    /// <summary>
    /// Shows the view model's properties as they are now, leaving the keyboard on the property it was on.
    /// </summary>
    public void Update()
    {
        if (typing is not null || (ReferenceEquals(listed, designer.Properties) && editable == designer.CanEdit && reaching == designer.CanReachCode))
        {
            return;
        }

        listed = designer.Properties;
        editable = designer.CanEdit;
        reaching = designer.CanReachCode;
        var last = rows.FirstOrDefault(row => row.IsKeyboardFocusWithin);
        var focused = last?.Tag as string;
        var onText = last?.Children[1] is DockPanel { Children: [_, ChoiceBox { IsKeyboardFocusWithin: true }] };
        if (folds is null)
        {
            rows = [.. designer.PropertiesByName.Select(Row)];
            Children.Clear();
            Children.AddRange(rows);
        }
        else
        {
            ShowGroups(folds);
        }

        var again = rows.FirstOrDefault(row => row.Tag as string == focused)?.Children[1];
        again = again is DockPanel line ? line.Children[onText ? 1 : 0] : again;
        again = again is ChoiceBox box ? box.Field : again;
        if (again is not null && !again.Focus())
        {
            Dispatcher.UIThread.Post(() => again.Focus(), DispatcherPriority.Loaded);
        }
    }

    // The groups are in the order of the language server's properties.
    private void ShowGroups(FoldedGroups folded)
    {
        var shown = new List<FoldingGroup>();
        foreach (var category in listed.GroupBy(property => property.Category))
        {
            if (!groups.TryGetValue(category.Key, out var group))
            {
                groups[category.Key] = group = new FoldingGroup(folded, "property/" + category.Key, category.Key);
            }

            shown.Add(group);
            group.Rows.Children.Clear();
            group.Rows.Children.AddRange(category.Select(Row));
        }

        rows = [.. shown.SelectMany(group => group.Rows.Children.OfType<Grid>())];
        if (!Children.SequenceEqual(shown))
        {
            Children.Clear();
            Children.AddRange(shown);
        }
    }

    private Grid Row(DesignerProperty property)
    {
        var (form, of) = (designer.Form, designer.PropertiesOf);
        var renames = designer.Renames(property);
        var writable = editable && !property.IsReadOnly;
        var name = new TextBlock { Text = property.Name, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        name.FontWeight = property.IsDefault ? FontWeight.Normal : FontWeight.Bold;
        var value = writable || renames ? Editor(property, renames) : Shown(property);
        // Controls that differ have no color to show.
        if (property is { Editor: DesignerEditor.Color, Value: { } color })
        {
            var swatch = writable ? Picker(form, of, property, color) : ColorSwatch.Shown(color);
            DockPanel.SetDock(swatch, Dock.Left);
            value = new DockPanel { Children = { swatch, value } };
        }

        if (writable && property.Editor is DesignerEditor.Font)
        {
            var choose = Command("…", () => designer.ChooseFontAsync(form, of, property, AskFontAsync));
            ToolTip.SetTip(choose, Strings.DesignerFontButton);
            DockPanel.SetDock(choose, Dock.Right);
            // The button is what takes the keyboard: the text beside it can't.
            value = new DockPanel { Children = { choose, value } };
        }

        var row = new Grid
        {
            Tag = property.Name,
            ColumnDefinitions = new ColumnDefinitions("*,*,24"),
            MinHeight = ControlSize.Row,
            Margin = new(0, ControlSize.RowGap / 2),
            Background = Brushes.Transparent,
            Children = { name, value },
        };
        Grid.SetColumn(value, 1);
        if (writable && !renames && property is { IsDefault: false, Editor: not DesignerEditor.None })
        {
            var reset = Command("↺", () => designer.SetPropertyAsync(form, of, property, null));
            ToolTip.SetTip(reset, Strings.DesignerReset);
            row.Children.Add(reset);
            Grid.SetColumn(reset, 2);
        }

        // The whole name, which may be cut.
        ToolTip.SetTip(name, property.Description.Length > 0 ? $"{property.Name}\n{property.Description}" : property.Name);
        return row;
    }

    private Control Editor(DesignerProperty property, bool renames)
    {
        var (form, of) = (designer.Form, designer.PropertiesOf);
        switch (renames ? DesignerEditor.Text : property.Editor)
        {
            case DesignerEditor.None:
            // The value is the document's own text of the font, which only its button sets.
            case DesignerEditor.Font:
                return Shown(property);
            case DesignerEditor.YesNo:
                // Neither yes nor no while the selected controls differ.
                var check = new CheckBox { MinHeight = ControlSize.Row, Padding = new(0), IsChecked = bool.TryParse(property.Value, out var yes) ? yes : null };
                check.IsCheckedChanged += (_, _) =>
                {
                    if (check.IsChecked is { } value)
                    {
                        _ = designer.SetPropertyAsync(form, of, property, value ? bool.TrueString : bool.FalseString);
                    }
                };
                return check;
            case DesignerEditor.Choice:
                var choices = new ComboBox
                {
                    MinHeight = ControlSize.Row,
                    Padding = new(3, 0),
                    VerticalContentAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    ItemsSource = property.Choices,
                    ItemTemplate = new FuncDataTemplate<DesignerChoice>((choice, _) => new TextBlock { Text = choice?.Label }),
                    SelectedItem = property.Choices.FirstOrDefault(choice => choice.Value == property.Value),
                };
                choices.SelectionChanged += (_, _) =>
                {
                    if (choices.SelectedItem is DesignerChoice choice)
                    {
                        _ = designer.SetPropertyAsync(form, of, property, choice.Value);
                    }
                };
                return choices;
            default:
                return property.Choices.Count > 0 && !renames ? ChoiceEditor(form, of, property) : TextEditor(form, of, property);
        }
    }

    private ChoiceBox ChoiceEditor(FormItem? form, IReadOnlyList<DesignerControlName> of, DesignerProperty property)
    {
        ChoiceBox box = null!;
        return box = new ChoiceBox(property, () => typing = box, value => Done(form, of, property, value));
    }

    private Button Picker(FormItem? form, IReadOnlyList<DesignerControlName> of, DesignerProperty property, string value)
    {
        Button swatch = null!;
        return swatch = ColorSwatch.Picker(property.Name, value, () => typing = swatch, chosen => Done(form, of, property, chosen));
    }

    // A list or a picker is closed, with a value to set or null. The properties may have waited for it.
    private void Done(FormItem? form, IReadOnlyList<DesignerControlName> of, DesignerProperty property, string? value)
    {
        typing = null;
        if (value is not null)
        {
            _ = designer.SetPropertyAsync(form, of, property, value);
        }

        Dispatcher.UIThread.Post(Update);
    }

    // Saved by Enter or when the keyboard goes elsewhere; Escape brings the value back, and so does a refusal.
    private TextBox TextEditor(FormItem? form, IReadOnlyList<DesignerControlName> of, DesignerProperty property)
    {
        var original = property.Value ?? string.Empty;
        var text = new TextBox { Text = original, MinHeight = ControlSize.Row, Padding = new(3, 0), VerticalContentAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(text, original.Length > 0 ? original : null);
        text.TextChanged += (_, _) => typing = text.IsKeyboardFocusWithin && text.Text != original ? text : typing == text ? null : typing;
        async void Save()
        {
            if (typing != text)
            {
                return;
            }

            typing = null;
            var typed = text.Text ?? string.Empty;
            var saving = designer.SetPropertyAsync(form, of, property, typed);
            // The list may have waited for this text.
            Dispatcher.UIThread.Post(Update);
            try
            {
                if (!await saving && text.Text == typed)
                {
                    text.Text = original;
                }
            }
            catch (Exception ex)
            {
                Failures.Record(ex);
            }
        }

        text.LostFocus += (_, _) => Save();
        text.KeyDown += (_, e) =>
        {
            if (e.Key is Key.Enter)
            {
                Save();
                e.Handled = true;
            }
            else if (e.Key is Key.Escape)
            {
                text.Text = original;
                e.Handled = true;
            }
        };
        return text;
    }

    private async Task<DesignerFont?> AskFontAsync(DesignerFont? font) =>
        TopLevel.GetTopLevel(this) is Window owner ? await FontDialog.AskAsync(owner, font) : null;

    /// <summary>
    /// The text shown for a value that isn't edited in place: an editor starts from the value itself.
    /// </summary>
    /// <param name="property">The property.</param>
    public static string TextOf(DesignerProperty property) =>
        property.Display ?? property.Choices.FirstOrDefault(choice => choice.Value == property.Value)?.Label ?? property.Value ?? string.Empty;

    private static TextBlock Shown(DesignerProperty property)
    {
        var text = new TextBlock { Text = TextOf(property), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(text, text.Text.Length > 0 ? text.Text : null);
        return text;
    }

    private static Button Command(string label, Func<Task> invoke)
    {
        var button = new Button
        {
            Content = label,
            Margin = new(1, 0),
            Width = ControlSize.Row,
            MinHeight = ControlSize.Row,
            Padding = new(0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        button.Click += (_, _) => _ = invoke();
        return button;
    }
}
