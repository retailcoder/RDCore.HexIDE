using System.Globalization;
using RDCore.HexIDE.Platform;
using RDCore.HexIDE.Resources;
using RDCore.PlatformInstaller;
using RDCore.PlatformInstaller.Tests;
using RDCore.SDK.Client;
using RDCore.SDK.Platform;

namespace RDCore.HexIDE.Tests;

/// <summary>How the add-in finds an RDCore already on the machine, before it installs one, and never makes a second copy of it.</summary>
[TestClass]
public sealed class ExistingPlatformTests : IDisposable
{
    private static readonly string Rdc = OperatingSystem.IsWindows() ? "rdc.exe" : "rdc";

    private readonly string folder = TempFolders.New("rdcore-existing-");
    private readonly Prompts prompts = new() { Answer = true };
    private readonly FakeMachine machine = new();

    public TestContext TestContext { get; set; } = null!;

    public void Dispose()
    {
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (DirectoryNotFoundException)
        {
        }
    }

    private string SettingsPath => Path.Combine(folder, "settings.json");

    private string InstallerRoot => Path.Combine(folder, "installed");

    private PlatformSource Source(FakeGitHub? github = null, AddinSettings? settings = null) =>
        new(settings ?? new AddinSettings(), SettingsPath,
            new PlatformInstaller.PlatformInstaller(
                new PlatformInstallerOptions { Root = InstallerRoot, Channel = ReleaseChannel.Preview, RuntimeIdentifier = "win-x64" },
                new HttpClient(github ?? new FakeGitHub())),
            prompts, machine);

    // The folder of a platform's rdc in each of RDCore's layouts: in the root's RDCore.CLI folder, or at the root.
    private const string InCliFolder = "RDCore.CLI";
    private const string AtRoot = "";

    // rdc's path relative to the platform root, as rdcore.json names it.
    private static string RdcPath(string rdcFolder, string rdc) => rdcFolder.Length == 0 ? rdc : $"{rdcFolder}/{rdc}";

    // An RDCore as an unpacked release archive leaves one: its rdc in RDCore.CLI unless the test puts it at the root, and a
    // release.json naming the RDCore.SDK it was built with, and the RDCore.SDK.Protocols when the test says one, unless it has none.
    private string Unpacked(string where, string? sdk = null, bool releaseInfo = true, string? rid = null, string rdcFolder = InCliFolder,
        string? protocols = null)
    {
        var root = Path.Combine(folder, where);
        Directory.CreateDirectory(Path.Combine(root, "RDCore.LanguageServer"));
        Directory.CreateDirectory(Path.Combine(root, rdcFolder));
        var ridProperty = rid is null ? "" : $""", "rid": "{rid}" """;
        File.WriteAllText(Path.Combine(root, "rdcore.json"),
            $$"""{ "platformVersion": "0.1.0", "langService": "RDCore.LanguageServer/RDCore.LanguageServer.exe", "hostService": "{{RdcPath(rdcFolder, Rdc)}}"{{ridProperty}} }""");
        File.WriteAllText(Path.Combine(root, "RDCore.LanguageServer", "RDCore.LanguageServer.exe"), "");
        File.WriteAllText(Path.Combine(root, rdcFolder, Rdc), "");
        if (releaseInfo)
        {
            File.WriteAllText(Path.Combine(root, "release.json"), FakeGitHub.ReleaseInfo(sdk ?? FakeGitHub.Sdk, protocols));
        }
        return root;
    }

    private static string IncompatibleSdk
    {
        get
        {
            var protocols = AddinSettings.ProtocolsVersion.Core;
            return protocols.Major == 0 ? $"0.{protocols.Minor + 1}.0" : $"{protocols.Major + 1}.0.0";
        }
    }

    // A platform older than the add-in, as an sdk-only release.json names one.
    private static string OlderSdk
    {
        get
        {
            var protocols = AddinSettings.ProtocolsVersion.Core;
            return protocols.Major == 0 ? $"0.{protocols.Minor - 1}.0" : $"{protocols.Major - 1}.0.0";
        }
    }

