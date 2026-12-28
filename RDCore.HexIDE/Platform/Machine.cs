using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace RDCore.HexIDE.Platform;

/// <summary>
/// How a process ended.
/// </summary>
/// <param name="ExitCode">Its exit code.</param>
/// <param name="Output">What it wrote to its standard output, then what it wrote to its standard error.</param>
internal sealed record MachineRun(int ExitCode, string Output);

/// <summary>What the add-in reads of the machine and runs on it, apart from files: the PATH, and processes.</summary>
internal interface IMachine
{
    /// <summary>The folders of the user's PATH, in order, each once.</summary>
    IReadOnlyList<string> PathFolders { get; }

    /// <summary>
    /// Runs <paramref name="executable"/> with <paramref name="arguments"/>, without a window, and gives how it ended. One
    /// still running after <paramref name="timeout"/> is stopped, and the run fails with <see cref="TimeoutException"/>.
    /// </summary>
    /// <param name="executable">The executable's full path.</param>
    /// <param name="arguments">Its arguments, one each.</param>
    /// <param name="environment">The environment variables to set for it, over the add-in's own.</param>
    /// <param name="timeout">The longest it may run.</param>
    /// <param name="cancellationToken">Stops it.</param>
    Task<MachineRun> RunAsync(string executable, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string> environment, TimeSpan timeout,
        CancellationToken cancellationToken);
}

/// <summary>The machine the add-in runs on.</summary>
internal sealed class Machine : IMachine
{
    /// <inheritdoc/>
    /// <remarks>
    /// On Windows, the user's and the machine's PATH as they are stored, after the process's own: an installation that adds a
    /// folder to them while HexIDE runs is found without a restart.
    /// </remarks>
    public IReadOnlyList<string> PathFolders
    {
        get
        {
            var values = OperatingSystem.IsWindows()
                ? new[] { EnvironmentVariableTarget.Process, EnvironmentVariableTarget.User, EnvironmentVariableTarget.Machine }
                    .Select(target => Environment.GetEnvironmentVariable("PATH", target))
                : [Environment.GetEnvironmentVariable("PATH")];
            var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
            return values.OfType<string>()
                .SelectMany(value => value.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                .Select(Environment.ExpandEnvironmentVariables)
                .Distinct(comparer)
                .ToList();
        }
    }

    /// <inheritdoc/>
    public async Task<MachineRun> RunAsync(string executable, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string> environment,
        TimeSpan timeout, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }
        foreach (var (name, value) in environment)
        {
            start.Environment[name] = value;
        }

        using var process = Process.Start(start) ?? throw new InvalidOperationException($"{executable} didn't start.");
        // Read whole, so a process that writes a lot never waits on a full pipe.
        var output = ReadAsync(process.StandardOutput);
        var error = ReadAsync(process.StandardError);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);
        try
        {
            await process.WaitForExitAsync(limit.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            cancellationToken.ThrowIfCancellationRequested();
            throw new TimeoutException($"{executable} was still running after {timeout.TotalSeconds} seconds, and was stopped.");
        }

        await Task.WhenAll(output, error);
        if (process.ExitCode != 0)
        {
            Trace.TraceWarning($"RDCore for HexIDE: {executable} {string.Join(' ', arguments)} exited with {process.ExitCode}: {error.Result.Trim()}");
        }
        return new MachineRun(process.ExitCode, output.Result + error.Result);
    }

    private static async Task<string> ReadAsync(StreamReader pipe)
    {
        using var bytes = new MemoryStream();
        await pipe.BaseStream.CopyToAsync(bytes);
        return Decode(bytes.ToArray(), OperatingSystem.IsWindows() ? CodePagesEncodingProvider.Instance.GetEncoding((int)GetOEMCP()) : null);
    }

    /// <summary>
    /// What a console program wrote: UTF-8, or the console's code page, which a program that doesn't choose UTF-8 writes in on Windows.
    /// </summary>
    /// <param name="written">The bytes.</param>
    /// <param name="console">The console's code page, or null where consoles are UTF-8.</param>
    internal static string Decode(byte[] written, Encoding? console)
    {
        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(written);
        }
        catch (DecoderFallbackException)
        {
            return (console ?? Encoding.UTF8).GetString(written);
        }
    }

    // The code page of a new console, as a process started without a window has one of its own.
    [DllImport("kernel32.dll")]
    private static extern uint GetOEMCP();
}
