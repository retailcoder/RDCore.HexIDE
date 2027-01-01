using System.Globalization;
using System.Resources;
using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using HexIDE.Addins;
using NSubstitute;
using RDCore.HexIDE.Designer;
using RDCore.HexIDE.Resources;
using RDCore.SDK.Platform.Protocol;

namespace RDCore.HexIDE.Tests;

[TestClass]
// Avalonia registers its controls' properties as they are first made, which two threads can't do at once.
[DoNotParallelize]
public sealed class FormDesignerViewTests
{
    // A property edited with something the view doesn't have is shown, never typed in: a text field would write over it.
    [TestMethod]
    [DataRow(DesignerEditor.Text, true)]
    [DataRow(DesignerEditor.Sides, true)]
    // A picture is a path, which is typed.
    [DataRow(DesignerEditor.Picture, true)]
    [DataRow((DesignerEditor)999, false)]
    public void An_editor_the_list_doesn_t_know_is_not_a_text_field(DesignerEditor editor, bool edits) =>
        Assert.AreEqual(edits, PropertyList.Edits(new DesignerProperty { Name = "Padding", Editor = editor }));

    private static DesignerProperty Anchor(string? value) => new()
    {
        Name = "Anchor",
        Value = value,
        Editor = DesignerEditor.Sides,
        Choices = [.. new[] { "Left", "Top", "Right", "Bottom" }.Select(side => new DesignerChoice { Value = side, Label = side.ToUpperInvariant() })],
    };

    private static string States(SideSwitches sides) => string.Join(" ", sides.Switches.Select(side => side.IsChecked switch { true => "on", false => "off", _ => "?" }));

    // As an assistive tool does it, which is as a click and the space bar do.
    private static void Toggle(ToggleButton side) => ((IToggleProvider)ControlAutomationPeer.CreatePeerForElement(side)).Toggle();

    [TestMethod]
    [DataRow("Left, Top", "on on off off", 2, "Left, Top, Right")]
    [DataRow("Left, Top", "on on off off", 0, "Top")]
    [DataRow("Bottom", "off off off on", 3, "None")]
    [DataRow("None", "off off off off", 1, "Top")]
    // The controls selected differ: the first side turned on is the only one.
    [DataRow(null, "? ? ? ?", 2, "Right")]
    public void A_switch_sets_the_sides_that_are_then_on(string? value, string shown, int side, string set)
    {
        var made = new List<string>();
        var sides = new SideSwitches(Anchor(value), made.Add);
        sides.Show(Anchor(value));
        Assert.AreEqual(shown, States(sides));

        Toggle(sides.Switches[side]);

        Assert.AreEqual(set, string.Join("|", made));
    }

    [TestMethod]
    public void The_switches_show_another_value_without_setting_one()
    {
        var made = new List<string>();
        var sides = new SideSwitches(Anchor("Left"), made.Add);
        sides.Show(Anchor("Left"));

        sides.Show(Anchor("Top, Bottom"));

        Assert.AreEqual(("off on off on", 0), (States(sides), made.Count));
    }

    [TestMethod]
    public void Each_switch_takes_the_keyboard_and_has_the_property_and_its_side_for_a_name()
    {
        var sides = new SideSwitches(Anchor("Left"), _ => { });

        sides.Show(Anchor("Left"));

        CollectionAssert.AreEqual(
            new[] { "LEFT", "TOP", "RIGHT", "BOTTOM" }.Select(side => Strings.DesignerSideOf("Anchor", side)).ToList(),
            sides.Switches.Select(AutomationProperties.GetName).ToList());
        Assert.IsTrue(sides.Switches.All(side => side.Focusable && side.IsTabStop));
    }

    [TestMethod]
    [DataRow("en", "Anchor: Left")]
    [DataRow("fr", "Anchor : Left")]
    public void A_side_s_name_is_written_as_each_language_writes_it(string language, string name) =>
        Assert.AreEqual(name, string.Format(CultureInfo.InvariantCulture, Texts.GetString(nameof(Strings.DesignerSideOf), new(language))!, "Anchor", "Left"));

