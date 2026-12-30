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
/// The properties of the selection, by category. It shows them and passes what the user does to the view model, and nothing else of the
/// designer knows how.
/// </summary>
internal sealed class PropertyList : StackPanel
{
    private readonly FormDesignerViewModel designer;
    private readonly FoldedGroups folds;

    // Kept from one list to the next: a new group isn't in the window yet, and nothing in it could take the keyboard.
    private readonly Dictionary<string, FoldingGroup> groups = [];
    private IReadOnlyList<DesignerProperty> listed = [];
    private bool editable;
    private bool reaching;

    // A property's text the user is typing: the list isn't filled again until it is saved.
    private TextBox? typing;

    public PropertyList(FormDesignerViewModel designer, FoldedGroups folds)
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
        var focused = groups.Values.SelectMany(group => group.Rows.Children.OfType<Grid>())
            .FirstOrDefault(row => row.IsKeyboardFocusWithin)?.Tag as string;
        var shown = new List<FoldingGroup>();
        Control? again = null;
        foreach (var category in listed.GroupBy(property => property.Category))
        {
            if (!groups.TryGetValue(category.Key, out var group))
            {
                groups[category.Key] = group = new FoldingGroup(folds, "property/" + category.Key, category.Key);
            }

            shown.Add(group);
            group.Rows.Children.Clear();
            foreach (var property in category)
            {
                var row = Row(property);
                group.Rows.Children.Add(row);
                if (property.Name == focused)
                {
                    again = row.Children[1] is DockPanel line ? line.Children[1] : row.Children[1];
                }
            }
        }

        if (!Children.SequenceEqual(shown))
        {
            Children.Clear();
            Children.AddRange(shown);
        }

        if (again is not null && !again.Focus())
        {
            Dispatcher.UIThread.Post(() => again.Focus(), DispatcherPriority.Loaded);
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
        if (writable && property.Editor is DesignerEditor.Font)
        {
            var choose = Command("…", () => designer.ChooseFontAsync(form, of, property, AskFontAsync));
            ToolTip.SetTip(choose, Strings.DesignerFontButton);
            DockPanel.SetDock(choose, Dock.Right);
            value = new DockPanel { Children = { choose, value } };
        }

        var row = new Grid { Tag = property.Name, ColumnDefinitions = new ColumnDefinitions("*,*,Auto"), Background = Brushes.Transparent, Children = { name, value } };
        Grid.SetColumn(value, 1);
        if (writable && !renames && property is { IsDefault: false, Editor: not DesignerEditor.None })
        {
            var reset = Command("↺", () => designer.SetPropertyAsync(form, of, property, null));
            ToolTip.SetTip(reset, Strings.DesignerReset);
            row.Children.Add(reset);
            Grid.SetColumn(reset, 2);
        }

        if (property.Description.Length > 0)
        {
            ToolTip.SetTip(name, property.Description);
        }

        return row;
    }

    private Control Editor(DesignerProperty property, bool renames)
    {
        var (form, of) = (designer.Form, designer.PropertiesOf);
        switch (renames ? DesignerEditor.Text : property.Editor)
        {
            case DesignerEditor.None:
                return Shown(property);
            case DesignerEditor.YesNo:
                // Neither yes nor no while the selected controls differ.
                var check = new CheckBox { IsChecked = bool.TryParse(property.Value, out var yes) ? yes : null };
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
                return TextEditor(form, of, property);
        }
    }

    // Saved by Enter or when the keyboard goes elsewhere; Escape brings the value back, and so does a refusal.
    private TextBox TextEditor(FormItem? form, IReadOnlyList<DesignerControlName> of, DesignerProperty property)
    {
        var original = property.Value ?? string.Empty;
        var text = new TextBox { Text = original };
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

    // Only ever shown: an editor starts from the value itself.
    private static TextBlock Shown(DesignerProperty property) => new()
    {
        Text = property.Display ?? property.Choices.FirstOrDefault(choice => choice.Value == property.Value)?.Label ?? property.Value ?? string.Empty,
        TextTrimming = TextTrimming.CharacterEllipsis,
    };

    private static Button Command(string label, Func<Task> invoke)
    {
        var button = new Button { Content = label, Margin = new(2) };
        button.Click += (_, _) => _ = invoke();
        return button;
    }
}
