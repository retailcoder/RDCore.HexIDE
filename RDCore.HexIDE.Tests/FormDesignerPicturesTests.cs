using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.LogicalTree;
using RDCore.HexIDE.Designer;
using RDCore.HexIDE.Resources;
using RDCore.SDK.Client;
using RDCore.SDK.Platform.Protocol;

namespace RDCore.HexIDE.Tests;

// The file of a picture, chosen in a dialog and copied to the project.
public sealed partial class FormDesignerTests
{
    private static readonly string Logo = Path.Combine(Path.GetTempPath(), "Home", "logo.png");
    private static string LogoCopy => Path.Combine(Root, "assets", "logo.png");

    private static DesignerProperty PictureProperty(string value = "", string? display = null, string copyFolder = "assets") => new()
    {
        Name = "Picture",
        Value = value,
        Display = display,
        IsDefault = value.Length == 0 && display is null,
        Editor = DesignerEditor.Picture,
        PictureFiles = new DesignerPictureFiles
        {
            ProjectFolder = new Uri(Root + Path.DirectorySeparatorChar),
            CopyFolder = new Uri(Path.Combine(Root, copyFolder) + Path.DirectorySeparatorChar),
            Extensions = ["png", "ico"],
        },
    };

    // Chooses a file for the picture of a button.
    private async Task ChooseAsync(string? file, Action? meanwhile = null)
    {
        files.Put(Logo, "logo");
        server.Properties = [PictureProperty()];
        await designer.OpenAsync();
        await designer.SelectAsync([Control("ok")]);
        await designer.ChoosePictureAsync(designer.Form, designer.PropertiesOf, designer.Properties.Single(), _ =>
        {
            meanwhile?.Invoke();
            return Task.FromResult(file);
        });
    }

    [TestMethod]
    public async Task A_file_from_outside_the_project_is_copied_there_and_one_Undo_takes_the_property_back()
    {
        await ChooseAsync(Logo);

        var action = server.Edited.Single().Action;
        Assert.AreEqual((DesignerActionKind.Set, "Picture", "assets/logo.png", "ok"), (action.Kind, action.Property, action.Value, action.Controls.Single().Name));
        Assert.AreEqual("logo", files.Text(LogoCopy));
        Assert.Contains("Picture=assets/logo.png", files.Text(Document));
        await designer.UndoAsync();
        Assert.AreEqual(Boats, files.Text(Document));
        Assert.IsFalse(designer.CanUndo);
    }

    [TestMethod]
    public async Task A_file_of_the_project_is_the_picture_where_it_is()
    {
        var own = Path.Combine(Root, "icons", "save.png");
        files.Put(own, "save");

        await ChooseAsync(own);

        Assert.AreEqual("icons/save.png", server.Edited.Single().Action.Value);
        Assert.IsFalse(files.Exists(Path.Combine(Root, "assets", "save.png")));
    }

    [TestMethod]
    [DataRow("refused")]
    [DataRow("failed")]
    [DataRow("not saved")]
    public async Task A_picture_that_isn_t_taken_leaves_no_copy_and_the_reason_is_said(string how)
    {
        await ChooseAsync(Logo, () =>
        {
            switch (how)
            {
                case "refused":
                    server.Refusal = "Not that one.";
                    break;
                case "failed":
                    server.Failures[RDCorePlatformProtocol.DesignerEdit] = new InvalidOperationException("gone");
                    break;
                default:
                    files.Refuses = Document;
                    break;
            }
        });

        Assert.IsFalse(files.Exists(LogoCopy));
        Assert.AreEqual(Boats, files.Text(Document));
        Assert.AreEqual(how switch
        {
            "refused" => "Not that one.",
            "failed" => Strings.DesignerNotConnected,
            _ => Strings.DesignerFailed(Strings.FileProblem),
        }, designer.Status);
    }

