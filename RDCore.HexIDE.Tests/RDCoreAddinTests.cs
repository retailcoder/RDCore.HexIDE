using System.Globalization;
using HexIDE.Addins;
using NSubstitute;
using RDCore.HexIDE.Debugging;
using RDCore.HexIDE.Projects;
using RDCore.HexIDE.Resources;

namespace RDCore.HexIDE.Tests;

[TestClass]
public class RDCoreAddinTests
{
    [TestMethod]
    public void The_add_in_contributes_the_rdproj_project_type_and_takes_it_out_when_it_goes()
    {
        var host = Substitute.For<IHexIdeHost>();
        host.Project.GetProjects().Returns([]);
        var registration = Substitute.For<IDisposable>();
        AddinProjectType? type = null;
        host.RegisterProjectType(Arg.Do<AddinProjectType>(registered => type = registered)).Returns(registration);
        var addin = new RDCoreAddin();

        addin.Initialize(host);

        Assert.IsNotNull(type);
        Assert.AreEqual(RDCoreProjectType.Title, type.Title);
        CollectionAssert.AreEqual(new[] { ".rdproj" }, type.FileNames.ToArray());
        addin.Dispose();
        registration.Received(1).Dispose();
    }

    // The forms a project lists are VB6 designers (RDProject.KindOf): HexIDE's own VB6 format reads and writes them, with its controls. A type
    // that names none leaves each form out of the tree.
    [TestMethod]
    public void The_project_type_has_HexIDE_read_and_write_its_forms_in_its_VB6_format()
    {
        var host = Substitute.For<IHexIdeHost>();
        host.Project.GetProjects().Returns([]);
        AddinProjectType? type = null;
        host.RegisterProjectType(Arg.Do<AddinProjectType>(registered => type = registered)).Returns(Substitute.For<IDisposable>());
        var addin = new RDCoreAddin();

        addin.Initialize(host);
        addin.Dispose();

        Assert.IsNotNull(type);
        Assert.AreEqual("vb6", type.FormFormat);
        Assert.IsNull(type.Forms, "a type supplies its forms' reader or names a format, never both");
    }

    [TestMethod]
    public void The_add_in_contributes_RDCore_s_debugger_as_a_way_to_run_and_takes_it_out_when_it_goes()
    {
        var host = Substitute.For<IHexIdeHost>();
        host.Project.GetProjects().Returns([]);
        var registration = Substitute.For<IDisposable>();
        AddinDebugLaunch? launch = null;
        host.RegisterDebugLaunch(Arg.Do<AddinDebugLaunch>(registered => launch = registered)).Returns(registration);
        var addin = new RDCoreAddin();

        addin.Initialize(host);

        Assert.IsNotNull(launch);
        Assert.AreEqual(RDCoreDebugLaunch.Title, launch.Title);
        Assert.IsTrue(launch.Claims(new AddinProjectInfo("Ledger", Path.Combine(Path.GetTempPath(), "Ledger", ".rdproj"), [])));
        addin.Dispose();
        registration.Received(1).Dispose();
    }

    [TestMethod]
    public void Port_to_RDForms_is_in_the_Add_Ins_menu_starts_the_port_and_is_taken_out_when_the_add_in_goes()
    {
        var host = Substitute.For<IHexIdeHost>();
        host.Project.GetProjects().Returns([]);
        var registration = Substitute.For<IDisposable>();
        Action? invoke = null;
        host.Menus.Add("AddIns/RDCore", Arg.Is<AddinTitle>(title => title.Text == "Port to RDForms..."), Arg.Any<object?>(), Arg.Do<Action>(action => invoke = action),
            Arg.Any<Func<bool>?>())
            .Returns(registration);
        // As far as the command goes here: past it, it shows the user a window.
        host.Editor.GetActiveDocument().Returns(_ => throw new InvalidOperationException("no editor"));
        var addin = new RDCoreAddin();

        addin.Initialize(host);

        registration.DidNotReceive().Dispose();
        host.Editor.ClearReceivedCalls();
        invoke!();
        host.Editor.Received(1).GetActiveDocument();
        addin.Dispose();
        registration.Received(1).Dispose();
    }

