using RDCore.HexIDE.Designer;

namespace RDCore.HexIDE.Tests;

/// <summary>
/// Where a picture chosen for a form goes in the project, over files in memory.
/// </summary>
[TestClass]
public sealed class PictureFilesTests
{
    private static readonly string Home = Path.Combine(Path.GetTempPath(), "Home");
    private static readonly string Project = Path.Combine(Path.GetTempPath(), "App") + Path.DirectorySeparatorChar;
    private static readonly string Assets = Path.Combine(Project, "assets") + Path.DirectorySeparatorChar;

    [TestMethod]
    [DataRow("App/", "App/assets/logo.png", false, "assets/logo.png")]
    [DataRow("App", "App/logo.png", false, "logo.png")]
    [DataRow("App", "app/Logo.PNG", true, "Logo.PNG")]
    [DataRow("App", "app/Logo.PNG", false, null)]
    [DataRow("App", "App2/logo.png", true, null)]
    [DataRow("App", "logo.png", true, null)]
    [DataRow("Cafe\u0301", "Caf\u00e9/logo.png", true, "logo.png")]
    public void A_file_is_in_the_project_by_the_names_of_its_path(string folder, string file, bool ignoresCase, string? path)
    {
        static string Rooted(string names) => Path.Combine(Path.GetTempPath(), names.Replace('/', Path.DirectorySeparatorChar));

        Assert.AreEqual(path, PictureFiles.PathIn(Rooted(folder), Rooted(file), ignoresCase));
    }

    [TestMethod]
    [DataRow("/home/logo.png", "logo.png", "logo-2.png")]
    [DataRow("/home/my.logo.png", "my.logo.png", "my.logo-2.png")]
    [DataRow("/home/logo", "logo", "logo-2")]
    [DataRow("/home/at 10:32.png", "at 10-32.png", "at 10-32-2.png")]
    [DataRow("/home/a*b?c\"d<e>f|g\u0001h.png", "a-b-c-d-e-f-g-h.png", "a-b-c-d-e-f-g-h-2.png")]
    [DataRow("/home/..\\..\\logo.png", "logo.png", "logo-2.png")]
    public void A_copy_has_the_file_s_own_name_made_one_that_any_system_takes_and_then_a_number(string file, string first, string second) =>
        Assert.AreEqual((first, second), (PictureFiles.CopyName(file, 1), PictureFiles.CopyName(file, 2)));

    // There: a name, its content, and whether it is a link.
    [TestMethod]
    [DataRow("logo.png", "", "", false, "logo.png", true)]
    // Another picture of that name, in any letter case or form of an accent.
    [DataRow("logo.png", "Logo.png", "other", false, "logo-2.png", true)]
    [DataRow("\u00e9t\u00e9.png", "e\u0301te\u0301.png", "other", false, "\u00e9t\u00e9-2.png", true)]
    // A link, also one that leads to the same picture.
    [DataRow("logo.png", "logo.png", "picture", true, "logo-2.png", true)]
    // The very same one is used again.
    [DataRow("logo.png", "Logo.png", "picture", false, "Logo.png", false)]
    public void A_copy_never_takes_the_place_of_a_file_and_the_same_file_is_not_copied_twice(string chosen, string name, string content, bool isLink,
        string placed, bool copied)
    {
        var files = new FormDesignerTests.MemoryFiles();
        var file = Path.Combine(Home, chosen);
        files.Put(file, "picture");
        if (name.Length > 0)
        {
            files.Put(Path.Combine(Assets, name), content);
        }

        if (isLink)
        {
            files.Links.Add(Path.Combine(Assets, name));
        }

        var picture = PictureFiles.Place(files, Project, Assets, file);

        Assert.AreEqual(new PlacedPicture($"assets/{placed}", copied ? Path.Combine(Assets, placed) : null), picture);
        Assert.AreEqual("picture", files.Text(Path.Combine(Assets, placed)));
        if (copied && name.Length > 0)
        {
            Assert.AreEqual(content, files.Text(Path.Combine(Assets, name)));
        }
    }

    [TestMethod]
    public void A_numbered_copy_that_is_the_same_is_used_again_and_the_project_s_own_folder_can_have_the_copies()
    {
        var files = new FormDesignerTests.MemoryFiles();
        var file = Path.Combine(Home, "logo.png");
        files.Put(file, "picture");
        files.Put(Path.Combine(Project, "logo.png"), "other");
        files.Put(Path.Combine(Project, "logo-2.png"), "picture");

        Assert.AreEqual(new PlacedPicture("logo-2.png", null), PictureFiles.Place(files, Project, Project, file));
    }

    [TestMethod]
    public void A_dialog_that_has_regard_to_letter_case_is_given_both()
    {
        CollectionAssert.AreEqual(new[] { "*.ico", "*.cur" }, PictureFiles.PatternsOf(["ico", "cur"], regardsCase: false).ToArray());
        CollectionAssert.AreEqual(new[] { "*.ico", "*.cur", "*.ICO", "*.CUR" }, PictureFiles.PatternsOf(["ico", "cur"], regardsCase: true).ToArray());
    }
}
