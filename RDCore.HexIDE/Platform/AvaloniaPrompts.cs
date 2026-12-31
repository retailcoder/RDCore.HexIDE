using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using RDCore.HexIDE.Resources;
using RDCore.PlatformInstaller;

namespace RDCore.HexIDE.Platform;

/// <summary>The prompts as small windows of the add-in's own, owned by HexIDE's main window and themed as it is.</summary>
internal sealed class AvaloniaPrompts : IUserPrompts
{
    /// <inheritdoc/>
    public Task<PlatformAnswer> ConfirmDownloadAsync(PlatformRelease release, string target, bool canLocate) =>
        Dispatcher.UIThread.InvokeAsync(() =>
        {
            var question = Strings.DownloadQuestion(release.Version.Text, Strings.Megabytes(release.ArchiveSize / 1_000_000d),
                "github.com/rubberduck-vba/RDCore", target);
            return canLocate
                ? AskAsync(question + Environment.NewLine + Environment.NewLine + Strings.LocateInstead,
                    (Strings.DownloadYes, PlatformAnswer.Install), (Strings.Locate, PlatformAnswer.Locate))
                : AskAsync(question, (Strings.DownloadYes, PlatformAnswer.Install));
        });

    /// <inheritdoc/>
    public Task<PlatformAnswer> ChooseFoundAsync(PlatformFolder found, string target) => Dispatcher.UIThread.InvokeAsync(() =>
        AskAsync(Strings.FoundQuestion(found.Version, found.Root, target),
            (Strings.UseFound, PlatformAnswer.UseFound), (Strings.InstallInstead, PlatformAnswer.Install), (Strings.Locate, PlatformAnswer.Locate)));

