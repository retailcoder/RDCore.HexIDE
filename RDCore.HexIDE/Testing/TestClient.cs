using System.Collections.Concurrent;
using System.Text.Json;
using RDCore.SDK.Client;
using RDCore.UnitTesting.Protocol;

namespace RDCore.HexIDE.Testing;

/// <summary>
/// The test protocol of RDCore's unit testing extension (<see cref="TestRequests"/>) over the add-in's channel to the language server,
/// which relays it to the extension: the tests of the workspace, and runs of them whose results come one at a time as each test ends.
/// </summary>
/// <remarks>
/// A run's summary counts its results (<see cref="TestRunSummary.ResultCount"/>), so a run ends once each of them has been given to
/// the run's callback, whichever of the answer and the last result comes first. A result of a run that ended, cancelled say, is dropped.
/// </remarks>
internal sealed class TestClient : IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly IRDCorePlatformChannel channel;
    private readonly ConcurrentDictionary<string, Run> runs = new(StringComparer.Ordinal);
    private readonly IDisposable results;

    /// <summary>
    /// A client of the test protocol on <paramref name="channel"/>, which takes the results the language server relays.
    /// </summary>
    /// <param name="channel">The add-in's channel to the language server.</param>
    public TestClient(IRDCorePlatformChannel channel)
    {
        this.channel = channel;
        results = channel.OnNotification(TestRequests.Result, (parameters, _) =>
        {
            if (parameters is { } json && json.Deserialize<TestResultParams>(Json) is { } result && runs.TryGetValue(result.RunId, out var run))
            {
                run.Add(result);
            }

            return Task.CompletedTask;
        });
    }

    /// <summary>
    /// The tests of the workspace, as the extension finds them; it runs nothing.
    /// </summary>
    /// <param name="token">Cancels the request.</param>
    public async Task<TestDiscoveryResult> DiscoverAsync(CancellationToken token) =>
        Read<TestDiscoveryResult>(await channel.SendRequestAsync(TestRequests.Discover, Write(new TestDiscoverParams()), token), TestRequests.Discover);

    /// <summary>
    /// Runs the tests <paramref name="tests"/> selects, every test of the workspace when it is empty.
    /// </summary>
    /// <param name="tests">The tests to run.</param>
    /// <param name="onResult">Given each result as its test ends, on the thread the result arrives on.</param>
    /// <param name="token">Cancels the run: the language server is told, and the results given until then stand.</param>
    /// <returns>The run's summary, once each of its results was given to <paramref name="onResult"/>.</returns>
    public async Task<TestRunSummary> RunAsync(IReadOnlyList<TestSelection> tests, Action<TestResultParams> onResult, CancellationToken token)
    {
        var id = Guid.NewGuid().ToString("N");
        var run = new Run(onResult);
        runs[id] = run;
        try
        {
            var answer = await channel.SendRequestAsync(TestRequests.Run, Write(new TestRunParams { RunId = id, Tests = tests }), token);
            var summary = Read<TestRunSummary>(answer, TestRequests.Run);
            await run.WaitForAsync(summary.ResultCount, token);
            return summary;
        }
        finally
        {
            runs.TryRemove(id, out _);
        }
    }

    private static JsonElement Write<T>(T value) => JsonSerializer.SerializeToElement(value, Json);

    private static T Read<T>(JsonElement? answer, string method) where T : class =>
        (answer is { ValueKind: JsonValueKind.Object } json ? json.Deserialize<T>(Json) : null)
            ?? throw new InvalidDataException($"The language server answered {method} with no {typeof(T).Name}.");

    /// <inheritdoc/>
    public void Dispose() => results.Dispose();

    // a run's results as they come, and the wait for the count its summary gives.
    private sealed class Run(Action<TestResultParams> onResult)
    {
        private readonly object gate = new();
        private int count;
        private int expected = -1;
        private TaskCompletionSource? all;

        public void Add(TestResultParams result)
        {
            onResult(result);
            lock (gate)
            {
                count++;
                if (count == expected)
                {
                    all?.TrySetResult();
                }
            }
        }

        public Task WaitForAsync(int resultCount, CancellationToken token)
        {
            lock (gate)
            {
                expected = resultCount;
                if (count >= resultCount)
                {
                    return Task.CompletedTask;
                }

                all = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                return all.Task.WaitAsync(token);
            }
        }
    }
}