    // The parts are laid out for real: a panel in the wrong place, or without a width, is seen here.
    [TestMethod]
    [DataRow(900.0, true, 140.0, 260.0)]
    [DataRow(560.0, true, 110.0, 200.0)]
    [DataRow(300.0, true, 36.0, 200.0)]
    [DataRow(900.0, false, 0.0, 260.0)]
    public void Each_panel_has_its_width_beside_the_form_which_has_the_rest(double window, bool hasToolbox, double left, double right)
    {
        var (toolbox, form, properties) = (new Panel(), new Panel(), new Panel());
        var panels = new SidePanels(new PanelLayout(new(), _ => { }), toolbox, form, properties);
        panels.ShowToolbox(hasToolbox);

        panels.Measure(new Size(window, 400));
        panels.Arrange(new Rect(0, 0, window, 400));

        var border = PanelBorder.Thickness;
        var start = hasToolbox ? left + border : 0;
        if (hasToolbox)
        {
            Assert.AreEqual(new Rect(0, 0, left, 400), toolbox.Bounds);
        }

        Assert.AreEqual(new Rect(start, 0, window - start - border - right, 400), form.Bounds);
        Assert.AreEqual(new Rect(window - right, 0, right, 400), properties.Bounds);
    }

    [TestMethod]
    [DataRow(35.0, 36.0, false)]
    [DataRow(119.0, 119.0, false)]
    [DataRow(120.0, 120.0, true)]
    [DataRow(201.0, 200.0, true)]
    public void The_toolbox_has_its_limits_and_shows_names_from_120_pixels(double given, double width, bool names)
    {
        var layout = new PanelLayout(new(), _ => { });

        layout.Resize(DesignerPanel.Toolbox, given);

        Assert.AreEqual(width, layout.WidthOf(DesignerPanel.Toolbox));
        Assert.AreEqual(names, layout.ShowsNames);
    }

    [TestMethod]
    [DataRow(199.0, 200.0)]
    [DataRow(333.0, 333.0)]
    [DataRow(481.0, 480.0)]
    public void The_Properties_panel_has_its_limits(double given, double width)
    {
        var layout = new PanelLayout(new(), _ => { });

        layout.Resize(DesignerPanel.Properties, given);

        Assert.AreEqual(width, layout.WidthOf(DesignerPanel.Properties));
    }

    [TestMethod]
    public void The_widths_the_tab_and_the_form_are_kept_for_the_next_session_a_width_once_its_border_is_let_go()
    {
        List<PanelSettings> kept = [];
        var layout = new PanelLayout(new(), kept.Add);
        layout.Keep();
        layout.Resize(DesignerPanel.Toolbox, 50);
        layout.Resize(DesignerPanel.Toolbox, 60);
        Assert.IsEmpty(kept);

        layout.Keep();
        layout.Resize(DesignerPanel.Properties, 300);
        layout.Keep();
        layout.Tab = PropertiesTab.Events;
        layout.Form = "Boats.rdform";

        Assert.AreEqual(new PanelSettings { Toolbox = 60 }, kept[0]);
        Assert.AreEqual(new PanelSettings { Toolbox = 60, Properties = 300, Tab = "Events", Form = "Boats.rdform" }, kept[^1]);
        var next = new PanelLayout(kept[^1], _ => { });
        Assert.AreEqual((60.0, 300.0, PropertiesTab.Events, "Boats.rdform"),
            (next.WidthOf(DesignerPanel.Toolbox), next.WidthOf(DesignerPanel.Properties), next.Tab, next.Form));
    }

    [TestMethod]
    public void The_grid_s_two_boxes_are_on_at_first_and_kept_each_on_its_own()
    {
        List<PanelSettings> kept = [];
        var layout = new PanelLayout(new(), kept.Add);
        Assert.AreEqual((true, true), (layout.SnapToGrid, layout.ShowGrid));

        layout.SnapToGrid = false;
        Assert.AreEqual((false, true), (new PanelLayout(kept[^1], _ => { }).SnapToGrid, layout.ShowGrid));
        layout.SnapToGrid = true;
        layout.ShowGrid = false;

        var next = new PanelLayout(kept[^1], _ => { });
        Assert.AreEqual((true, false), (next.SnapToGrid, next.ShowGrid));
    }