    private static string ProtocolsRange
    {
        get
        {
            var protocols = AddinSettings.ProtocolsVersion.Core;
            return protocols.Major > 0 ? $"{protocols.Major}.x" : $"{protocols.Major}.{protocols.Minor}.x";
        }
    }

    private string? SavedPlatformRoot => AddinSettings.Load(SettingsPath).PlatformRoot;

    [TestMethod]
    public async Task The_platform_in_use_in_the_installer_s_root_is_used_and_an_RDCore_on_the_PATH_is_never_offered()
    {
        var installed = await Source(new FakeGitHub().Release("v0.1.0")).GetAsync(TestContext.CancellationToken);
        Assert.IsNotNull(installed?.Installed);
        machine.Path.Add(Path.Combine(Unpacked("archive"), "RDCore.CLI"));

        var choice = await Source().GetAsync(TestContext.CancellationToken);

        Assert.AreEqual(installed.Root, choice?.Root);
        Assert.AreEqual(0, prompts.FoundAsked.Count);
        Assert.AreEqual(1, prompts.Asked.Count, "asked for the first installation only");
    }

    [TestMethod]
    [DataRow(InCliFolder, DisplayName = "rdc in RDCore.CLI")]
    [DataRow(AtRoot, DisplayName = "rdc at the platform root")]
    public async Task A_compatible_RDCore_on_the_PATH_is_used_once_the_user_chooses_it_with_no_download_and_kept_for_the_next_start(string rdcFolder)
    {
        var unpacked = Unpacked("archive", rdcFolder: rdcFolder);
        machine.Path.Add(Path.Combine(folder, "elsewhere"));
        machine.Path.Add(Path.Combine(unpacked, rdcFolder));
        prompts.FoundAnswers.Enqueue(PlatformAnswer.UseFound);
        var github = new FakeGitHub().Release("v0.1.0");

        var choice = await Source(github).GetAsync(TestContext.CancellationToken);

        Assert.AreEqual(unpacked, choice?.Root);
        Assert.IsNull(choice?.Installed, "the add-in doesn't update it");
        Assert.AreEqual(unpacked, prompts.FoundAsked.Single().Root);
        Assert.AreEqual("0.1.0", prompts.FoundAsked.Single().Version);
        Assert.AreEqual(0, github.Requests.Count, "nothing is downloaded, nor looked for");
        Assert.IsFalse(Directory.Exists(Path.Combine(InstallerRoot, "versions")), "no second copy");
        Assert.AreEqual(unpacked, SavedPlatformRoot);

        machine.Path.Clear();
        var next = await Source(github, AddinSettings.Load(SettingsPath)).GetAsync(TestContext.CancellationToken);
        Assert.AreEqual(unpacked, next?.Root);
        Assert.AreEqual(1, prompts.FoundAsked.Count, "not asked again");
        Assert.AreEqual(0, prompts.Told.Count);
    }

    [TestMethod]
    [DataRow("incompatible")]
    [DataRow("no sdk")]
    [DataRow("no release.json")]
    [DataRow("another system")]
    public async Task An_RDCore_on_the_PATH_that_doesn_t_suit_the_add_in_is_not_offered_and_the_download_is(string unsuited)
    {
        var unpacked = unsuited switch
        {
            "incompatible" => Unpacked("archive", sdk: IncompatibleSdk),
            "no sdk" => Unpacked("archive", sdk: FakeGitHub.NoSdk),
            "no release.json" => Unpacked("archive", releaseInfo: false),
            _ => Unpacked("archive", rid: "plan9-x64"),
        };
        machine.Path.Add(Path.Combine(unpacked, "RDCore.CLI"));

        var choice = await Source(new FakeGitHub().Release("v0.1.0")).GetAsync(TestContext.CancellationToken);

        Assert.AreEqual(0, prompts.FoundAsked.Count);
        Assert.AreEqual(1, prompts.Asked.Count);
        Assert.IsTrue(prompts.AskedWithLocate.Single(), "the download question offers Locate too");
        Assert.IsNotNull(choice?.Installed);
    }

