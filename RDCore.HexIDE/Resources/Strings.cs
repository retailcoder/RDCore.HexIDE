using System.Globalization;
using System.Resources;
using HexIDE.Addins;

namespace RDCore.HexIDE.Resources;

/// <summary>What the add-in says to its user, in English and in French (<c>Strings.resx</c>, <c>Strings.fr.resx</c>).</summary>
internal static class Strings
{
    private static readonly ResourceManager Resources = new("RDCore.HexIDE.Resources.Strings", typeof(Strings).Assembly);

    /// <summary>
    /// The language of the texts; null for the thread's.
    /// </summary>
    public static CultureInfo? Culture { get; set; }

    private static string Get(string name) => Resources.GetString(name, Culture ?? CultureInfo.CurrentUICulture) ?? name;

    private static string Format(string name, params object[] values) =>
        string.Format(Culture ?? CultureInfo.CurrentUICulture, Get(name), values);

    private static AddinTitle Title(string name) => new(Resources.GetString(name, CultureInfo.InvariantCulture) ?? name,
        new Dictionary<string, string> { ["fr"] = Resources.GetString(name, CultureInfo.GetCultureInfo("fr")) ?? name });

    public static string DownloadTitle => Get(nameof(DownloadTitle));

    /// <summary>{0}: the version; {1}: its size; {2}: where it comes from; {3}: where it goes.</summary>
    public static string DownloadQuestion(string version, string size, string source, string target) =>
        Format(nameof(DownloadQuestion), version, size, source, target);

    public static string DownloadYes => Get(nameof(DownloadYes));

    public static string DownloadNo => Get(nameof(DownloadNo));

    /// <summary>{0}: the version.</summary>
    public static string Downloading(string version) => Format(nameof(Downloading), version);

    public static string Verifying => Get(nameof(Verifying));

    public static string Extracting => Get(nameof(Extracting));

    public static string Deploying => Get(nameof(Deploying));

    public static string NoRelease => Get(nameof(NoRelease));

    /// <summary>{0}: why.</summary>
    public static string ReleasesUnreachable(string reason) => Format(nameof(ReleasesUnreachable), reason);

    /// <summary>{0}: why.</summary>
    public static string InstallFailed(string reason) => Format(nameof(InstallFailed), reason);

    /// <summary>{0}: the folder; {1}: why.</summary>
    public static string PlatformRootUnusable(string root, string reason) => Format(nameof(PlatformRootUnusable), root, reason);

    public static string Ok => Get(nameof(Ok));

    public static string TimedOut => Get(nameof(TimedOut));

    public static string ChecksumMismatch => Get(nameof(ChecksumMismatch));

    public static string NotAPlatform => Get(nameof(NotAPlatform));

    public static string TooLarge => Get(nameof(TooLarge));

    public static string ReleasesUnreadable => Get(nameof(ReleasesUnreadable));

    public static string NoManifest => Get(nameof(NoManifest));

    /// <summary>{0}: the version.</summary>
    public static string VersionGone(string version) => Format(nameof(VersionGone), version);

    /// <summary>{0}: the version.</summary>
    public static string PlatformGone(string version) => Format(nameof(PlatformGone), version);

    /// <summary>{0}: why.</summary>
    public static string ServerNotRegistered(string reason) => Format(nameof(ServerNotRegistered), reason);

    /// <summary>{0}: why.</summary>
    public static string ServerNotSetUp(string reason) => Format(nameof(ServerNotSetUp), reason);

    /// <summary>{0}: the command.</summary>
    public static string CommandArgumentsUnreadable(string command) => Format(nameof(CommandArgumentsUnreadable), command);

    public static string RenameNotStarted => Get(nameof(RenameNotStarted));

    public static string LocationNotShown => Get(nameof(LocationNotShown));

    public static string ServerNotConnected => Get(nameof(ServerNotConnected));

    public static string ProjectTypeTitle => Get(nameof(ProjectTypeTitle));

