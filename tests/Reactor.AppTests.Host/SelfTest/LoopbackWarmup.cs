using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using Microsoft.UI.Reactor.Hosting.Devtools;

namespace Microsoft.UI.Reactor.AppTests.Host.SelfTest;

/// <summary>
/// Pays the one-time cost of the loopback HTTP server path once, before the first fixture
/// and off the UI thread (issue #1718).
/// </summary>
/// <remarks>
/// <para>In the JIT-compiled lanes (Coverage, Packaged) the first loopback server a host
/// process starts has taken up to 53 s, synchronously on the UI thread inside
/// <see cref="LoopbackHttpListener.ProbeFreePort"/> and <see cref="HttpListener.Start"/>,
/// and its first request more. NativeAOT on the same runner image never took over 262 ms.
/// The cost is paid once per process: when the preview-server fixture had already paid it,
/// the devtools fixture after it took ~150 ms. So the warm-up runs that path here, where
/// nothing is timing it, and whichever fixture comes first no longer inherits the stall.</para>
/// <para>It doesn't fail the run. A warm-up that fails at the network level
/// (<see cref="IsNetworkFailure"/>) or outlives <see cref="Bound"/> is reported and the run
/// goes on; the network fixtures still bound their own start.</para>
/// </remarks>
internal static class LoopbackWarmup
{
    internal const string Marker = "# Loopback warm-up: ";

    /// <summary>How long the runner waits for the warm-up before moving on without it.</summary>
    internal static readonly TimeSpan Bound = TimeSpan.FromSeconds(120);

    /// <summary>A warm-up at least this slow prints a line per step.</summary>
    private const long SlowMs = 1000;

    internal static async Task RunAsync()
    {
        var clock = Stopwatch.StartNew();
        var before = ProcessCounters.Now();
        var steps = new Steps();
        var work = Task.Run(() => WarmAsync(steps));
        using (StallDump.Arm("loopback warm-up"))
        {
            try
            {
                await work.WaitAsync(Bound);
            }
            catch (TimeoutException) when (!work.IsCompleted)
            {
                Observe(work);
                Console.WriteLine($"{Marker}still running after {Bound.TotalSeconds:0} s, continuing without it; {steps}");
                Console.Out.Flush();
                return;
            }
            catch (Exception ex) when (IsNetworkFailure(ex))
            {
                Console.WriteLine($"{Marker}failed after {clock.ElapsedMilliseconds} ms: {ex.GetType().Name}: {ex.Message}; {steps}");
                Console.Out.Flush();
                return;
            }
        }
        var ms = clock.ElapsedMilliseconds;
        Console.WriteLine(
            $"{Marker}{ms} ms {ProcessCounters.Now().Since(before)}; {ProcessCounters.DescribeRuntime()}, " +
            $"system proxy {ProcessCounters.DescribeSystemProxy()}");
        if (ms >= SlowMs) Console.WriteLine($"{Marker}{steps}");
        Console.Out.Flush();
    }

    /// <summary>
    /// What the warm-up's network steps can throw: a port or prefix that can't be bound
    /// (<see cref="IOException"/>, including <see cref="LoopbackPortUnavailableException"/>;
    /// <see cref="HttpListenerException"/> and socket errors, both
    /// <see cref="global::System.ComponentModel.Win32Exception"/>), a failed or timed-out
    /// request, a listener closed under the request, or no system RNG. Anything else is a bug
    /// in the warm-up and surfaces as one.
    /// </summary>
    private static bool IsNetworkFailure(Exception ex) => ex is
        IOException or
        global::System.ComponentModel.Win32Exception or
        HttpRequestException or
        OperationCanceledException or
        InvalidOperationException or
        UnauthorizedAccessException or
        CryptographicException;

    private static async Task WarmAsync(Steps steps)
    {
        // The same calls the devtools MCP server and the preview capture server make.
        var port = LoopbackHttpListener.ProbeFreePort();
        steps.Mark("probe port");
        RandomNumberGenerator.Fill(new byte[32]);
        steps.Mark("token");
        var (listener, bound) = LoopbackHttpListener.Start(port, pinned: false);
        steps.Mark("listener started");
        var serve = Task.Run(async () =>
        {
            var context = await listener.GetContextAsync();
            context.Response.StatusCode = (int)HttpStatusCode.NoContent;
            context.Response.Close();
        });
        try
        {
            using var client = LoopbackHttp.CreateClient(bound, Bound);
            using var response = await client.GetAsync("warmup");
            await serve;
            steps.Mark($"request {(int)response.StatusCode}");
        }
        finally
        {
            listener.Close();
            Observe(serve);
            steps.Mark("listener closed");
        }
    }

    /// <summary>
    /// Keeps a faulted warm-up task from surfacing later as an unobserved task exception,
    /// which some fixtures count.
    /// </summary>
    private static void Observe(Task task) =>
        _ = task.ContinueWith(t => _ = t.Exception, CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);

    /// <summary>Per-step elapsed time and counters, readable while the warm-up still runs.</summary>
    private sealed class Steps
    {
        private readonly Lock _gate = new();
        private readonly List<string> _marks = new();
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private long _lastMs;
        private ProcessCounters _last = ProcessCounters.Now();

        internal void Mark(string step)
        {
            var now = ProcessCounters.Now();
            lock (_gate)
            {
                var ms = _clock.ElapsedMilliseconds;
                _marks.Add($"{step} +{ms - _lastMs}ms ({now.Since(_last)})");
                _lastMs = ms;
                _last = now;
            }
        }

        public override string ToString()
        {
            lock (_gate)
            {
                return _marks.Count == 0 ? "steps: none finished" : "steps: " + string.Join(" | ", _marks);
            }
        }
    }
}