    [TestMethod]
    public async Task An_RDCore_on_the_PATH_inside_the_installer_s_root_is_not_offered_as_one_found_elsewhere()
    {
        var inside = Unpacked(Path.Combine("installed", "versions", "0.0.9"));
        machine.Path.Add(Path.Combine(inside, "RDCore.CLI"));

        var choice = await Source(new FakeGitHub().Release("v0.1.0")).GetAsync(TestContext.CancellationToken);

        Assert.AreEqual(0, prompts.FoundAsked.Count);
        Assert.AreEqual("0.1.0", choice?.Installed?.Version.Text);
    }

    [TestMethod]
    [OSCondition(ConditionMode.Exclude, OperatingSystems.Windows)]
    public async Task An_rdc_on_the_PATH_is_followed_through_its_link_to_its_platform()
    {
        var unpacked = Unpacked("archive");
        var bin = Directory.CreateDirectory(Path.Combine(folder, "bin")).FullName;
        File.CreateSymbolicLink(Path.Combine(bin, Rdc), Path.Combine(unpacked, "RDCore.CLI", Rdc));
        machine.Path.Add(bin);
        prompts.FoundAnswers.Enqueue(PlatformAnswer.UseFound);

        var choice = await Source().GetAsync(TestContext.CancellationToken);

        Assert.AreEqual(unpacked, choice?.Root);
    }

    [TestMethod]
    public async Task Installing_instead_of_using_the_RDCore_found_asks_the_download_question_and_installs()
    {
        machine.Path.Add(Path.Combine(Unpacked("archive"), "RDCore.CLI"));
        prompts.FoundAnswers.Enqueue(PlatformAnswer.Install);

        var choice = await Source(new FakeGitHub().Release("v0.1.0")).GetAsync(TestContext.CancellationToken);

        Assert.AreEqual("0.1.0", choice?.Installed?.Version.Text);
        Assert.AreEqual(1, prompts.Asked.Count, "the download question says what is downloaded");
        Assert.IsNull(SavedPlatformRoot);
    }

    [TestMethod]
    public async Task With_nothing_found_a_located_RDCore_is_used_once_it_suits_the_add_in_and_each_folder_refused_says_why()
    {
        var notAPlatform = Directory.CreateDirectory(Path.Combine(folder, "documents")).FullName;
        var incompatible = Unpacked("old", sdk: IncompatibleSdk);
        var good = Unpacked("good");
        prompts.DownloadAnswers.Enqueue(PlatformAnswer.Locate);
        prompts.Folders.Enqueue(notAPlatform);
        prompts.Folders.Enqueue(incompatible);
        prompts.Folders.Enqueue(good);
        var github = new FakeGitHub().Release("v0.1.0");

        var choice = await Source(github).GetAsync(TestContext.CancellationToken);

        Assert.AreEqual(good, choice?.Root);
        Assert.IsNull(choice?.Installed);
        CollectionAssert.AreEqual(
            new[]
            {
                Strings.PlatformRootUnusable(notAPlatform, Strings.NotAPlatformFolder),
                Strings.PlatformRootUnusable(incompatible, Strings.ProtocolsIncompatible(ProtocolsRange)),
            },
            prompts.Told);
        Assert.AreEqual(good, SavedPlatformRoot);
        Assert.IsFalse(github.Requests.Any(request => request.AbsolutePath.EndsWith(".zip")), "nothing downloaded");
    }

    [TestMethod]
    public async Task A_platform_on_a_newer_SDK_built_with_a_compatible_Protocols_is_used()
    {
        var unpacked = Unpacked("archive", sdk: IncompatibleSdk, protocols: FakeGitHub.Sdk);
        machine.Path.Add(Path.Combine(unpacked, "RDCore.CLI"));
        prompts.FoundAnswers.Enqueue(PlatformAnswer.UseFound);

        var choice = await Source(new FakeGitHub().Release("v0.1.0")).GetAsync(TestContext.CancellationToken);

        Assert.AreEqual(unpacked, choice?.Root);
        Assert.AreEqual(unpacked, prompts.FoundAsked.Single().Root);
    }

