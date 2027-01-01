using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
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

    // The rows by the property's name, all of one form and one selection: another has rows of its own.
    private Dictionary<string, PropertyRow> rows = [];
    private FormItem? on;
    private IReadOnlyList<DesignerControlName> of = [];
    private IReadOnlyList<DesignerProperty> listed = [];
    private bool editable;
    private bool reaching;

    // A property's text the user is typing, or whose list or picker is open: the properties aren't listed again until the user is done.
    private Control? typing;

    /// <summary>
    /// Whether the user is typing a property's text, or has its list or picker open.
    /// </summary>
    public bool IsTyping => typing is not null;

    /// <param name="designer">The designer.</param>
    /// <param name="folds">The folded groups; null for a list by name, without groups.</param>
    public PropertyList(FormDesignerViewModel designer, FoldedGroups? folds)
    {
        this.designer = designer;
        this.folds = folds;
        Margin = new(2);
    }

    /// <summary>
    /// Shows the view model's properties as they are now. The rows of the same selection stay, each with the new values in it, so that the
    /// keyboard, the caret, an open list and a click pressed on one stay too.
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
        var last = rows.Values.FirstOrDefault(row => row.IsKeyboardFocusWithin);
        var (focused, onText) = (last?.Property.Name, last?.OnText is true);

        // A control that was renamed is the same control still.
        var same = designer.Form == on && of.Select(designer.Current).SequenceEqual(designer.PropertiesOf);
        (on, of) = (designer.Form, designer.PropertiesOf);
        var before = same ? rows : [];
        rows = listed.ToDictionary(property => property.Name, property =>
            before.GetValueOrDefault(property.Name) is { } row && row.Property.Category == property.Category ? row : new PropertyRow(this));
        foreach (var property in listed)
        {
            rows[property.Name].Show(property);
        }

        if (folds is null)
        {
            Keep.Only(Children, [.. designer.PropertiesByName.Select(property => rows[property.Name])]);
        }
        else
        {
            ShowGroups(folds);
        }

        // The row that had the keyboard is another one now, or what had it is gone from it.
        if (focused is not null && rows.TryGetValue(focused, out var again) && again.HasLostKeyboard(last!)
            && again.Target(onText) is { } target && !target.Focus())
        {
            Dispatcher.UIThread.Post(() => target.Focus(), DispatcherPriority.Loaded);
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
            Keep.Only(group.Rows.Children, [.. category.OrderBy(FormDesignerViewModel.PlaceOf).Select(property => rows[property.Name])]);
        }

        foreach (var hidden in groups.Values.Except(shown))
        {
            hidden.Rows.Children.Clear();
        }

        Keep.Only(Children, [.. shown]);
    }

    // A list or a picker is closed, with a value to set or null. The properties may have waited for it.
    private void Done(PropertyRow row, string? value)
    {
        typing = null;
        if (value is not null)
        {
            _ = row.SetAsync(value);
        }

        Dispatcher.UIThread.Post(Update);
    }

    private async Task<DesignerFont?> AskFontAsync(DesignerFont? font) =>
        TopLevel.GetTopLevel(this) is Window owner ? await FontDialog.AskAsync(owner, font) : null;

    // The system's own dialog.
    private async Task<string?> AskPictureAsync(string property, DesignerPictureFiles files)
    {
        if (TopLevel.GetTopLevel(this) is not { StorageProvider: var storage })
        {
            return null;
        }

        var chosen = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Strings.DesignerPictureTitle(property),
            SuggestedStartLocation = await storage.TryGetFolderFromPathAsync(files.ProjectFolder!),
            FileTypeFilter = [new FilePickerFileType(Strings.DesignerPictureTypes) { Patterns = PictureFiles.PatternsOf(files.Extensions, OperatingSystem.IsLinux()) }],
        });
        return chosen.Count == 1 ? chosen[0].TryGetLocalPath() : null;
    }

    private async Task AskItemsAsync(DesignerItems items, Func<IReadOnlyList<DesignerItem>, Task<string?>> apply)
    {
        if (TopLevel.GetTopLevel(this) is Window owner)
        {
            var name = of.Count > 1 ? Strings.DesignerControlCount(of.Count) : of.Count == 1 ? of[0].Name : on?.Name ?? string.Empty;
            await new ItemsDialog(Strings.DesignerItemsTitle(name), items, apply).ShowDialog(owner);
        }
    }

    // Whether the view has what a property is changed with: one it has nothing for shows its value only.
    internal static bool Edits(DesignerProperty property) => property.Editor switch
    {
        DesignerEditor.Text or DesignerEditor.Number or DesignerEditor.YesNo or DesignerEditor.Choice or DesignerEditor.Color or DesignerEditor.Font
            or DesignerEditor.Sides or DesignerEditor.Picture => true,
        DesignerEditor.Items => ItemTable.CanEdit(property.Items),
        _ => false,
    };

    /// <summary>
    /// The text shown for a value that isn't edited in place: an editor starts from the value itself.
    /// </summary>
    /// <param name="property">The property.</param>
    public static string TextOf(DesignerProperty property) =>
        property.Display ?? property.Choices.FirstOrDefault(choice => choice.Value == property.Value)?.Label ?? property.Value ?? string.Empty;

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

    // What decides which controls a row is made of. A row whose property changes in one of these gets new ones for its value.
    private readonly record struct RowKind(bool Writable, bool Renames, DesignerEditor Editor, bool HasChoices);

    // One property's row. It stays from one answer to the next: its handlers are attached once, and read the property as it is then.
    private sealed class PropertyRow : Grid
    {
        private readonly PropertyList list;
        private readonly TextBlock name = new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        private RowKind? built;
        private Action fill = () => { };
        private Button? reset;
        private Control? main;
        private Control? swatch;

        // The value is being put in its control, which isn't the user's doing.
        private bool filling;

        public PropertyRow(PropertyList list)
        {
            this.list = list;
            ColumnDefinitions = new ColumnDefinitions("*,*,24");
            MinHeight = ControlSize.Row;
            Margin = new(0, ControlSize.RowGap / 2);
            RowHighlight.OfRow(this);
            Children.Add(name);
            // Before the text, which takes the key for itself even when it is empty.
            AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        }

        public DesignerProperty Property { get; private set; } = null!;

        // Whether the keyboard is on the text beside a swatch.
        public bool OnText => (main as ChoiceBox)?.IsKeyboardFocusWithin is true;

        public Task<bool> SetAsync(string? value) => list.designer.SetPropertyAsync(list.on, list.of, Property, value);

        public void Show(DesignerProperty property)
        {
            Property = property;
            Tag = property.Name;
            var renames = list.designer.Renames(property);
            var writable = list.editable && !property.IsReadOnly && Edits(property);
            name.Text = FormDesignerViewModel.LabelOf(property);
            // A screen reader says the name the code has.
            AutomationProperties.SetName(name, property.Name);
            name.FontWeight = property.IsDefault ? FontWeight.Normal : FontWeight.Bold;
            // The whole name, which may be cut.
            ToolTip.SetTip(name, property.Description.Length > 0 ? $"{name.Text}\n{property.Description}" : name.Text);
            var kind = new RowKind(writable, renames, property.Editor, property.Choices.Count > 0);
            if (kind != built)
            {
                Build(kind);
                built = kind;
            }

            filling = true;
            fill();
            filling = false;
            reset?.IsVisible = !property.IsDefault;
        }

        // What takes the keyboard when the row had it: the text beside a swatch when it was there, else the first control of the value.
        public Control? Target(bool onText)
        {
            var target = onText || swatch is not { IsVisible: true } ? main : swatch;
            return target switch
            {
                ChoiceBox box => box.Field,
                SideSwitches sides => sides.Switches[0],
                _ => target,
            };
        }

        // Another row had the keyboard, or this one did and its controls changed or the reset button it was on is gone.
        public bool HasLostKeyboard(PropertyRow had) => had != this || !IsKeyboardFocusWithin || reset is { IsVisible: false, IsFocused: true };

        // Delete takes a picture away, but in a path the key is the text's. A picture the form holds itself has no text.
        private void OnKey(object? sender, KeyEventArgs e)
        {
            if (e.Key is Key.Delete && built is { Writable: true, Editor: DesignerEditor.Picture } && !Property.IsDefault
                && e.Source is not TextBox { Text.Length: > 0 })
            {
                e.Handled = true;
                _ = RemovePictureAsync();
            }
        }

        private Task RemovePictureAsync() => list.designer.RemovePictureAsync(list.on, list.of, Property);

        private Task ChooseAsync() => Property.Editor switch
        {
            DesignerEditor.Font => list.designer.ChooseFontAsync(list.on, list.of, Property, list.AskFontAsync),
            DesignerEditor.Items => list.designer.ChooseItemsAsync(list.on, list.of, Property, list.AskItemsAsync),
            _ => list.designer.ChoosePictureAsync(list.on, list.of, Property, AskPictureAsync),
        };

        // The user goes on from the property once the dialog is closed, unless they have gone elsewhere.
        private async Task<string?> AskPictureAsync(DesignerPictureFiles files)
        {
            try
            {
                return await list.AskPictureAsync(Property.Name, files);
            }
            finally
            {
                if (TopLevel.GetTopLevel(this)?.FocusManager is { } keyboard
                    && (keyboard.GetFocusedElement() is not Visual focused || this.IsVisualAncestorOf(focused)))
                {
                    main?.Focus();
                }
            }
        }

        private void Build(RowKind kind)
        {
            // All but the name and the edge its highlight draws.
            Children.RemoveRange(2, Children.Count - 2);
            (reset, swatch) = (null, null);
            var value = kind.Writable || kind.Renames ? Editor(kind) : Shown();
            main = value;
            if (kind.Editor is DesignerEditor.Color)
            {
                value = Colored(kind.Writable, value);
            }

            if (kind is { Writable: true, Editor: DesignerEditor.Font or DesignerEditor.Items or DesignerEditor.Picture })
            {
                var choose = Command("…", ChooseAsync);
                Says(choose, kind.Editor switch
                {
                    DesignerEditor.Font => Strings.DesignerFontButton,
                    DesignerEditor.Items => Strings.DesignerItemsButton(FormDesignerViewModel.LabelOf(Property)),
                    _ => Strings.DesignerPictureButton(Property.Name),
                });
                if (kind.Editor is DesignerEditor.Picture)
                {
                    var inner = fill;
                    fill = () =>
                    {
                        inner();
                        // A form of no project has no file to choose.
                        choose.IsVisible = Property.PictureFiles is not null;
                    };
                }
                else
                {
                    // The button is what takes the keyboard: the text beside it can't.
                    main = choose;
                }

                // In the order the Tab key goes.
                SetColumn(choose, 1);
                value = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { value, choose } };
            }

            Grid.SetColumn(value, 1);
            Children.Add(value);
            if (kind is { Writable: true, Renames: false, Editor: not DesignerEditor.None })
            {
                // A picture has no default to go back to: it is there or not.
                var removes = kind.Editor is DesignerEditor.Picture;
                reset = removes ? Command("✕", RemovePictureAsync) : Command("↺", () => SetAsync(null));
                Says(reset, removes ? Strings.DesignerPictureRemove(Property.Name) : Strings.DesignerReset);
                Grid.SetColumn(reset, 2);
                Children.Add(reset);
            }
        }

        // What a button does, for a mouse over it and for a screen reader.
        private static void Says(Button button, string does)
        {
            ToolTip.SetTip(button, does);
            AutomationProperties.SetName(button, does);
        }

        // The color beside its value. Controls that differ have no color to show.
        private DockPanel Colored(bool writable, Control value)
        {
            Control square = null!;
            square = writable
                ? ColorSwatch.Picker(Property.Name, () => Property.Value ?? string.Empty, () => list.typing = square, chosen => list.Done(this, chosen))
                : ColorSwatch.Shown(Property.Value ?? string.Empty);
            DockPanel.SetDock(square, Dock.Left);
            swatch = square;
            var inner = fill;
            fill = () =>
            {
                inner();
                square.IsVisible = Property.Value is not null;
                ColorSwatch.Show(square, Property.Name, Property.Value ?? string.Empty);
            };
            return new DockPanel { Children = { square, value } };
        }

        private Control Editor(RowKind kind)
        {
            switch (kind.Renames ? DesignerEditor.Text : kind.Editor)
            {
                case DesignerEditor.None:
                // The value is the document's own text of the font, or empty for a collection: only its button sets it.
                case DesignerEditor.Font:
                case DesignerEditor.Items:
                    return Shown();
                case DesignerEditor.Sides:
                    var sides = new SideSwitches(Property, value => _ = SetAsync(value));
                    fill = () => sides.Show(Property);
                    return sides;
                case DesignerEditor.YesNo:
                    var check = new CheckBox { MinHeight = ControlSize.Row, Padding = new(0) };
                    check.IsCheckedChanged += (_, _) =>
                    {
                        if (!filling && check.IsChecked is { } value)
                        {
                            _ = SetAsync(value ? bool.TrueString : bool.FalseString);
                        }
                    };
                    // Neither yes nor no while the selected controls differ.
                    fill = () => check.IsChecked = bool.TryParse(Property.Value, out var yes) ? yes : null;
                    return check;
                case DesignerEditor.Choice:
                    var choices = new ComboBox
                    {
                        MinHeight = ControlSize.Row,
                        Padding = new(3, 0),
                        VerticalContentAlignment = VerticalAlignment.Center,
                        HorizontalAlignment = HorizontalAlignment.Stretch,
                        ItemTemplate = new FuncDataTemplate<DesignerChoice>((choice, _) => new TextBlock { Text = choice?.Label }),
                    };
                    choices.SelectionChanged += (_, _) =>
                    {
                        if (!filling && choices.SelectedItem is DesignerChoice choice)
                        {
                            _ = SetAsync(choice.Value);
                        }
                    };
                    fill = () =>
                    {
                        // The same choices keep their items, and an open list with them.
                        if (choices.ItemsSource is not IEnumerable<DesignerChoice> offered || !offered.SequenceEqual(Property.Choices))
                        {
                            choices.ItemsSource = Property.Choices;
                        }

                        choices.SelectedItem = Property.Choices.FirstOrDefault(choice => choice.Value == Property.Value);
                    };
                    return choices;
                case DesignerEditor.Picture:
                    var path = TextEditor();
                    AutomationProperties.SetName(path, Property.Name);
                    var inner = fill;
                    fill = () =>
                    {
                        inner();
                        // What the language server says of a picture the form holds isn't a path to type in.
                        path.PlaceholderText = Property.Value is null ? null : Property.Display;
                    };
                    return path;
                default:
                    return kind.HasChoices && !kind.Renames ? ChoiceEditor() : TextEditor();
            }
        }

        private TextBlock Shown()
        {
            var text = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            fill = () =>
            {
                text.Text = TextOf(Property);
                ToolTip.SetTip(text, text.Text.Length > 0 ? text.Text : null);
            };
            return text;
        }

        private ChoiceBox ChoiceEditor()
        {
            ChoiceBox box = null!;
            box = new ChoiceBox(Property, () => list.typing = box, value => list.Done(this, value));
            fill = () => box.Refresh(Property);
            return box;
        }

        // Saved by Enter or when the keyboard goes elsewhere; Escape brings the value back, and so does a refusal.
        private TextBox TextEditor()
        {
            var text = new TextBox { MinHeight = ControlSize.Row, Padding = new(3, 0), VerticalContentAlignment = VerticalAlignment.Center };
            string Original() => Property.Value ?? string.Empty;
            fill = () =>
            {
                if (text.Text != Original())
                {
                    text.Text = Original();
                }

                ToolTip.SetTip(text, Original().Length > 0 ? Original() : null);
            };
            text.TextChanged += (_, _) => list.typing = text.IsKeyboardFocusWithin && text.Text != Original() ? text : list.typing == text ? null : list.typing;
            async void Save()
            {
                if (list.typing != text)
                {
                    return;
                }

                list.typing = null;
                var typed = text.Text ?? string.Empty;
                var saving = SetAsync(typed);
                // The list may have waited for this text.
                Dispatcher.UIThread.Post(list.Update);
                try
                {
                    if (!await saving && text.Text == typed)
                    {
                        text.Text = Original();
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
                    text.Text = Original();
                    e.Handled = true;
                }
            };
            return text;
        }
    }
}
