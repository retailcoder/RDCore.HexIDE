using System.Text;
using RDCore.HexIDE.Platform;

namespace RDCore.HexIDE.Tests;

/// <summary>How the add-in runs a process on the machine.</summary>
[TestClass]
public sealed class MachineTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public async Task A_run_sets_the_environment_it_is_given_over_the_add_in_s_own()
    {
        // A name no other test or process uses, so the add-in's own value is this test's alone.
        var name = $"RDCORE_HEXIDE_TEST_{Guid.NewGuid():N}";
        Environment.SetEnvironmentVariable(name, "5");
        try
        {
            // The shell exits with the variable's value: the code says which value the process was given.
            var (shell, script) = OperatingSystem.IsWindows()
                ? (Path.Combine(Environment.SystemDirectory, "cmd.exe"), new[] { "/c", $"exit %{name}%" })
                : ("/bin/sh", new[] { "-c", $"exit ${name}" });

            var run = await new Machine().RunAsync(shell, script, new Dictionary<string, string> { [name] = "7" },
                TimeSpan.FromMinutes(1), TestContext.CancellationToken);

            Assert.AreEqual(7, run.ExitCode);
        }
        finally
        {
            Environment.SetEnvironmentVariable(name, null);
        }
    }

    [TestMethod]
    public async Task A_run_gives_what_the_process_wrote_to_its_output_and_then_to_its_error()
    {
        var (shell, script) = OperatingSystem.IsWindows()
            ? (Path.Combine(Environment.SystemDirectory, "cmd.exe"), new[] { "/c", "echo failed>&2& echo said" })
            : ("/bin/sh", new[] { "-c", "echo failed >&2; echo said" });

        var run = await new Machine().RunAsync(shell, script, new Dictionary<string, string>(), TimeSpan.FromMinutes(1),
            TestContext.CancellationToken);

        CollectionAssert.AreEqual(new[] { "said", "failed" }, run.Output.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
    }

    [TestMethod]
    public void What_a_process_writes_is_read_as_UTF_8_or_else_in_the_console_s_code_page()
    {
        const string text = "Entry.frm : porté";
        var console = CodePagesEncodingProvider.Instance.GetEncoding(850)!;

        Assert.AreEqual(text, Machine.Decode(Encoding.UTF8.GetBytes(text), console));
        Assert.AreEqual(text, Machine.Decode(console.GetBytes(text), console));
    }
}