    // The Add-Ins menu itself is every add-in's. HexIDE shows the items in the order they are added.
    [TestMethod]
    public void Every_menu_item_is_under_RDCore_in_the_order_of_the_work()
    {
        var host = Substitute.For<IHexIdeHost>();
        host.Project.GetProjects().Returns([]);
        using var addin = new RDCoreAddin();

        addin.Initialize(host);

        CollectionAssert.AreEqual(
            new[] { "AddIns/RDCore > RDForms Designer", "AddIns/RDCore > New Form...", "AddIns/RDCore > Test Explorer", "AddIns/RDCore > Port to RDForms..." },
            host.Menus.ReceivedCalls().Select(call => $"{call.GetArguments()[0]} > {((AddinTitle)call.GetArguments()[1]!).Text}").ToArray());
    }

    [TestMethod]
    public void New_Form_keeps_its_place_in_the_menu_and_can_t_be_chosen_without_an_RDCore_project()
    {
        var host = Substitute.For<IHexIdeHost>();
        host.Project.GetProjects().Returns([]);
        var item = Substitute.For<IDisposable>();
        var command = Substitute.For<IDisposable>();
        AddinTitle? title = null;
        List<Func<bool>?> offers = [];
        host.Menus.Add("AddIns/RDCore", Arg.Is<AddinTitle>(given => given.Text == "New Form..."), Arg.Any<object?>(), Arg.Any<Action>(), Arg.Do<Func<bool>?>(offers.Add))
            .Returns(call =>
            {
                title = call.ArgAt<AddinTitle>(1);
                return item;
            });
        host.RegisterCommand(RDCoreAddin.NewFormId, Arg.Any<AddinTitle>(), Arg.Any<Action>(), Arg.Any<string?>(), Arg.Do<Func<bool>?>(offers.Add)).Returns(command);
        var addin = new RDCoreAddin();

        addin.Initialize(host);

        Assert.AreEqual("Nouveau formulaire...", title?.Translations?["fr"]);
        CollectionAssert.AreEqual(new bool?[] { false, false }, offers.Select(offer => offer?.Invoke()).ToArray());
        item.DidNotReceive().Dispose();
        addin.Dispose();
        item.Received(1).Dispose();
        command.Received(1).Dispose();
    }

    // HexIDE picks the text of its own language from the title. An add-in isn't told that language, and the thread's culture isn't it.
    [TestMethod]
    public void The_Add_Ins_menu_item_is_given_to_HexIDE_in_English_and_French_whatever_the_thread_s_culture()
    {
        var host = Substitute.For<IHexIdeHost>();
        host.Project.GetProjects().Returns([]);
        AddinTitle? title = null;
        host.Menus.Add("AddIns/RDCore", Arg.Do<AddinTitle>(given => title = given.Text.StartsWith("Port") ? given : title), Arg.Any<object?>(), Arg.Any<Action>(), Arg.Any<Func<bool>?>())
            .Returns(Substitute.For<IDisposable>());
        var was = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = new CultureInfo("fr-CA");
        try
        {
            using var addin = new RDCoreAddin();

            addin.Initialize(host);
        }
        finally
        {
            CultureInfo.CurrentUICulture = was;
        }

        Assert.IsNotNull(title);
        Assert.AreEqual("Port to RDForms...", title.Text);
        Assert.AreEqual("Porter vers RDForms...", title.Translations?["fr"]);
    }

