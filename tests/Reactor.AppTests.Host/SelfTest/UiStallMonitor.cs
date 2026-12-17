using System.Diagnostics;
using Microsoft.UI.Dispatching;

namespace Microsoft.UI.Reactor.AppTests.Host.SelfTest;

/// <summary>
/// Opt-in UI-thread stall monitor (issue #1769). With <c>REACTOR_SELFTEST_STALL_MS=&lt;ms&gt;</c>
/// set, a background thread queues a no-op onto the UI dispatcher at normal priority every
/// <see cref="PingIntervalMs"/> and prints <c># UI stall: &lt;ms&gt; ms during &lt;fixture&gt;</c> when
/// the no-op took at least that long to run. That separates "the UI thread is often busy on this
/// machine" from "one fixture blocks it", which a fixture's own elapsed time can't.
/// </summary>
internal static class UiStallMonitor
{
    internal const string EnvVar = "REACTOR_SELFTEST_STALL_MS";
    private const int PingIntervalMs = 50;

    internal static int? ThresholdFromEnvironment()
    {
        var raw = Environment.GetEnvironmentVariable(EnvVar);
        return int.TryParse(raw, out var ms) && ms > 0 ? ms : null;
    }

    /// <summary>Starts the monitor when the env var is set. <paramref name="currentFixture"/> names the running fixture, or null between fixtures.</summary>
    internal static void StartIfEnabled(DispatcherQueue dispatcher, Func<string?> currentFixture)
    {
        if (ThresholdFromEnvironment() is not { } threshold) return;
        // Captured once: some fixtures swap Console.Out to assert on what they print, and a stall
        // line landing in their buffer would fail them.
        var output = Console.Out;
        output.WriteLine($"# UI stall monitor: threshold {threshold} ms, ping every {PingIntervalMs} ms");
        var thread = new Thread(() => Loop(dispatcher, currentFixture, threshold, output))
        {
            IsBackground = true,
            Name = "Reactor.SelfTest.UiStallMonitor",
        };
        thread.Start();
    }

    private static void Loop(DispatcherQueue dispatcher, Func<string?> currentFixture, int thresholdMs, TextWriter output)
    {
        using var ran = new ManualResetEventSlim(false);
        long ranAt = 0;
        while (true)
        {
            ran.Reset();
            var fixture = currentFixture();
            var start = Stopwatch.GetTimestamp();
            // The callback stamps when it ran on the UI thread, so a slow wake-up of this
            // monitor thread on a busy machine isn't reported as a UI stall.
            if (!dispatcher.TryEnqueue(DispatcherQueuePriority.Normal, () =>
                {
                    Volatile.Write(ref ranAt, Stopwatch.GetTimestamp());
                    ran.Set();
                }))
                return;
            ran.Wait();
            var ms = Stopwatch.GetElapsedTime(start, Volatile.Read(ref ranAt)).TotalMilliseconds;
            if (ms >= thresholdMs)
            {
                var after = currentFixture();
                var where = fixture == after ? fixture ?? "<between fixtures>" : $"{fixture ?? "<between fixtures>"} -> {after ?? "<between fixtures>"}";
                output.WriteLine($"# UI stall: {ms:0} ms during {where}");
            }
            Thread.Sleep(PingIntervalMs);
        }
    }
}