    /// <summary>{0}: the project file.</summary>
    public static string ProjectFileGone(string path) => Format(nameof(ProjectFileGone), path);

    /// <summary>{0}: the project file.</summary>
    public static string ProjectNotFollowed(string path) => Format(nameof(ProjectNotFollowed), path);

    /// <summary>{0}: the project file.</summary>
    public static string ProjectFileUnreadable(string path) => Format(nameof(ProjectFileUnreadable), path);

    /// <summary>{0}: the status code.</summary>
    public static string HttpStatus(int status) => Format(nameof(HttpStatus), status);

    public static string SecureConnectionFailed => Get(nameof(SecureConnectionFailed));

    public static string NoConnection => Get(nameof(NoConnection));

    public static string AccessDenied => Get(nameof(AccessDenied));

    public static string DiskFull => Get(nameof(DiskFull));

    public static string FileProblem => Get(nameof(FileProblem));

    /// <summary>{0}: the exception's type name, for a report.</summary>
    public static string UnexpectedFailure(string type) => Format(nameof(UnexpectedFailure), type);

    /// <summary>{0}: the assembly's name.</summary>
    public static string AddinIncomplete(string assembly) => Format(nameof(AddinIncomplete), assembly);

    public static string FolderMissing => Get(nameof(FolderMissing));

    public static string ManifestUnusable => Get(nameof(ManifestUnusable));

    public static string LanguageServerMissing => Get(nameof(LanguageServerMissing));

    /// <summary>{0}: a size in megabytes.</summary>
    public static string Megabytes(double megabytes) => Format(nameof(Megabytes), megabytes);

    public static string DownloadDeclined => Get(nameof(DownloadDeclined));

    /// <summary>{0}: the version; {1}: its folder; {2}: where an installation goes.</summary>
    public static string FoundQuestion(string version, string folder, string target) => Format(nameof(FoundQuestion), version, folder, target);

    public static string LocateInstead => Get(nameof(LocateInstead));

    public static string UseFound => Get(nameof(UseFound));

    public static string InstallInstead => Get(nameof(InstallInstead));

    public static string Locate => Get(nameof(Locate));

    public static string LocateTitle => Get(nameof(LocateTitle));

    public static string NotAPlatformFolder => Get(nameof(NotAPlatformFolder));

    public static string ProtocolsUnknown => Get(nameof(ProtocolsUnknown));

    /// <summary>
    /// The platform was built for another RDCore.SDK.Protocols than the add-in works with.
    /// </summary>
    /// <param name="range">The RDCore.SDK.Protocols versions the add-in works with, as <c>0.1.x</c>.</param>
    public static string ProtocolsIncompatible(string range) => Format(nameof(ProtocolsIncompatible), range);

    /// <summary>{0}: the runtime identifier it was built for; {1}: the machine's.</summary>
    public static string OtherSystem(string built, string machine) => Format(nameof(OtherSystem), built, machine);

    /// <summary>{0}: the version; {1}: its folder; {2}: why, after a colon.</summary>
    public static string ChosenPlatformUnsuitable(string version, string folder, string reason) =>
        Format(nameof(ChosenPlatformUnsuitable), version, folder, reason);

    /// <summary>{0}: the version; {1}: why, after a colon.</summary>
    public static string InstalledPlatformUnsuitable(string version, string reason) =>
        Format(nameof(InstalledPlatformUnsuitable), version, reason);

    /// <summary>
    /// The menu item's title, in both languages: HexIDE shows the one of its own language, which it doesn't tell an add-in, and
    /// relabels the item when that language changes.
    /// </summary>
    public static AddinTitle PortMenu => Title(nameof(PortMenu));

    public static string PortTitle => Get(nameof(PortTitle));

    public static string PortNoForm => Get(nameof(PortNoForm));

    // {0}: the form's file name.
    public static string PortVisualBasic6Form(string form) => Format(nameof(PortVisualBasic6Form), form);

