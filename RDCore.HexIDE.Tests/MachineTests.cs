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

            var exitCode = await new Machine().RunAsync(shell, script, new Dictionary<string, string> { [name] = "7" },
                TimeSpan.FromMinutes(1), TestContext.CancellationToken);

            Assert.AreEqual(7, exitCode);
        }
        finally
        {
            Environment.SetEnvironmentVariable(name, null);
        }
    }
}