    /// <inheritdoc/>
    public Task<string?> PickFolderAsync() => Dispatcher.UIThread.InvokeAsync(async () =>
    {
        if (MainWindow is not { } owner)
        {
            return null;
        }

        var picked = await owner.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = Strings.LocateTitle,
            AllowMultiple = false,
        });
        return picked.Count == 1 ? picked[0].TryGetLocalPath() : null;
    });

    // The question, with a button for each answer, the first the default, and "Not now" last, which closing it answers too.
    private static async Task<PlatformAnswer> AskAsync(string question, params (string Label, PlatformAnswer Answer)[] answers)
    {
        var answer = PlatformAnswer.NotNow;
        var window = Dialog(question);
        var buttons = answers.Select((choice, index) =>
        {
            var button = new Button { Content = choice.Label, IsDefault = index == 0 };
            button.Click += (_, _) =>
            {
                answer = choice.Answer;
                window.Close();
            };
            return button;
        }).ToList();
        var later = new Button { Content = Strings.DownloadNo, IsCancel = true };
        later.Click += (_, _) => window.Close();
        buttons.Add(later);
        AddButtons(window, [.. buttons]);
        await ShowAsync(window);
        return answer;
    }

    /// <inheritdoc/>
    public Task TellAsync(string message) => Dispatcher.UIThread.InvokeAsync(async () =>
    {
        var window = Dialog(message);
        var ok = new Button { Content = Strings.Ok, IsDefault = true, IsCancel = true };
        ok.Click += (_, _) => window.Close();
        AddButtons(window, ok);
        await ShowAsync(window);
    });

    /// <inheritdoc/>
    public IInstallView ShowInstall(PlatformRelease release) => Dispatcher.UIThread.Invoke(() => new InstallWindow(release));

    /// <inheritdoc/>
    public Task<bool> ConfirmPortAsync(string form) => Dispatcher.UIThread.InvokeAsync(async () =>
    {
        var agreed = false;
        var window = Dialog(Strings.PortQuestion(form), Strings.PortTitle);
        var port = new Button { Content = Strings.PortYes };
        port.Click += (_, _) =>
        {
            agreed = true;
            window.Close();
        };
        var cancel = new Button { Content = Strings.Cancel, IsDefault = true, IsCancel = true };
        cancel.Click += (_, _) => window.Close();
        // Space presses the button that has the focus.
        window.Opened += (_, _) => cancel.Focus();
        AddButtons(window, port, cancel);
        await ShowAsync(window);
        return agreed;
    });

    /// <inheritdoc/>
    public IDisposable ShowPorting(string form) => Dispatcher.UIThread.Invoke(() => new PortingWindow(form));

    /// <inheritdoc/>
    public void ShowPortResult(string message, string output) => Dispatcher.UIThread.Invoke(() =>
    {
        var window = Dialog(message, Strings.PortTitle);
        if (!string.IsNullOrWhiteSpace(output))
        {
            ((StackPanel)window.Content!).Children.Add(new TextBox
            {
                Text = output.Trim(),
                IsReadOnly = true,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                Width = 640,
                MaxHeight = 360,
            });
        }
        var ok = new Button { Content = Strings.Ok, IsDefault = true, IsCancel = true };
        ok.Click += (_, _) => window.Close();
        AddButtons(window, ok);
        Show(window);
    });

    /// <inheritdoc/>
    public Task AskNameAsync(string title, string question, string proposed, Func<string, Task<string?>> accept) =>
        Dispatcher.UIThread.InvokeAsync(async () =>
        {
            var window = Dialog(question, title);
            var name = new TextBox { Text = proposed, MinWidth = 320 };
            var problem = new TextBlock { TextWrapping = TextWrapping.Wrap, MaxWidth = 480, IsVisible = false };
            var panel = (StackPanel)window.Content!;
            panel.Children.AddRange([name, problem]);
            var ok = new Button { Content = Strings.Ok, IsDefault = true };
            var cancel = new Button { Content = Strings.Cancel, IsCancel = true };
            var taking = false;
            ok.Click += async (_, _) =>
            {
                if (taking)
                {
                    return;
                }

                taking = true;
                ok.IsEnabled = cancel.IsEnabled = name.IsEnabled = false;
                var refused = await accept(name.Text ?? string.Empty);
                taking = false;
                if (refused is null)
                {
                    window.Close();
                    return;
                }

                problem.Text = refused;
                problem.IsVisible = true;
                ok.IsEnabled = cancel.IsEnabled = name.IsEnabled = true;
                name.Focus();
            };
            cancel.Click += (_, _) => window.Close();
            window.Closing += (_, e) => e.Cancel = taking && e.CloseReason == WindowCloseReason.WindowClosing;
            window.Opened += (_, _) =>
            {
                name.Focus();
                name.SelectAll();
            };
            AddButtons(window, ok, cancel);
            await ShowAsync(window);
        });

    private static Window Dialog(string message, string? title = null) => new()
    {
        Title = title ?? Strings.DownloadTitle,
        SizeToContent = SizeToContent.WidthAndHeight,
        CanResize = false,
        WindowStartupLocation = WindowStartupLocation.CenterOwner,
        ShowInTaskbar = false,
        Content = new StackPanel
        {
            Margin = new Thickness(16),
            Spacing = 16,
            Children = { new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, MaxWidth = 480 } },
        },
    };

    private static void AddButtons(Window window, params Button[] buttons)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8 };
        row.Children.AddRange(buttons);
        ((StackPanel)window.Content!).Children.Add(row);
    }

    private static Window? MainWindow =>
        (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;

    private static async Task ShowAsync(Window window)
    {
        if (MainWindow is { } owner)
        {
            await window.ShowDialog(owner);
            return;
        }
        var closed = new TaskCompletionSource();
        window.Closed += (_, _) => closed.TrySetResult();
        window.Show();
        await closed.Task;
    }

    // Not modal.
    private static void Show(Window window)
    {
        if (MainWindow is { } owner)
        {
            window.Show(owner);
        }
        else
        {
            window.Show();
        }
    }

    // Modal, so nothing is typed or saved in HexIDE's main window over the port, and there until the port ends: the user can't close it.
    private sealed class PortingWindow : IDisposable
    {
        private readonly Window window;
        private bool ended;

        public PortingWindow(string form)
        {
            window = Dialog(Strings.Porting(form), Strings.PortTitle);
            ((StackPanel)window.Content!).Children.Add(new ProgressBar { Width = 360, IsIndeterminate = true });
            window.Closing += (_, e) => e.Cancel = !ended && e.CloseReason == WindowCloseReason.WindowClosing;
            _ = ShowAsync(window);
        }

        public void Dispose() => Dispatcher.UIThread.Invoke(() =>
        {
            ended = true;
            window.Close();
        });
    }

    // Not modal: HexIDE stays usable while the platform downloads, which on a slow link takes a while.
    private sealed class InstallWindow : IInstallView
    {
        private readonly Window window;
        private readonly TextBlock stage;
        private readonly ProgressBar bar;
        private readonly string version;

        public InstallWindow(PlatformRelease release)
        {
            version = release.Version.Text;
            stage = new TextBlock { Text = Strings.Downloading(version) };
            bar = new ProgressBar { Minimum = 0, Maximum = 1, Width = 360, IsIndeterminate = true };
            window = Dialog("");
            var panel = (StackPanel)window.Content!;
            panel.Children.Clear();
            panel.Children.Add(stage);
            panel.Children.Add(bar);
            Show(window);
        }

        public void Report(InstallProgress value) => Dispatcher.UIThread.Post(() =>
        {
            stage.Text = value.Stage switch
            {
                InstallStage.Downloading => Strings.Downloading(version),
                InstallStage.Verifying => Strings.Verifying,
                InstallStage.Extracting => Strings.Extracting,
                _ => Strings.Deploying,
            };
            bar.IsIndeterminate = value.Stage != InstallStage.Downloading || value.TotalBytes is not > 0;
            if (value.TotalBytes is > 0 and var total)
            {
                bar.Value = (double)value.Bytes / total;
            }
        });

        public void Dispose() => Dispatcher.UIThread.Post(window.Close);
    }
}
