using RDCore.PlatformInstaller;

namespace RDCore.HexIDE.Platform;

/// <summary>What the user answers to a question about where RDCore's platform comes from.</summary>
internal enum PlatformAnswer
{
    /// <summary>Not now: no platform.</summary>
    NotNow,

    /// <summary>Install RDCore from its releases, in the installer's root.</summary>
    Install,

    /// <summary>Use the RDCore found on the machine.</summary>
    UseFound,

    /// <summary>Locate an RDCore on the machine, in a folder the user picks.</summary>
    Locate,
}

/// <summary>
/// What the add-in asks or tells its user while it gets the platform. HexIDE offers an add-in no dialogs of its own, so the
/// add-in shows these itself (<see cref="AvaloniaPrompts"/>).
/// </summary>
internal interface IUserPrompts
{
    /// <summary>
    /// Asks whether to download <paramref name="release"/> into <paramref name="target"/>: <see cref="PlatformAnswer.Install"/>
    /// when the user agrees, <see cref="PlatformAnswer.Locate"/> when they would rather locate an RDCore on the machine, which
    /// is offered only with <paramref name="canLocate"/>, and <see cref="PlatformAnswer.NotNow"/> otherwise.
    /// </summary>
    /// <param name="release">The release to download.</param>
    /// <param name="target">Where it goes.</param>
    /// <param name="canLocate">Whether to offer to locate an RDCore instead.</param>
    Task<PlatformAnswer> ConfirmDownloadAsync(PlatformRelease release, string target, bool canLocate);

    /// <summary>
    /// Asks what to do with <paramref name="found"/>, an RDCore already on the machine that the add-in can use:
    /// <see cref="PlatformAnswer.UseFound"/>, <see cref="PlatformAnswer.Install"/> in <paramref name="target"/> instead,
    /// <see cref="PlatformAnswer.Locate"/> another one, or <see cref="PlatformAnswer.NotNow"/>.
    /// </summary>
    /// <param name="found">The RDCore found.</param>
    /// <param name="target">Where an installation goes.</param>
    Task<PlatformAnswer> ChooseFoundAsync(PlatformFolder found, string target);

    /// <summary>Asks for the folder of an RDCore platform; null when the user picks none.</summary>
    Task<string?> PickFolderAsync();

    /// <summary>Tells the user something they can only acknowledge.</summary>
    /// <param name="message">What to tell.</param>
    Task TellAsync(string message);

    /// <summary>
    /// Asks whether to port <paramref name="form"/> to RDForms, saying what the port changes; the default is not to.
    /// </summary>
    /// <param name="form">The form's file name.</param>
    Task<bool> ConfirmPortAsync(string form);

    /// <summary>
    /// Shows that <paramref name="form"/> is being ported, over HexIDE's main window, which can't be used until it is disposed.
    /// </summary>
    /// <param name="form">The form's file name.</param>
    IDisposable ShowPorting(string form);

    /// <summary>
    /// Shows how a port ended, in a window that leaves HexIDE usable.
    /// </summary>
    /// <param name="message">How it ended.</param>
    /// <param name="output">What <c>rdc</c> wrote, which the user can copy from; empty when there is none.</param>
    void ShowPortResult(string message, string output);

    /// <summary>
    /// Asks for a name, with one proposed. The box stays open, with what was typed, while <paramref name="accept"/> gives a sentence.
    /// </summary>
    /// <param name="title">The box's title.</param>
    /// <param name="question">What is asked.</param>
    /// <param name="proposed">The name proposed.</param>
    /// <param name="accept">Takes the name, or says why not. The box can't be closed while it runs. It doesn't throw.</param>
    Task AskNameAsync(string title, string question, string proposed, Func<string, Task<string?>> accept);

    /// <summary>Shows how an installation of <paramref name="release"/> goes, until it is disposed.</summary>
    /// <param name="release">The release being installed.</param>
    IInstallView ShowInstall(PlatformRelease release);
}

/// <summary>An installation's progress, shown while it lasts.</summary>
internal interface IInstallView : IProgress<InstallProgress>, IDisposable;
