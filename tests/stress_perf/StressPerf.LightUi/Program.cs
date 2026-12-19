// StressPerf.LightUi — C# Reactor ports of the two light-UI workloads in the Rust
// windows-reactor perf crate (microsoft/windows-rs crates/tests/libs/reactor_perf):
//
//   --workload tasks     tasks.rs:    task list + detail app replaying a fixed 12-action script
//   --workload contexts  contexts.rs: broad vs local context propagation across N leaves
//
// On StocksGrid (4,900 TextBlocks) WinUI's own layout/text/render dominates each frame, so
// framework overhead barely shows in renders/sec. These workloads keep the UI small and time
// each script step from dispatch to the end of the target component's commit, so the
// framework's own cost is what gets measured. The tree, sizes, script, warmup and report
// format follow the Rust files at the windows-rs revision pinned by perf-compare.yml
// (RUST_REF); see README.md next to this file for the deliberate differences.

using System.Globalization;
using Microsoft.UI.Reactor;
using StressPerf.LightUi;
using StressPerf.Shared;

var options = LightUiOptions.Parse(args);
if (options.Headless)
    ConsoleHelper.EnsureConsole();

// A render error would otherwise leave Reactor's fallback text on screen and the run hanging
// until the runner's timeout. Fail the run at once with the exception instead.
ReactorApp.DefaultRenderErrorHandler = error =>
{
    Probe.Fail(options.Workload, error.Exception.ToString());
    return null;
};

switch (options.Workload)
{
    case "tasks":
        TaskViewer.Options = options;
        ReactorApp.Run<TaskViewer.Workspace>(TaskViewer.Title, configure: static host =>
            SizeClient(host.Window, TaskViewer.ClientWidthDip, TaskViewer.ClientHeightDip, position: null));
        break;
    case "contexts":
        ContextsWorkload.Options = options;
        ReactorApp.Run<ContextsWorkload.Root>(ContextsWorkload.Title, configure: static host =>
            SizeClient(host.Window, ContextsWorkload.ClientWidthDip, ContextsWorkload.ClientHeightDip, position: new Windows.Graphics.PointInt32(100, 100)));
        break;
}

static void SizeClient(Microsoft.UI.Xaml.Window window, double widthDip, double heightDip, Windows.Graphics.PointInt32? position)
{
    var appWindow = window.AppWindow;
    var (width, height) = PerfWindow.ClientSizePx(Microsoft.UI.Win32Interop.GetWindowFromWindowId(appWindow.Id), widthDip, heightDip);
    appWindow.ResizeClient(new Windows.Graphics.SizeInt32(width, height));
    if (position is { } p)
        appWindow.Move(p);
}

namespace StressPerf.LightUi
{
    /// <summary>The Rust port's command line (main.rs Options), restricted to the light workloads.</summary>
    internal sealed record LightUiOptions
    {
        public string Workload { get; init; } = "tasks";
        public int ContextCount { get; init; } = 16;
        public int ProviderDepth { get; init; }
        public int Count { get; init; } = 1_000;
        public int Cycles { get; init; } = 20;
        public bool Headless { get; init; }

        public static LightUiOptions Parse(string[] args)
        {
            var o = new LightUiOptions();
            for (int i = 0; i < args.Length; i++)
            {
                string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{args[i]} needs a value");
                int NextInt() => int.Parse(Next(), CultureInfo.InvariantCulture);
                o = args[i] switch
                {
                    "--workload" => o with { Workload = Next() },
                    "--count" => o with { Count = NextInt() },
                    "--cycles" => o with { Cycles = NextInt() },
                    "--contexts" => o with { ContextCount = NextInt() },
                    "--provider-depth" => o with { ProviderDepth = NextInt() },
                    // Accepted like the Rust port, where it only changes a label. It attaches a
                    // console here; the window still opens and must stay visible.
                    "--headless" => o with { Headless = true },
                    "--json" => throw new ArgumentException("--json is only supported by the grid workload (StressPerf.ReactorOptimized)"),
                    _ => throw new ArgumentException($"unknown argument: {args[i]}"),
                };
            }
            if (o.Workload is not ("tasks" or "contexts"))
                throw new ArgumentException($"unknown workload: {o.Workload} (the grid workload is StressPerf.ReactorOptimized)");
            if (o.Count < 2) throw new ArgumentException("count must be at least two");
            if (o.Cycles <= 0) throw new ArgumentException("cycles must be positive");
            if (o.ContextCount < 0) throw new ArgumentException("contexts must not be negative");
            if (o.ProviderDepth < 0) throw new ArgumentException("provider depth must not be negative");
            if (o.ProviderDepth > o.ContextCount) throw new ArgumentException("provider depth exceeds context count");
            return o;
        }
    }

    /// <summary>Timing and allocation probes shared by both workloads.</summary>
    internal static class Probe
    {
        /// <summary>33 ms, the Rust port's TICK.</summary>
        public static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(33);

        public static long Now() => global::System.Diagnostics.Stopwatch.GetTimestamp();

        public static double MsSince(long start) => global::System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;

        // The Rust port counts process-wide Rust allocator traffic. Reactor renders, reconciles
        // and runs effects on the UI thread, which is where every measured interval starts and
        // ends, so the UI thread's managed allocation counter is the comparable figure, and it
        // is cheap enough to read around every render. .NET has no allocation-count counter,
        // so the "calls" columns read n/a.
        public static long Bytes() => GC.GetAllocatedBytesForCurrentThread();

        /// <summary>Same index rule as the Rust percentile(): sorted[ceil(n * p / 100) - 1].</summary>
        public static double Percentile(List<double> values, int percent)
        {
            if (values.Count == 0) throw new InvalidOperationException("no samples");
            values.Sort();
            return values[(values.Count * percent + 99) / 100 - 1];
        }

        public static string ReportPath(string workload) =>
            global::System.IO.Path.Combine(AppContext.BaseDirectory, $"StressPerf.LightUi.{workload}.report.txt");

        public static void Exit() => Microsoft.UI.Xaml.Application.Current.Exit();

        /// <summary>
        /// Runs a timer callback; a failed check writes <c>StressPerf.LightUi.&lt;workload&gt;.error.txt</c>
        /// next to the exe and exits 1, so no report is left behind and the runner can show why.
        /// </summary>
        public static void Guard(string workload, Action body)
        {
            try
            {
                body();
            }
            catch (Exception ex)
            {
                Fail(workload, ex.ToString());
            }
        }

        public static void Fail(string workload, string message)
        {
            try { File.WriteAllText(global::System.IO.Path.Combine(AppContext.BaseDirectory, $"StressPerf.LightUi.{workload}.error.txt"), message); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"could not write the error file: {ex.Message}");
            }
            Console.Error.WriteLine(message);
            Environment.Exit(1);
        }
    }
}