    // {0}: the lowest version that ports; {1}: the version in use; {2}: its folder.
    public static string PortNeedsNewerRDCore(string lowest, string version, string root) => Format(nameof(PortNeedsNewerRDCore), lowest, version, root);

    public static string PortWhileRunning => Get(nameof(PortWhileRunning));

    // {0}: the files' names.
    public static string PortUnsaved(string files) => Format(nameof(PortUnsaved), files);

    // {0}: the form's file name; {1}, {2} and {3}: the same name as a .rdform, a .xaml and a .frx.
    public static string PortQuestion(string form) => Format(nameof(PortQuestion), form, Path.ChangeExtension(form, ".rdform"),
        Path.ChangeExtension(form, ".xaml"), Path.ChangeExtension(form, ".frx"));

    public static string PortYes => Get(nameof(PortYes));

    public static string Cancel => Get(nameof(Cancel));

    // {0}: the form's file name.
    public static string Porting(string form) => Format(nameof(Porting), form);

    // {0}: the form's file name.
    public static string PortDone(string form) => Format(nameof(PortDone), form);

    // {0}: the form's file name. What rdc wrote follows it.
    public static string PortRefused(string form) => Format(nameof(PortRefused), form);

    // {0}: the form's file name.
    public static string PortUnfinished(string form) => Format(nameof(PortUnfinished), form);

    public static AddinTitle NewFormMenu => Title(nameof(NewFormMenu));

    public static string NewFormMenuText => Get(nameof(NewFormMenu));

    public static string NewFormTitle => Get(nameof(NewFormTitle));

    // {0}: the folder.
    public static string NewFormPrompt(string folder) => Format(nameof(NewFormPrompt), folder);

    public static string NewFormNoProject => Get(nameof(NewFormNoProject));

    public static string NewFormNotSupported => Get(nameof(NewFormNotSupported));

    // {0}: the project's name.
    public static string NewFormNoModule(string project) => Format(nameof(NewFormNoModule), project);

    public static string NewFormNotStarted => Get(nameof(NewFormNotStarted));
    public static string NewFormInstalling => Get(nameof(NewFormInstalling));

    public static string NewFormNoServer => Get(nameof(NewFormNoServer));

    public static string NewFormStarting => Get(nameof(NewFormStarting));

    public static string NewFormFileExists => Get(nameof(NewFormFileExists));

    // {0}: why.
    public static string NewFormNotMade(string reason) => Format(nameof(NewFormNotMade), reason);

    // {0}: why.
    public static string NewFormNotListed(string reason) => Format(nameof(NewFormNotListed), reason);

    // {0}: the form's name.
    public static string NewFormNotShown(string name) => Format(nameof(NewFormNotShown), name);

    // {0}: why.
    public static string NewFormStillListed(string reason) => Format(nameof(NewFormStillListed), reason);

    public static AddinTitle DesignerTitle => Title(nameof(DesignerTitle));

    public static string DesignerForms => Get(nameof(DesignerForms));

    public static string DesignerControls => Get(nameof(DesignerControls));

    public static string DesignerPages => Get(nameof(DesignerPages));

    public static string DesignerNoForm => Get(nameof(DesignerNoForm));

    public static string DesignerNotConnected => Get(nameof(DesignerNotConnected));

    public static string DesignerNotSupported => Get(nameof(DesignerNotSupported));

    public static string DesignerNoDocument => Get(nameof(DesignerNoDocument));

    public static string DesignerNotText => Get(nameof(DesignerNotText));

    // {0}: the document's file name.
    public static string DesignerFileChanged(string file) => Format(nameof(DesignerFileChanged), file);

    // {0}: the form's name.
    public static string DesignerCannotOpenCode(string form) => Format(nameof(DesignerCannotOpenCode), form);

    // {0}: why.
    public static string DesignerFailed(string reason) => Format(nameof(DesignerFailed), reason);