    [TestMethod]
    [DataRow("older", DisplayName = "an sdk-only release.json of an older platform")]
    [DataRow("another minor", DisplayName = "a protocols entry of another minor, whatever its sdk")]
    public async Task A_located_platform_built_for_another_Protocols_is_refused_with_the_range_the_add_in_works_with(string built)
    {
        var refused = built == "older"
            ? Unpacked("old", sdk: OlderSdk)
            : Unpacked("old", sdk: FakeGitHub.Sdk, protocols: IncompatibleSdk);
        await LocateAsync(refused);

        Assert.AreEqual(Strings.PlatformRootUnusable(refused, Strings.ProtocolsIncompatible(ProtocolsRange)), prompts.Told.Single());
    }

    [TestMethod]
    [DataRow("malformed", DisplayName = "a protocols entry that is not a version, whatever its sdk")]
    [DataRow("no sdk", DisplayName = "a release.json with neither entry")]
    public async Task A_located_platform_that_doesn_t_say_its_Protocols_in_a_form_the_add_in_reads_is_refused_as_unknown(string says)
    {
        var refused = says == "malformed"
            ? Unpacked("old", sdk: FakeGitHub.Sdk, protocols: "not a version")
            : Unpacked("old", sdk: FakeGitHub.NoSdk);
        await LocateAsync(refused);

        Assert.AreEqual(Strings.PlatformRootUnusable(refused, Strings.ProtocolsUnknown), prompts.Told.Single());
    }

    [TestMethod]
    [DataRow("en-CA")]
    [DataRow("fr-CA")]
    public void The_Protocols_refusals_name_the_package_and_the_range_in_each_language(string culture)
    {
        var before = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = new CultureInfo(culture);
        try
        {
            StringAssert.Contains(Strings.ProtocolsIncompatible("0.3.x"), "RDCore.SDK.Protocols 0.3.x");
            StringAssert.Contains(Strings.ProtocolsUnknown, "RDCore.SDK.Protocols");
            Assert.AreEqual(culture == "fr-CA", Strings.ProtocolsUnknown.StartsWith("elle ", StringComparison.Ordinal));
        }
        finally
        {
            CultureInfo.CurrentUICulture = before;
        }
    }

    // The user locates the folder and it is refused, so the add-in tells why and asks no more.
    private async Task LocateAsync(string refused)
    {
        prompts.DownloadAnswers.Enqueue(PlatformAnswer.Locate);
        prompts.Folders.Enqueue(refused);
        await Source(new FakeGitHub().Release("v0.1.0")).GetAsync(TestContext.CancellationToken);
    }

    [TestMethod]
    public async Task A_located_folder_refused_with_none_picked_after_it_is_not_now()
    {
        var incompatible = Unpacked("old", sdk: IncompatibleSdk);
        prompts.DownloadAnswers.Enqueue(PlatformAnswer.Locate);
        prompts.Folders.Enqueue(incompatible);
        var source = Source(new FakeGitHub().Release("v0.1.0"));

        Assert.IsNull(await source.GetAsync(TestContext.CancellationToken));
        Assert.IsNull(await source.GetAsync(TestContext.CancellationToken), "not now holds for a project that opens");

        Assert.AreEqual(2, prompts.Picked);
        Assert.AreEqual(1, prompts.Asked.Count);
        Assert.AreEqual(1, prompts.Told.Count);
        Assert.IsNull(SavedPlatformRoot);
    }

    [TestMethod]
    public async Task A_run_locates_an_RDCore_from_the_RDCore_found_question()
    {
        machine.Path.Add(Path.Combine(Unpacked("archive"), "RDCore.CLI"));
        var good = Unpacked("good");
        prompts.FoundAnswers.Enqueue(PlatformAnswer.Locate);
        prompts.Folders.Enqueue(good);

        var choice = await Source().GetToRunAsync(TestContext.CancellationToken);

        Assert.AreEqual(good, choice.Root);
    }

    [TestMethod]
    public async Task A_chosen_RDCore_that_doesn_t_suit_this_add_in_says_so_once_and_the_installed_one_replaces_it()
    {
        var chosen = Unpacked("archive", sdk: IncompatibleSdk);
        AddinSettings.SavePlatformRoot(SettingsPath, chosen);
        var source = Source(new FakeGitHub().Release("v0.1.0"), AddinSettings.Load(SettingsPath));

        var choice = await source.GetAsync(TestContext.CancellationToken);

        Assert.AreEqual(Strings.ChosenPlatformUnsuitable("0.1.0", chosen, Strings.ProtocolsIncompatible(ProtocolsRange)),
            prompts.Told.Single());
        Assert.AreEqual("0.1.0", choice?.Installed?.Version.Text);
        Assert.IsNull(SavedPlatformRoot);
        Assert.AreEqual(choice?.Root, (await source.GetAsync(TestContext.CancellationToken))?.Root);
        Assert.AreEqual(1, prompts.Told.Count, "said once");
    }