    [TestMethod]
    [DataRow("en", "Snap to grid", "Show grid")]
    [DataRow("fr", "Aligner sur la grille", "Afficher la grille")]
    public void The_grid_s_two_boxes_are_named_in_both_languages(string language, string snap, string show) =>
        Assert.AreEqual((snap, show), (Texts.GetString(nameof(Strings.DesignerSnapToGrid), new(language)), Texts.GetString(nameof(Strings.DesignerShowGrid), new(language))));

    // Without a picture of the icon here (no platform to draw with): what the button says is what is checked.
    [TestMethod]
    public void A_button_of_the_bar_is_square_with_an_icon_alone_and_says_its_name_while_disabled_too()
    {
        var button = Bar.Button(new Button(), BarIcons.Undo, "Undo (Ctrl+Z)");

        Assert.AreEqual(("Undo (Ctrl+Z)", "Undo (Ctrl+Z)", true),
            (AutomationProperties.GetName(button), ToolTip.GetTip(button), ToolTip.GetShowOnDisabled(button)));
        Assert.AreEqual(button.Width, button.MinHeight);
        Assert.IsInstanceOfType<Avalonia.Controls.Shapes.Path>(button.Content);
    }

    [TestMethod]
    public void A_row_under_the_pointer_is_highlighted_less_than_one_that_is_chosen()
    {
        var text = new SolidColorBrush(Colors.White);

        var hover = (ISolidColorBrush)RowHighlight.Of(text, RowHighlight.Hover)!;
        var chosen = (ISolidColorBrush)RowHighlight.Of(text, RowHighlight.Chosen)!;
        var both = (ISolidColorBrush)RowHighlight.Of(text, RowHighlight.ChosenHover)!;

        Assert.IsTrue(hover.Opacity > 0 && hover.Opacity * 2 <= chosen.Opacity && chosen.Opacity < both.Opacity && both.Opacity < 0.5);
        Assert.AreEqual(Colors.White, chosen.Color);
    }

    [TestMethod]
    public void The_font_s_size_steps_by_a_point_from_the_size_shown_and_is_named()
    {
        var box = FontDialog.SizeBox(8.25);

        Assert.AreEqual((8.25m, 1m, 0m, 2048m), (box.Value, box.Increment, box.Minimum, box.Maximum));
        Assert.AreEqual(8.25.ToString(CultureInfo.CurrentCulture), box.Text);
        Assert.AreEqual(Strings.DesignerFontSize, AutomationProperties.GetName(box));
        Assert.IsNull(FontDialog.SizeBox(null).Value);
    }

    [TestMethod]
    [DataRow(8.25, SpinDirection.Increase, 9.25)]
    [DataRow(9.25, SpinDirection.Decrease, 8.25)]
    [DataRow(1.25, SpinDirection.Decrease, 0.25)]
    [DataRow(1.0, SpinDirection.Decrease, 1.0)]
    [DataRow(2048.0, SpinDirection.Increase, 2048.0)]
    [DataRow(null, SpinDirection.Increase, 1.0)]
    public void A_step_of_the_font_s_size_is_a_point_and_stays_among_a_font_s_sizes(double? from, SpinDirection direction, double to)
    {
        var box = FontDialog.SizeBox(from);

        box.Step(direction);

        Assert.AreEqual((decimal)to, box.Value);
    }

    [TestMethod]
    [DataRow("en-US", "8,5", 8.25)]
    [DataRow("en-US", "8,25", 8.25)]
    [DataRow("en-US", "8.5", 8.5)]
    [DataRow("fr-CA", "8,5", 8.5)]
    public void The_font_s_size_reads_no_separator_of_thousands(string culture, string typed, double size)
    {
        var box = FontDialog.SizeBox(8.25);
        box.NumberFormat = CultureInfo.GetCultureInfo(culture).NumberFormat;
        var field = WithField(box);

        field.Text = typed;

        Assert.AreEqual((decimal)size, box.Value);
    }