    [TestMethod]
    public void The_RDForms_designer_is_a_window_a_menu_item_and_a_command_named_in_both_languages_and_taken_out_when_the_add_in_goes()
    {
        var host = Substitute.For<IHexIdeHost>();
        host.Project.GetProjects().Returns([]);
        List<AddinTitle> titles = [];
        var window = Substitute.For<IToolWindowHandle>();
        var menu = Substitute.For<IDisposable>();
        var command = Substitute.For<IDisposable>();
        Action? invoke = null;
        host.ToolWindows.Register(RDCoreAddin.FormDesignerId, Arg.Do<AddinTitle>(titles.Add), Arg.Any<object?>(), Arg.Any<Func<object>>()).Returns(window);
        host.Menus.Add("AddIns/RDCore", Arg.Is<AddinTitle>(title => title.Text == "RDForms Designer"), Arg.Any<object?>(), Arg.Do<Action>(action => invoke = action),
            Arg.Any<Func<bool>?>()).Returns(menu);
        host.RegisterCommand(RDCoreAddin.FormDesignerId, Arg.Do<AddinTitle>(titles.Add), Arg.Any<Action>(), Arg.Any<string?>(), Arg.Any<Func<bool>?>())
            .Returns(command);
        var addin = new RDCoreAddin();

        addin.Initialize(host);
        invoke!();
        window.Received(1).Show();
        addin.Dispose();

        CollectionAssert.AreEqual(Enumerable.Repeat(("RDForms Designer", "Concepteur RDForms"), 2).ToArray(),
            titles.Select(title => (title.Text, title.Translations!["fr"])).ToArray());
        window.Received(1).Dispose();
        menu.Received(1).Dispose();
        command.Received(1).Dispose();
    }

    [TestMethod]
    public void The_Test_Explorer_is_a_window_a_menu_item_and_a_command_named_in_both_languages_and_taken_out_when_the_add_in_goes()
    {
        var host = Substitute.For<IHexIdeHost>();
        host.Project.GetProjects().Returns([]);
        List<AddinTitle> titles = [];
        var window = Substitute.For<IToolWindowHandle>();
        var menu = Substitute.For<IDisposable>();
        var command = Substitute.For<IDisposable>();
        host.ToolWindows.Register(RDCoreAddin.TestExplorerId, Arg.Do<AddinTitle>(titles.Add), Arg.Any<object?>(), Arg.Any<Func<object>>()).Returns(window);
        host.Menus.Add("AddIns/RDCore", Arg.Is<AddinTitle>(title => title.Text == "Test Explorer"), Arg.Any<object?>(), Arg.Any<Action>(), Arg.Any<Func<bool>?>())
            .Returns(menu);
        host.RegisterCommand(RDCoreAddin.TestExplorerId, Arg.Do<AddinTitle>(titles.Add), Arg.Any<Action>(), Arg.Any<string?>(), Arg.Any<Func<bool>?>())
            .Returns(command);
        var addin = new RDCoreAddin();

        addin.Initialize(host);
        addin.Dispose();

        CollectionAssert.AreEqual(Enumerable.Repeat(("Test Explorer", "Explorateur de tests"), 2).ToArray(),
            titles.Select(title => (title.Text, title.Translations!["fr"])).ToArray());
        window.Received(1).Dispose();
        menu.Received(1).Dispose();
        command.Received(1).Dispose();
    }

    [TestMethod]
    public void View_Designer_is_a_command_on_Shift_F7_named_in_both_languages_and_off_without_a_form_in_front()
    {
        var host = Substitute.For<IHexIdeHost>();
        host.Project.GetProjects().Returns([]);
        var command = Substitute.For<IDisposable>();
        AddinTitle? title = null;
        Func<bool>? offered = null;
        host.RegisterCommand(RDCoreAddin.ViewDesignerId, Arg.Do<AddinTitle>(given => title = given), Arg.Any<Action>(), "Shift+F7", Arg.Do<Func<bool>?>(ask => offered = ask))
            .Returns(command);
        var addin = new RDCoreAddin();

        addin.Initialize(host);

        Assert.AreEqual(("View Designer", "Afficher le concepteur"), (title?.Text, title?.Translations?["fr"]));
        Assert.IsFalse(offered!());
        addin.Dispose();
        command.Received(1).Dispose();
    }

    [TestMethod]
    [DataRow("en", "RDCore projects")]
    [DataRow("fr-CA", "Projets RDCore")]
    public void The_project_type_is_named_in_the_user_s_language(string culture, string title)
    {
        var was = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = new CultureInfo(culture);
        try
        {
            Assert.AreEqual(title, RDCoreProjectType.Title);
        }
        finally
        {
            CultureInfo.CurrentUICulture = was;
        }
    }
}