    // An RDCore an older add-in, or rdc install, left in use in the installer's root, built with Protocols this add-in can't use.
    private async Task<string> InstallOlderAsync()
    {
        var entries = FakeGitHub.Platform("0.1.0");
        entries["release.json"] = FakeGitHub.ReleaseInfo(OlderSdk);
        var installer = new PlatformInstaller.PlatformInstaller(
            new PlatformInstallerOptions { Root = InstallerRoot, Channel = ReleaseChannel.Preview, RuntimeIdentifier = "win-x64" },
            new HttpClient(new FakeGitHub().Release("v0.1.0", entries: entries)));
        var release = await installer.Feed.FindLatestAsync(TestContext.CancellationToken);
        Assert.IsNotNull(release);
        return (await installer.InstallAsync(release, null, TestContext.CancellationToken)).Root;
    }

    private static string OlderInstalled => Strings.InstalledPlatformUnsuitable("0.1.0", Strings.ProtocolsIncompatible(ProtocolsRange));

    [TestMethod]
    public async Task An_installed_RDCore_that_doesn_t_suit_this_add_in_is_told_and_left_there_and_the_release_the_user_agrees_to_is_used()
    {
        var older = await InstallOlderAsync();
        var source = Source(new FakeGitHub().Release("v0.2.0"));

        var choice = await source.GetAsync(TestContext.CancellationToken);

        Assert.AreEqual(OlderInstalled, prompts.Told.Single());
        Assert.AreEqual("0.2.0", prompts.Asked.Single().Version.Text);
        Assert.IsTrue(prompts.AskedWithLocate.Single(), "asked as when nothing is installed");
        Assert.AreEqual("0.2.0", choice?.Installed?.Version.Text);
        Assert.IsTrue(File.Exists(Path.Combine(older, "rdcore.json")));
        Assert.AreEqual(choice?.Root, (await source.GetAsync(TestContext.CancellationToken))?.Root);
        Assert.AreEqual(1, prompts.Asked.Count, "the one installed is used from then on");
    }

    [TestMethod]
    public async Task Not_now_to_replacing_an_installed_RDCore_starts_nothing_and_holds_until_a_run()
    {
        await InstallOlderAsync();
        prompts.Answer = false;
        var source = Source(new FakeGitHub().Release("v0.2.0"));

        Assert.IsNull(await source.GetAsync(TestContext.CancellationToken));
        Assert.IsNull(await source.GetAsync(TestContext.CancellationToken));
        Assert.AreEqual(1, prompts.Asked.Count, "a second project doesn't ask again");

        var refused = await Assert.ThrowsExactlyAsync<PlatformUnavailableException>(() => source.GetToRunAsync(TestContext.CancellationToken));
        Assert.AreEqual(Strings.DownloadDeclined, refused.Message);
        Assert.AreEqual(2, prompts.Asked.Count, "a run asks again");
        Assert.AreEqual(OlderInstalled, prompts.Told.Single(), "said once");
    }

    [TestMethod]
    public async Task With_no_release_to_replace_an_installed_RDCore_both_reasons_are_told_and_nothing_starts()
    {
        await InstallOlderAsync();

        Assert.IsNull(await Source(new FakeGitHub()).GetAsync(TestContext.CancellationToken));

        CollectionAssert.AreEqual(new[] { OlderInstalled, Strings.NoRelease }, prompts.Told);
        Assert.AreEqual(0, prompts.Asked.Count);
    }

    [TestMethod]
    public async Task A_development_build_in_the_settings_runs_as_it_is_without_a_release_json()
    {
        var build = Unpacked("rdcore-dev", releaseInfo: false);

        var choice = await Source(settings: new AddinSettings { PlatformRoot = build }).GetAsync(TestContext.CancellationToken);

        Assert.AreEqual(build, choice?.Root);
        Assert.AreEqual(0, prompts.Told.Count + prompts.Asked.Count + prompts.FoundAsked.Count);
    }

