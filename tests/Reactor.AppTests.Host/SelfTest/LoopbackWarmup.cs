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
        var dump = StallDump.Arm("loopback warm-up");
        try
        {
            // WhenAny, not WaitAsync: which task won decides it, so a timeout can't be misread
            // when the warm-up completes while the timeout is being handled.
            using var timer = new CancellationTokenSource();
            if (await Task.WhenAny(work, Task.Delay(Bound, timer.Token)) != work)
            {
                Observe(work);
                Report($"still running after {Bound.TotalSeconds:0} s, continuing without it; {steps}");
                return;
            }
            timer.Cancel();
            await work;
        }
        catch (Exception ex) when (IsNetworkFailure(ex))
        {
            Report($"failed after {clock.ElapsedMilliseconds} ms: {ex.GetType().Name}: {ex.Message}; {steps}");
            return;
        }
        finally
        {
            // A dump that started just before the warm-up ended still pauses the process:
            // let it finish here, before the first fixture's timeout starts counting.
            await dump.DisarmAsync();
        }
        var ms = clock.ElapsedMilliseconds;
        Console.WriteLine(
            $"{Marker}{ms} ms {ProcessCounters.Now().Since(before)}; {ProcessCounters.DescribeRuntime()}, " +
            $"system proxy {ProcessCounters.DescribeSystemProxy()}");
        if (ms >= SlowMs) Console.WriteLine($"{Marker}{steps}");
        Console.Out.Flush();
    }

    /// <summary>
    /// Prints a warm-up that did not finish. The run goes on, so on GitHub Actions it is also
    /// a <c>::warning</c> annotation: a warm-up that fails on every run would otherwise only
    /// show up as the #1718 flake coming back. The annotation reaches the run page in the
    /// lanes that print the host's stdout directly (AOT, Coverage).
    /// </summary>
    private static void Report(string message)
    {
        Console.WriteLine(Marker + message);
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true")
            Console.WriteLine($"::warning title=Loopback warm-up (issue #1718)::{message}");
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
        // The calls the devtools MCP server and the preview capture server make, including
        // the HTTP.sys timeouts both set on the listener before it starts.
        var port = LoopbackHttpListener.ProbeFreePort();
        steps.Mark("probe port");
        RandomNumberGenerator.Fill(new byte[32]);
        steps.Mark("token");
        var (listener, bound) = LoopbackHttpListener.Start(port, pinned: false, ConfigureTimeouts);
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
    /// The servers' <c>ConfigureTimeouts</c> (DevtoolsMcpServer.cs, PreviewCaptureServer.cs),
    /// which are private: the same <see cref="HttpListener.TimeoutManager"/> values.
    /// </summary>
    private static void ConfigureTimeouts(HttpListener listener)
    {
        try
        {
            var tm = listener.TimeoutManager;
            tm.HeaderWait = TimeSpan.FromSeconds(10);
            tm.EntityBody = TimeSpan.FromSeconds(10);
            tm.IdleConnection = TimeSpan.FromSeconds(15);
            tm.RequestQueue = TimeSpan.FromSeconds(10);
        }
        catch (Exception ex) when (ex is HttpListenerException or PlatformNotSupportedException)
        {
            // As in the servers: HTTP.sys rejected a timeout property.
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