    [TestMethod]
    public async Task A_file_that_was_there_stays_when_the_picture_isn_t_taken()
    {
        files.Put(LogoCopy, "logo");

        await ChooseAsync(Logo, () => server.Refusal = "Not that one.");

        Assert.AreEqual("assets/logo.png", server.Edited.Single().Action.Value);
        Assert.AreEqual("logo", files.Text(LogoCopy));
    }

    // The form names a file that was gone, and has it again.
    [TestMethod]
    public async Task A_copy_under_the_name_the_form_has_already_stays_and_the_form_is_drawn_again()
    {
        var shown = 0;

        await ChooseAsync(Logo, () =>
        {
            server.ChangesNothing = true;
            shown = server.Shown.Count;
        });

        Assert.HasCount(shown + 1, server.Shown);

        Assert.AreEqual("logo", files.Text(LogoCopy));
        Assert.AreEqual(Boats, files.Text(Document));
    }

    [TestMethod]
    public async Task A_copy_stays_when_another_form_is_shown_once_its_path_is_written()
    {
        await ChooseAsync(Logo, () => files.Written = path =>
        {
            if (path == Document)
            {
                _ = designer.ShowAsync(designer.Forms[1]);
            }
        });

        Assert.AreEqual(OtherModule, designer.Form!.ModulePath);
        Assert.Contains("Picture=assets/logo.png", files.Text(Document));
        Assert.AreEqual("logo", files.Text(LogoCopy));
    }

    [TestMethod]
    public async Task A_file_that_can_t_be_read_is_said_and_nothing_changes()
    {
        await ChooseAsync(Path.Combine(Path.GetTempPath(), "Home", "gone.png"));

        Assert.AreEqual(Strings.DesignerPictureNotCopied(Strings.FileProblem), designer.Status);
        Assert.IsEmpty(server.Edited);
        Assert.AreEqual(Boats, files.Text(Document));
    }

    [TestMethod]
    public async Task The_folder_of_the_copy_is_asked_for_again_once_the_file_is_chosen()
    {
        await ChooseAsync(Logo, () => server.Properties = [PictureProperty(copyFolder: "moved")]);

        Assert.AreEqual("moved/logo.png", server.Edited.Single().Action.Value);
        Assert.IsFalse(files.Exists(LogoCopy));
    }

    [TestMethod]
    public async Task A_picture_that_is_no_longer_there_to_set_copies_nothing()
    {
        await ChooseAsync(Logo, () => server.Properties = []);

        Assert.AreEqual(Strings.DesignerFileChanged("Boats.xaml"), designer.Status);
        Assert.IsEmpty(server.Edited);
        Assert.IsFalse(files.Exists(LogoCopy));
    }

    [TestMethod]
    public async Task One_dialog_is_open_at_a_time_and_one_given_up_changes_nothing()
    {
        await ChooseAsync(null);
        var dialog = new TaskCompletionSource<string?>();
        var asked = 0;
        Task Browse() => designer.ChoosePictureAsync(designer.Form, designer.PropertiesOf, designer.Properties.Single(), _ =>
        {
            asked++;
            return dialog.Task;
        });

        var first = Browse();
        await Browse();
        Assert.AreEqual(1, asked);
        dialog.SetResult(null);
        await first;
        await Browse();

        Assert.AreEqual(2, asked);
        Assert.IsEmpty(server.Edited);
        Assert.AreEqual(string.Empty, designer.Status);
    }

    [TestMethod]
    public async Task A_dialog_that_can_t_open_is_said_and_the_next_one_opens()
    {
        await ChooseAsync(null, () => throw new IOException("no dialog"));
        Assert.AreEqual(Strings.DesignerFailed(Strings.FileProblem), designer.Status);

        await ChooseAsync(Logo);

        Assert.AreEqual("assets/logo.png", server.Edited.Single().Action.Value);
    }

    private static Button? Browse(PropertyList list) =>
        RowOf(list, "Picture").GetLogicalDescendants().OfType<Button>().SingleOrDefault(button => Equals(button.Content, "…"));