    // {0}: the line, from 1; {1}: what is wrong there.
    public static string DesignerError(int line, string message) => Format(nameof(DesignerError), line, message);

    public static string DesignerUndo => Get(nameof(DesignerUndo));

    public static string DesignerRedo => Get(nameof(DesignerRedo));

    public static string DesignerDelete => Get(nameof(DesignerDelete));

    public static string DesignerReset => Get(nameof(DesignerReset));

    public static string DesignerToolTip => Get(nameof(DesignerToolTip));

    public static string DesignerCodeChanged => Get(nameof(DesignerCodeChanged));

    // {0}: the control's name, or the form's.
    public static string DesignerCodeBusy(string name) => Format(nameof(DesignerCodeBusy), name);

    // {0}: the form's name.
    public static string DesignerCodeNotShown(string form) => Format(nameof(DesignerCodeNotShown), form);

    // {0}: the module's file name.
    public static string DesignerTextDiffers(string file) => Format(nameof(DesignerTextDiffers), file);

    // {0}: the module's file name.
    public static string DesignerCannotEncode(string file) => Format(nameof(DesignerCannotEncode), file);

    // {0}: the module's name.
    public static string DesignerCodeUnsaved(string module) => Format(nameof(DesignerCodeUnsaved), module);

    // {0}: the files' names.
    public static string DesignerSaveFirst(string files) => Format(nameof(DesignerSaveFirst), files);

    public static string DesignerCannotRenameFiles => Get(nameof(DesignerCannotRenameFiles));

    // {0}: the file's name.
    public static string DesignerCannotChange(string file) => Format(nameof(DesignerCannotChange), file);

    public static string DesignerCannotUndo => Get(nameof(DesignerCannotUndo));

    public static string DesignerEvents => Get(nameof(DesignerEvents));

    public static string DesignerSnapToGrid => Get(nameof(DesignerSnapToGrid));

    public static string DesignerShowGrid => Get(nameof(DesignerShowGrid));

    public static string DesignerByCategory => Get(nameof(DesignerByCategory));

    public static string DesignerAToZ => Get(nameof(DesignerAToZ));

    public static string DesignerEventsOfOne => Get(nameof(DesignerEventsOfOne));

    public static string DesignerEventIsDefault => Get(nameof(DesignerEventIsDefault));

    public static string DesignerEventIsHandled => Get(nameof(DesignerEventIsHandled));

    // {0}: the event's name.
    public static string DesignerGoToEvent(string name) => Format(nameof(DesignerGoToEvent), name);

    // {0}: the event's name.
    public static string DesignerWriteEvent(string name) => Format(nameof(DesignerWriteEvent), name);

    public static string DesignerToolboxBorder => Get(nameof(DesignerToolboxBorder));

    public static string DesignerPropertiesBorder => Get(nameof(DesignerPropertiesBorder));

    // {0}: the event's name.
    public static string DesignerDefaultEvent(string name) => Format(nameof(DesignerDefaultEvent), name);

    public static string DesignerRename => Get(nameof(DesignerRename));

    // {0}: the control's or the form's name.
    public static string DesignerNewName(string name) => Format(nameof(DesignerNewName), name);

    public static string DesignerTabOrder => Get(nameof(DesignerTabOrder));

    public static string DesignerFontButton => Get(nameof(DesignerFontButton));

    public static string DesignerColorOf(string value) => Format(nameof(DesignerColorOf), value);

    public static string DesignerPickColor(string property, string value) => Format(nameof(DesignerPickColor), property, value);

    public static string DesignerValuesOf(string property) => Format(nameof(DesignerValuesOf), property);

    public static string DesignerSideOf(string property, string side) => Format(nameof(DesignerSideOf), property, side);

    public static string DesignerCancel => Get(nameof(DesignerCancel));

    public static string DesignerFontTitle => Get(nameof(DesignerFontTitle));

    public static string DesignerFontName => Get(nameof(DesignerFontName));

