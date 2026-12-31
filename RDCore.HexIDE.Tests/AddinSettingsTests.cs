using System.Reflection;
using RDCore.HexIDE.Designer;
using RDCore.PlatformInstaller;
using RDCore.PlatformInstaller.Tests;
using RDCore.SDK.Client;
using RDCore.SDK.Platform;

namespace RDCore.HexIDE.Tests;

[TestClass]
public sealed class AddinSettingsTests : IDisposable
{
    private readonly string path = TempFolders.New("rdcore-settings-") + ".json";

    public void Dispose() => File.Delete(path);

    [TestMethod]
    public void A_prerelease_add_in_installs_from_the_preview_channel_unless_told_otherwise()
    {
        Assert.IsTrue(AddinSettings.AddinIsPrerelease, "this build is 0.1.0-alpha");
        Assert.AreEqual(ReleaseChannel.Preview, new AddinSettings().EffectiveChannel);
        Assert.AreEqual(ReleaseChannel.Stable, new AddinSettings { Channel = ReleaseChannel.Stable }.EffectiveChannel);
    }

    [TestMethod]
    public void The_Protocols_version_is_the_one_the_add_in_runs_with_and_was_built_with()
    {
        var loaded = typeof(RDCorePlatformClient).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;

        Assert.AreEqual(PlatformVersion.Parse(loaded), AddinSettings.ProtocolsVersion);
        var built = typeof(AddinSettingsTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(a => a.Key == "RDCoreSdkProtocolsVersion").Value!;
        Assert.AreEqual(PlatformVersion.Parse(built), AddinSettings.ProtocolsVersion, "the package stamps the version it is packed as");
    }

    [TestMethod]
    public void Settings_are_read_by_name_and_settings_that_can_t_be_read_are_the_defaults()
    {
        File.WriteAllText(path, """{ "platformRoot": "C:/Dev/RDCore/artifacts/rdcore-dev", "channel": "Stable", "developmentFeed": "C:/feed" }""");
        var settings = AddinSettings.Load(path);
        Assert.AreEqual("C:/Dev/RDCore/artifacts/rdcore-dev", settings.PlatformRoot);
        Assert.AreEqual("C:/feed", settings.DevelopmentFeed);
        Assert.AreEqual(ReleaseChannel.Stable, settings.Channel);

        File.WriteAllText(path, "{ not json");
        Assert.AreEqual(new AddinSettings(), AddinSettings.Load(path));
        Assert.AreEqual(new AddinSettings(), AddinSettings.Load(path + ".missing"));
    }

    // Real files, so out of the pull request's run.
    [TestMethod]
    [TestCategory("Slow")]
    public void The_folded_groups_are_kept_in_the_settings_file_beside_what_it_holds()
    {
        File.WriteAllText(path, """{ "developmentFeed": "C:/feed" }""");

        AddinSettings.SaveFoldedGroups(path, ["property/Font", "toolbox/Data"]);

        var settings = AddinSettings.Load(path);
        Assert.AreEqual("C:/feed", settings.DevelopmentFeed);
        CollectionAssert.AreEqual(new[] { "property/Font", "toolbox/Data" }, settings.FoldedGroups?.ToArray());
    }

    [TestMethod]
    [TestCategory("Slow")]
    public void The_designer_s_panels_are_saved_beside_the_other_settings_and_read_back()
    {
        File.WriteAllText(path, """{ "developmentFeed": "C:/feed" }""");
        var panels = new PanelSettings { Toolbox = 60, Properties = 300.5, Tab = "Events", Form = "C:/boats/Boats.rdform" };

        AddinSettings.SaveDesignerPanels(path, panels);

        var settings = AddinSettings.Load(path);
        Assert.AreEqual("C:/feed", settings.DevelopmentFeed);
        Assert.AreEqual(panels, settings.DesignerPanels);
    }
}