    [TestMethod]
    public void The_field_of_the_font_s_size_has_the_name_a_screen_reader_says()
    {
        var field = WithField(FontDialog.SizeBox(8.25));

        Assert.AreEqual(Strings.DesignerFontSize, AutomationProperties.GetName(field));
    }

    // The size's box as a window has it, initialized and with the field it reads what is typed from.
    private static TextBox WithField(NumericUpDown box)
    {
        var field = new TextBox { Name = "PART_TextBox" };
        box.Template = new FuncControlTemplate<NumericUpDown>((_, names) => field.RegisterInNameScope(names));
        // The box reads a text once it is initialized, which only a window does of itself.
        typeof(StyledElement).GetMethod("InitializeIfNeeded", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.Invoke(box, null);
        box.ApplyTemplate();
        return field;
    }

    [TestMethod]
    [DataRow("#000000", "#FFFFFFFF")]
    [DataRow("#FFFFFF", "#FF000000")]
    [DataRow("#D0D0D0", null)]
    [DataRow("#0A2850", null)]
    public void A_row_has_an_outline_on_a_high_contrast_theme_alone(string highlight, string? outline) =>
        Assert.AreEqual(outline is null ? null : Color.Parse(outline), RowHighlight.OutlineOf(new SolidColorBrush(Color.Parse(highlight)), 1));

    // The theme's face would be lighter, on a dark theme, than a highlight, which lets what is behind show.
    [TestMethod]
    public void A_tool_of_the_toolbox_has_no_face_of_the_theme_s_at_rest()
    {
        var tool = new ToggleButton();

        RowHighlight.OfTool(tool);

        Assert.AreSame(Brushes.Transparent, tool.Background);
    }

    [TestMethod]
    public void Two_buttons_of_the_bar_that_go_together_touch_and_the_one_that_is_on_is_on_top()
    {
        var snap = Bar.Button(new ToggleButton(), BarIcons.SnapToGrid, "Snap to grid");
        var show = Bar.Button(new ToggleButton(), BarIcons.ShowGrid, "Show grid");

        var pair = Bar.Group(snap, show);
        show.IsChecked = true;

        Assert.AreEqual((-1.0, default(Thickness), default(Thickness)), (pair.Spacing, snap.Margin, show.Margin));
        Assert.AreEqual((0, 1), (snap.ZIndex, show.ZIndex));
        show.IsChecked = false;
        Assert.AreEqual(0, show.ZIndex);
    }

    [TestMethod]
    public void A_toggle_of_the_bar_is_tinted_with_an_accent_border_while_it_is_on_only()
    {
        var toggle = Bar.Button(new ToggleButton(), BarIcons.SnapToGrid, "Snap to grid");
        toggle.Template = new FuncControlTemplate<ToggleButton>((_, _) => new ContentPresenter());
        toggle.ApplyStyling();
        toggle.ApplyTemplate();
        var painted = (ContentPresenter)toggle.GetVisualChildren().Single();
        painted.ApplyStyling();
        Assert.IsNull(painted.BorderBrush);

        toggle.IsChecked = true;
        Assert.AreEqual((Accent.Tint, Accent.Line), (painted.Background, painted.BorderBrush));

        toggle.IsChecked = false;
        Assert.IsNull(painted.Background);
        Assert.AreEqual("Snap to grid", AutomationProperties.GetName(toggle));
    }

    [TestMethod]
    public void The_chosen_tab_is_semibold_with_a_line_under_it_and_the_others_are_not()
    {
        var tab = PropertiesPanel.Tab(new TabNames(), null, "Events", new Panel());
        tab.ApplyTemplate();
        var line = (Border)tab.GetVisualChildren().Single();

        tab.IsSelected = true;
        Assert.AreEqual((FontWeight.SemiBold, 1.0, Accent.Line), (tab.FontWeight, line.Opacity, line.BorderBrush));

        tab.IsSelected = false;
        Assert.AreEqual((FontWeight.Normal, true), (tab.FontWeight, line.Opacity < 1));
        Assert.AreNotEqual(Accent.Line, line.BorderBrush);
    }

    [TestMethod]
    [DataRow("en", "Undo (Ctrl+Z)", "Redo (Ctrl+Y)", "Delete (Del)")]
    [DataRow("fr", "Annuler (Ctrl+Z)", "Rétablir (Ctrl+Y)", "Supprimer (Suppr)")]
    public void The_bar_s_names_have_their_shortcuts_in_both_languages(string language, string undo, string redo, string delete) =>
        Assert.AreEqual((undo, redo, delete), (Texts.GetString(nameof(Strings.DesignerUndo), new(language)),
            Texts.GetString(nameof(Strings.DesignerRedo), new(language)), Texts.GetString(nameof(Strings.DesignerDelete), new(language))));

    private static readonly ResourceManager Texts = new("RDCore.HexIDE.Resources.Strings", typeof(Strings).Assembly);

    [TestMethod]
    public void A_width_or_a_tab_edited_by_hand_that_can_t_be_is_as_near_as_it_can()
    {
        var layout = new PanelLayout(new PanelSettings { Toolbox = -4, Properties = 9000, Tab = "7" }, _ => { });

        Assert.AreEqual((36.0, 480.0, PropertiesTab.ByCategory),
            (layout.WidthOf(DesignerPanel.Toolbox), layout.WidthOf(DesignerPanel.Properties), layout.Tab));
    }

    [TestMethod]
    public void A_panel_a_narrow_window_made_narrower_has_its_width_back_with_the_room()
    {
        List<PanelSettings> kept = [];
        var layout = new PanelLayout(new PanelSettings { Toolbox = 180, Properties = 400 }, kept.Add) { Room = 700 };
        Assert.AreEqual((180.0, 280.0), (layout.WidthOf(DesignerPanel.Toolbox), layout.WidthOf(DesignerPanel.Properties)));

        layout.Keep();
        layout.Room = 1200;

        Assert.AreEqual((180.0, 400.0), (layout.WidthOf(DesignerPanel.Toolbox), layout.WidthOf(DesignerPanel.Properties)));
        Assert.IsEmpty(kept);
    }

    // An arrow moves the border the way it points, whichever side its panel is on.
    [TestMethod]
    [DataRow(true, Key.Right, 108.0)]
    [DataRow(true, Key.Left, 92.0)]
    [DataRow(false, Key.Right, 292.0)]
    [DataRow(false, Key.Left, 308.0)]
    [DataRow(true, Key.Home, 36.0)]
    [DataRow(false, Key.End, 480.0)]
    public void A_border_is_moved_with_the_keyboard(bool toolbox, Key key, double width)
    {
        var panel = toolbox ? DesignerPanel.Toolbox : DesignerPanel.Properties;
        var layout = new PanelLayout(new PanelSettings { Toolbox = 100, Properties = 300 }, _ => { });

        layout.Resize(panel, PanelBorder.WidthAfter(panel, key, layout.WidthOf(panel))!.Value);

        Assert.AreEqual(width, layout.WidthOf(panel));
        Assert.IsNull(PanelBorder.WidthAfter(panel, Key.Tab, width));
    }

    [TestMethod]
    [DataRow(Key.Right, "ByCategory", "AToZ")]
    [DataRow(Key.Right, "Events", "ByCategory")]
    [DataRow(Key.Left, "ByCategory", "Events")]
    [DataRow(Key.Home, "Events", "ByCategory")]
    [DataRow(Key.End, "ByCategory", "Events")]
    [DataRow(Key.Enter, "AToZ", null)]
    public void The_arrows_Home_and_End_go_from_tab_to_tab(Key key, string from, string? to) =>
        Assert.AreEqual(to, PropertiesPanel.TabAfter(key, Enum.Parse<PropertiesTab>(from))?.ToString());

    // Each tab asks for 16 for its icon, 4, and its name: 80, 40 and 60.
    [TestMethod]
    [DataRow(210.0, true, 90.0, 140.0)]
    [DataRow(180.0, true, 80.0, 120.0)]
    [DataRow(177.0, false, 59.0, 118.0)]
    public void The_tabs_show_their_names_while_all_fit_whole_and_else_their_icons_alone(double width, bool named, double second, double third)
    {
        var names = new TabNames();
        var texts = new[] { 60.0, 20, 40 }.Select(wide => new Panel { Width = wide, Height = 16 }).ToArray();
        var icons = texts.Select(_ => new Panel { Width = 16, Height = 16 }).ToArray();
        var row = new TabRow(names);
        row.Children.AddRange(texts.Select((text, i) => new TabHeader(names, icons[i], text)));

        // Wide first: the names have to go, not only to stay away.
        foreach (var room in new[] { 600, width })
        {
            row.Measure(new Size(room, 30));
            row.Arrange(new Rect(0, 0, room, 30));
        }

        CollectionAssert.AreEqual(new[] { 0.0, second, third }, row.Children.Select(tab => tab.Bounds.X).ToArray());
        Assert.IsTrue(icons.All(icon => icon.Bounds.Width == 16));
        Assert.AreEqual(named ? 80 : 16, row.Children[0].DesiredSize.Width);
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(false, true)]
    [DataRow(true, true)]
    public void An_event_says_in_words_that_it_is_the_default_one_and_has_a_procedure(bool isDefault, bool isHandled)
    {
        var said = EventList.NameOf(new DesignerEvent { Name = "Click", IsDefault = isDefault, IsHandled = isHandled });

        StringAssert.StartsWith(said, "Click");
        Assert.AreEqual(isDefault, said.Contains(Strings.DesignerEventIsDefault));
        Assert.AreEqual(isHandled, said.Contains(Strings.DesignerEventIsHandled));
    }

    [TestMethod]
    public void A_font_is_shown_as_the_server_words_it() =>
        Assert.AreEqual("MS Sans Serif, 8.25 pt", PropertyList.TextOf(new DesignerProperty { Name = "Font", Value = "<Font Name=\"MS Sans Serif\" />", Display = "MS Sans Serif, 8.25 pt" }));

    [TestMethod]
    [DataRow("fr", "fr")]
    [DataRow("fr-CA", "fr-CA")]
    [DataRow("pseudo", null)]
    [DataRow("", null)]
    [DataRow(null, null)]
    public void The_texts_are_in_the_language_HexIDE_names_when_it_is_one(string? named, string? culture) =>
        Assert.AreEqual(culture is null ? null : CultureInfo.GetCultureInfo(culture), IdeLanguage.CultureOf(named));

    // HexIDE leaves a code window in front of a tool that is open behind it, and says nothing of it.
    [TestMethod]
    [DataRow(true, 1)]
    [DataRow(false, 2)]
    public void A_window_that_doesn_t_show_once_it_was_asked_for_is_put_back_in_front(bool shows, int registered)
    {
        List<IToolWindowHandle> handles = [];
        Action? check = null;
        using var window = new DesignerWindow(() =>
        {
            handles.Add(Substitute.For<IToolWindowHandle>());
            return handles[^1];
        }, () => shows, later => check = later);

        window.Show();
        check!();

        Assert.HasCount(registered, handles);
        handles[0].Received(1).Show();
        handles[0].Received(registered - 1).Dispose();
        handles[^1].Received(1).Show();
        handles[^1].DidNotReceive().Dispose();
    }

    [TestMethod]
    public void A_window_taken_out_meanwhile_isn_t_put_back()
    {
        var registered = 0;
        Action? check = null;
        var window = new DesignerWindow(() =>
        {
            registered++;
            return Substitute.For<IToolWindowHandle>();
        }, () => false, later => check = later);
        window.Show();
        window.Dispose();

        check!();

        Assert.AreEqual(1, registered);
    }
}