    public static string DesignerFontSize => Get(nameof(DesignerFontSize));

    public static string DesignerFontBold => Get(nameof(DesignerFontBold));

    public static string DesignerFontItalic => Get(nameof(DesignerFontItalic));

    public static string DesignerFontUnderline => Get(nameof(DesignerFontUnderline));

    public static string DesignerFontStrikethrough => Get(nameof(DesignerFontStrikethrough));

    public static string DesignerFontSample => Get(nameof(DesignerFontSample));

    /// <summary>{0}: the control, or the controls.</summary>
    public static string DesignerItemsTitle(string name) => Format(nameof(DesignerItemsTitle), name);

    public static string DesignerItemsButton(string property) => Format(nameof(DesignerItemsButton), property);

    public static string DesignerControlCount(int count) => Format(nameof(DesignerControlCount), count);

    public static string DesignerItemsUp => Get(nameof(DesignerItemsUp));

    public static string DesignerItemsDown => Get(nameof(DesignerItemsDown));

    public static string DesignerItemsDelete => Get(nameof(DesignerItemsDelete));

    public static string DesignerItemsCopy => Get(nameof(DesignerItemsCopy));

    public static string DesignerPictureTitle(string property) => Format(nameof(DesignerPictureTitle), property);

    public static string DesignerPictureButton(string property) => Format(nameof(DesignerPictureButton), property);

    public static string DesignerPictureRemove(string property) => Format(nameof(DesignerPictureRemove), property);

    public static string DesignerPictureTypes => Get(nameof(DesignerPictureTypes));

    // {0}: why.
    public static string DesignerPictureNotCopied(string reason) => Format(nameof(DesignerPictureNotCopied), reason);

    public static string DesignerItemsChanged => Get(nameof(DesignerItemsChanged));

    public static string TestsNotConnected => Get(nameof(TestsNotConnected));

    public static string TestsFinding => Get(nameof(TestsFinding));

    public static string TestsNotFound => Get(nameof(TestsNotFound));

    // {0}: how many tests.
    public static string TestsFound(int count) => Format(nameof(TestsFound), count);

    // {0}: how many runs: a test that runs once, or a row of one.
    public static string TestsRunning(int count) => Format(nameof(TestsRunning), count);

    // {0}: passed; {1}: failed; {2}: inconclusive; {3}: ignored.
    public static string TestsRan(int passed, int failed, int inconclusive, int ignored) =>
        Format(nameof(TestsRan), passed, failed, inconclusive, ignored);

    // {0}: the files' names.
    public static string TestsUnsaved(string files) => Format(nameof(TestsUnsaved), files);

    public static string TestsOld => Get(nameof(TestsOld));

    public static string TestsNoExtension => Get(nameof(TestsNoExtension));

    public static string TestsServerStopped => Get(nameof(TestsServerStopped));

    // {0}: the module's file name; {1}: the line.
    public static string TestsCannotGoTo(string file, int line) => Format(nameof(TestsCannotGoTo), file, line);

    public static string TestsCancelled => Get(nameof(TestsCancelled));

    // {0}: why.
    public static string TestsFailed(string reason) => Format(nameof(TestsFailed), reason);

    // {0}: how many milliseconds.
    public static string TestsDuration(long milliseconds) => Format(nameof(TestsDuration), milliseconds);

    public static string TestsRunAll => Get(nameof(TestsRunAll));

    public static string TestsRunFailed => Get(nameof(TestsRunFailed));

    public static string TestsRunSelected => Get(nameof(TestsRunSelected));

    public static string TestsRefresh => Get(nameof(TestsRefresh));

    public static string TestsCancel => Get(nameof(TestsCancel));

    /// <summary>The Test Explorer's window, menu item and command, in each language of the add-in, as HexIDE shows them in its own.</summary>
    public static AddinTitle TestExplorerTitle => Title(nameof(TestExplorerTitle));
}