    private static bool Press(Control on, Key key)
    {
        var pressed = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, Source = on };
        on.RaiseEvent(pressed);
        return pressed.Handled;
    }

    [TestMethod]
    [DoNotParallelize]
    public void A_picture_s_row_has_its_path_a_button_that_browses_and_one_that_removes_it() => OnOneThread(async () =>
    {
        server.Properties = [PictureProperty()];
        var list = await ListedAsync(byCategory: false);
        Assert.AreEqual(("", true, false), (In<TextBox>(list, "Picture").Text, Browse(list)!.IsVisible, Reset(list, "Picture").IsVisible));
        Assert.AreEqual(Strings.DesignerPictureButton("Picture"), AutomationProperties.GetName(Browse(list)!));
        Assert.AreEqual(Strings.DesignerPictureRemove("Picture"), AutomationProperties.GetName(Reset(list, "Picture")));

        // A form of no project: its path can only be typed.
        await AnswerAsync(list, PictureProperty("assets/logo.png") with { PictureFiles = null });
        Assert.AreEqual(("assets/logo.png", false, true), (In<TextBox>(list, "Picture").Text, Browse(list)!.IsVisible, Reset(list, "Picture").IsVisible));

        // What the server says of a picture the form holds isn't text to edit.
        await AnswerAsync(list, PictureProperty(display: "(in the form)"));
        Assert.AreEqual(("", "(in the form)", true), (In<TextBox>(list, "Picture").Text, In<TextBox>(list, "Picture").PlaceholderText, Reset(list, "Picture").IsVisible));
    });

    // An older language server has a picture as text, or as a value that is only shown.
    [TestMethod]
    [DoNotParallelize]
    [DataRow(DesignerEditor.Text, 1)]
    [DataRow(DesignerEditor.None, 0)]
    public void A_server_without_the_editor_has_the_row_it_had(DesignerEditor editor, int fields) => OnOneThread(async () =>
    {
        server.Properties = [new DesignerProperty { Name = "Picture", Value = "", Display = "(Bitmap)", Editor = editor, IsReadOnly = editor is DesignerEditor.None }];
        var list = await ListedAsync(byCategory: false);

        Assert.IsNull(Browse(list));
        Assert.HasCount(fields, RowOf(list, "Picture").GetLogicalDescendants().OfType<TextBox>().ToList());
        Assert.IsFalse(RowOf(list, "Picture").GetLogicalDescendants().OfType<Button>().Any(button => Equals(button.Content, "✕")));
    });

    [TestMethod]
    [DoNotParallelize]
    [DataRow("the button")]
    [DataRow("Delete on the button that browses")]
    [DataRow("Delete in the field of a picture the form holds")]
    public void A_picture_is_removed_by_its_button_and_by_Delete(string how) => OnOneThread(async () =>
    {
        server.Properties = [how.Contains("holds") ? PictureProperty(display: "(in the form)") : PictureProperty("logo.png")];
        var list = await ListedAsync(byCategory: false);

        if (how is "the button")
        {
            Click(Reset(list, "Picture"));
        }
        else
        {
            Assert.IsTrue(Press(how.Contains("field") ? In<TextBox>(list, "Picture") : Browse(list)!, Key.Delete));
        }

        await DoneAsync();
        Assert.AreEqual(("Picture", ""), (server.Edited.Single().Action.Property, server.Edited.Single().Action.Value));
    });

    [TestMethod]
    [DoNotParallelize]
    [DataRow("logo.png", true)]
    [DataRow("", false)]
    public void Delete_in_a_path_or_without_a_picture_removes_nothing(string path, bool inField) => OnOneThread(async () =>
    {
        server.Properties = [PictureProperty(path)];
        var list = await ListedAsync(byCategory: false);

        Press(inField ? In<TextBox>(list, "Picture") : Browse(list)!, Key.Delete);

        await DoneAsync();
        Assert.IsEmpty(server.Edited);
    });
}