    // A platform with its rdc in rdcFolder, whose rdcore.json names it, as RDCore's does, unless named is false.
    private static FakeGitHub WithRdc(string tag, string rdcFolder = InCliFolder, bool named = true)
    {
        var version = tag.TrimStart('v');
        var entries = FakeGitHub.Platform(version);
        var hostService = named ? $$""", "hostService": "{{RdcPath(rdcFolder, Rdc)}}" """ : "";
        entries["rdcore.json"] =
            $$"""{ "platformVersion": "{{version}}", "langService": "RDCore.LanguageServer/RDCore.LanguageServer.exe"{{hostService}} }""";
        entries[RdcPath(rdcFolder, Rdc)] = "";
        return new FakeGitHub().Release(tag, entries: entries);
    }

    [TestMethod]
    [DataRow(InCliFolder, true, DisplayName = "rdc in RDCore.CLI, named by rdcore.json")]
    [DataRow(AtRoot, true, DisplayName = "rdc at the platform root, named by rdcore.json")]
    [DataRow(InCliFolder, false, DisplayName = "rdc in RDCore.CLI, named by none")]
    [DataRow(AtRoot, false, DisplayName = "rdc at the platform root, named by none")]
    public async Task Once_a_deployed_version_is_the_one_in_use_its_rdc_puts_itself_on_the_PATH_told_its_platform_root(string rdcFolder,
        bool named)
    {
        var choice = await Source(WithRdc("v0.1.0", rdcFolder, named)).GetAsync(TestContext.CancellationToken);

        var (executable, arguments, environment) = machine.Runs.Single();
        Assert.AreEqual(Path.Combine(choice!.Root, rdcFolder, Rdc), executable);
        CollectionAssert.AreEqual(new[] { "install", "--path-only" }, arguments);
        Assert.AreEqual(choice.Root, environment[RDCoreLanguageServerLaunch.PlatformRootEnvironmentVariable]);
    }

    [TestMethod]
    public async Task The_rdc_of_the_platform_a_run_would_use_is_given_with_its_root_and_version()
    {
        var root = Unpacked("build", rdcFolder: InCliFolder);

        var rdc = await Source(settings: new AddinSettings { PlatformRoot = root }).GetRdcAsync(TestContext.CancellationToken);

        Assert.AreEqual(new PlatformRdc(Path.Combine(root, InCliFolder, Rdc), root, PlatformVersion.Parse("0.1.0")), rdc);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task An_rdc_that_can_t_put_itself_on_the_PATH_leaves_the_platform_as_it_is_and_says_nothing(bool throws)
    {
        machine.ExitCode = 2;
        machine.Failure = throws ? new System.ComponentModel.Win32Exception(2, "The system cannot find the file specified.") : null;

        var choice = await Source(WithRdc("v0.1.0")).GetAsync(TestContext.CancellationToken);

        Assert.AreEqual("0.1.0", choice?.Installed?.Version.Text);
        Assert.AreEqual(1, machine.Runs.Count);
        Assert.AreEqual(0, prompts.Told.Count);
    }

    [TestMethod]
    public void A_saved_platform_root_keeps_every_other_setting()
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(SettingsPath, """{ "PlatformRoot": "C:/old", "channel": "Stable", "developmentFeed": "C:/feed", "future": 1 }""");

        AddinSettings.SavePlatformRoot(SettingsPath, "C:/new");
        var saved = AddinSettings.Load(SettingsPath);

        Assert.AreEqual("C:/new", saved.PlatformRoot);
        Assert.AreEqual(ReleaseChannel.Stable, saved.Channel);
        Assert.AreEqual("C:/feed", saved.DevelopmentFeed);
        StringAssert.Contains(File.ReadAllText(SettingsPath), "\"future\": 1");

        AddinSettings.SavePlatformRoot(SettingsPath, null);
        Assert.IsNull(AddinSettings.Load(SettingsPath).PlatformRoot);
        Assert.AreEqual("C:/feed", AddinSettings.Load(SettingsPath).DevelopmentFeed);
    }
}
