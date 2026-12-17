using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Reactor.AppTests.Host.SelfTest;
using Microsoft.UI.Reactor.Hosting.Devtools;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Microsoft.UI.Reactor.AppTests.Host.DevtoolsStress;

/// <summary>
/// <c>--screenshot-probe</c>: measures where the devtools <c>screenshot</c> tool spends its time
/// (issue #1769). Opens one window, then runs each variant <c>--iterations</c> times and prints
/// per-stage percentiles:
/// <list type="bullet">
/// <item><c>mcp</c> — the real tool over HTTP, as an agent calls it (includes dispatcher queue
/// time), with the longest time a UI-thread no-op waited during the call (<c>uiPing</c>): that is
/// how long the tool froze the app.</item>
/// <item><c>ui-full</c> / <c>ui-flags0</c> / <c>ui-noencode</c> — the capture on the UI thread with
/// <c>PW_RENDERFULLCONTENT</c>, with flags 0, and without the PNG encode.</item>
/// <item><c>bg-full</c> / <c>bg-flags0</c> — the same capture on a worker thread, with the longest
/// time a UI-thread no-op waited meanwhile (<c>uiPing</c>): high values mean <c>PrintWindow</c>
/// still needed the UI thread.</item>
/// </list>
/// Options: <c>--iterations N</c> (default 100), <c>--variants a,b</c>, <c>--cpu-burn T</c> (T
/// spinning threads, to imitate a busy runner), <c>--out DIR</c> (raw CSV + summary),
/// <c>--label L</c> (suffix for the output file names and summary heading). A bad value exits 2.
/// The summary is also appended to <c>$GITHUB_STEP_SUMMARY</c> when set. Exit code 0 unless the
/// probe crashed.
/// </summary>
internal static class ScreenshotProbe
{
    internal const string Flag = "--screenshot-probe";

    private static readonly string[] AllVariants = ["mcp", "ui-full", "ui-flags0", "ui-noencode", "bg-full", "bg-flags0"];

    private sealed class Options
    {
        public int Iterations = 100;
        public string[] Variants = AllVariants;
        public int CpuBurn;
        public string? OutDir;
        public string Label = "";
    }

    private sealed record Sample(string Variant, int Iteration, ScreenshotTimings T, double UiPingMaxMs, string? Error);

    public static int Run(string[] args)
    {
        var opts = Parse(args);
        int exitCode = 0;
        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(_ =>
        {
            var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);
            new ReactorApplication();
            var dispatcher = DispatcherQueue.GetForCurrentThread();

            var window = new Window { Title = "Reactor screenshot probe" };
            window.AppWindow.Resize(new global::Windows.Graphics.SizeInt32(800, 600));
            window.Content = BuildContent();
            window.Activate();

            dispatcher.TryEnqueue(async () =>
            {
                try
                {
                    await RunAsync(dispatcher, window, opts);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"# Screenshot probe crashed: {ex}");
                    exitCode = 1;
                }
                finally
                {
                    Terminate(exitCode);
                }
            });
        });
        return exitCode;
    }

    private static async Task RunAsync(DispatcherQueue dispatcher, Window window, Options opts)
    {
        // Let the first frame land before measuring anything.
        await Task.Delay(1500);
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);

        using var burn = CpuBurn.Start(opts.CpuBurn);
        bool aot = !global::System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported;
        Console.WriteLine(
            $"# Screenshot probe: iterations={opts.Iterations} variants={string.Join(',', opts.Variants)} cpuBurn={opts.CpuBurn} " +
            $"cpus={Environment.ProcessorCount} os={Environment.OSVersion.VersionString} session={Process.GetCurrentProcess().SessionId} " +
            $"dpi={GetDpiForWindow(hwnd)} aot={aot}");

        var samples = new List<Sample>();
        foreach (var variant in opts.Variants)
        {
            var sw = Stopwatch.StartNew();
            List<Sample> collected;
            byte[]? png = null;
            if (variant == "mcp")
                (collected, png) = await RunMcpAsync(dispatcher, window, opts.Iterations);
            else
                collected = await RunDirectAsync(dispatcher, hwnd, variant, opts.Iterations);
            samples.AddRange(collected);
            // The mcp variant is judged on the image the tool returned, not a fresh capture.
            var content = variant == "ui-noencode" || !collected.Any(s => s.Error is null) ? "n/a"
                : variant == "mcp" ? (png is null ? "n/a" : DescribePng(png))
                : await DescribeDirectCaptureAsync(hwnd, variant);
            Console.WriteLine($"# variant {variant}: {collected.Count} samples in {sw.ElapsedMilliseconds} ms, content {content}");
        }

        var summary = Summarize(samples, opts);
        Console.WriteLine(summary);
        var stepSummary = Environment.GetEnvironmentVariable("GITHUB_STEP_SUMMARY");
        if (!string.IsNullOrEmpty(stepSummary))
            File.AppendAllText(stepSummary, summary + Environment.NewLine);
        if (opts.OutDir is { } dir)
        {
            Directory.CreateDirectory(dir);
            File.WriteAllText(global::System.IO.Path.Combine(dir, $"screenshot-probe{opts.Label}.csv"), ToCsv(samples));
            File.WriteAllText(global::System.IO.Path.Combine(dir, $"screenshot-probe{opts.Label}.md"), summary);
        }
    }

    // -- variants ------------------------------------------------------------------

    private static async Task<(List<Sample> Samples, byte[]? LastPng)> RunMcpAsync(DispatcherQueue dispatcher, Window window, int iterations)
    {
        var results = new List<Sample>();
        byte[]? lastPng = null;
        using var server = new DevtoolsMcpServer(dispatcher, window);
        try
        {
            var windows = new WindowRegistry(server.BuildTag);
            windows.Attach(window, isMain: true);
            DevtoolsUiaTools.RegisterUiaTools(server, new NodeRegistry(), windows);
            await Task.Run(server.Start);

            using var client = LoopbackHttp.CreateClient(server.Port, timeout: TimeSpan.FromSeconds(30));
            var gate = new Lock();
            ScreenshotTimings? last = null;
            ScreenshotTrace.Sink = t =>
            {
                using (gate.EnterScope()) last = t;
            };
            const string body = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"screenshot\",\"arguments\":{}}}";
            for (int i = 1; i <= iterations; i++)
            {
                using (gate.EnterScope()) last = null;
                string? error = null;
                double pingMax;
                // The UI thread only awaits here, so a long ping means the tool blocked it.
                using (var pinger = UiPinger.Start(dispatcher))
                {
                    try
                    {
                        var text = await Task.Run(async () =>
                        {
                            using var req = new HttpRequestMessage(HttpMethod.Post, "mcp") { Content = new StringContent(body, Encoding.UTF8) };
                            req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
                            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", server.AuthToken);
                            using var resp = await client.SendAsync(req);
                            return await resp.Content.ReadAsStringAsync();
                        });
                        using var doc = JsonDocument.Parse(text);
                        if (doc.RootElement.TryGetProperty("error", out var err))
                            error = err.TryGetProperty("message", out var m) ? m.GetString() : "error";
                        else if (TryReadPng(doc.RootElement) is { } png)
                            lastPng = png;
                    }
                    catch (Exception ex)
                    {
                        error = $"{ex.GetType().Name}: {ex.Message}";
                    }
                    pingMax = pinger.Stop();
                }
                ScreenshotTimings? t;
                using (gate.EnterScope()) t = last;
                results.Add(new Sample("mcp", i, t ?? new ScreenshotTimings { Outcome = "no-trace" }, pingMax, error));
            }
        }
        finally
        {
            ScreenshotTrace.Sink = null;
        }
        return (results, lastPng);
    }

    private static async Task<List<Sample>> RunDirectAsync(DispatcherQueue dispatcher, IntPtr hwnd, string variant, int iterations)
    {
        var results = new List<Sample>();
        bool background = variant.StartsWith("bg-", StringComparison.Ordinal);
        uint flags = variant.EndsWith("flags0", StringComparison.Ordinal) ? 0u : ScreenshotCapture.PW_RENDERFULLCONTENT;
        bool encode = variant != "ui-noencode";
        for (int i = 1; i <= iterations; i++)
        {
            var t = new ScreenshotTimings();
            string? error = null;
            double pingMax = double.NaN;
            try
            {
                if (background)
                {
                    using var pinger = UiPinger.Start(dispatcher);
                    await Task.Run(() => Timed(t, () => ScreenshotCapture.CaptureHwnd(hwnd, false, null, t, flags, encode)));
                    pingMax = pinger.Stop();
                }
                else
                {
                    Timed(t, () => ScreenshotCapture.CaptureHwnd(hwnd, false, null, t, flags, encode));
                }
            }
            catch (Exception ex)
            {
                error = $"{ex.GetType().Name}: {ex.Message}";
                t.Outcome = "error:" + ex.GetType().Name;
            }
            results.Add(new Sample(variant, i, t, pingMax, error));
            // Same pacing as the tool's throttle, and lets the UI thread render between captures.
            await Task.Delay(100);
        }
        return results;
    }

    private static void Timed(ScreenshotTimings t, Action capture)
    {
        long start = Stopwatch.GetTimestamp();
        capture();
        t.TotalMs = t.UiMs = ScreenshotTimings.Ms(start, Stopwatch.GetTimestamp());
    }

    /// <summary>
    /// Share of a 64×64 sample grid that differs from the top-left pixel: near 0% means a blank
    /// or black image.
    /// </summary>
    private static string DescribePng(byte[] png)
    {
        try
        {
            using var bmp = new Bitmap(new MemoryStream(png));
            var reference = bmp.GetPixel(0, 0);
            int differing = 0, total = 0;
            for (int y = 0; y < 64; y++)
            {
                for (int x = 0; x < 64; x++)
                {
                    total++;
                    if (bmp.GetPixel(x * (bmp.Width - 1) / 63, y * (bmp.Height - 1) / 63) != reference) differing++;
                }
            }
            return $"{100.0 * differing / total:0}% non-uniform ({bmp.Width}x{bmp.Height})";
        }
        catch (Exception ex)
        {
            return $"check failed: {ex.GetType().Name}";
        }
    }

    /// <summary>One more capture with the variant's flags, on a worker so the check itself never blocks the UI thread.</summary>
    private static async Task<string> DescribeDirectCaptureAsync(IntPtr hwnd, string variant)
    {
        try
        {
            uint flags = variant.EndsWith("flags0", StringComparison.Ordinal) ? 0u : ScreenshotCapture.PW_RENDERFULLCONTENT;
            var capture = await Task.Run(() => ScreenshotCapture.CaptureHwnd(hwnd, false, null, null, flags));
            return DescribePng(capture.Png);
        }
        catch (Exception ex)
        {
            return $"check failed: {ex.GetType().Name}";
        }
    }

    private static byte[]? TryReadPng(JsonElement response) =>
        response.TryGetProperty("result", out var r) && r.TryGetProperty("png", out var p) && p.GetString() is { Length: > 0 } b64
            ? Convert.FromBase64String(b64)
            : null;

    // -- reporting -------------------------------------------------------------------

    private static string Summarize(List<Sample> samples, Options opts)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"### Screenshot probe{(opts.Label.Length > 0 ? " " + opts.Label.TrimStart('-') : "")} (cpuBurn={opts.CpuBurn}, cpus={Environment.ProcessorCount})");
        sb.AppendLine();
        sb.AppendLine("| variant | n | errors | total p50 / p95 / p99 / max | queue p99 / max | printWindow p50 / p99 / max | encode p50 / p99 / max | printOk=false | uiPing max |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|---|");
        foreach (var group in samples.GroupBy(s => s.Variant))
        {
            var list = group.ToList();
            sb.Append("| ").Append(group.Key)
              .Append(" | ").Append(list.Count)
              .Append(" | ").Append(list.Count(s => s.Error is not null))
              .Append(" | ").Append(Pct(list, s => s.T.TotalMs, 50, 95, 99, 100))
              .Append(" | ").Append(Pct(list, s => s.T.QueueMs, 99, 100))
              .Append(" | ").Append(Pct(list, s => s.T.PrintWindowMs, 50, 99, 100))
              .Append(" | ").Append(Pct(list, s => s.T.EncodeMs, 50, 99, 100))
              .Append(" | ").Append(list.Count(s => !double.IsNaN(s.T.PrintWindowMs) && !s.T.PrintWindowOk))
              .Append(" | ").Append(Pct(list, s => s.UiPingMaxMs, 100))
              .AppendLine(" |");
        }
        var errors = samples.Where(s => s.Error is not null).Take(5).ToList();
        if (errors.Count > 0)
        {
            sb.AppendLine();
            foreach (var e in errors)
                sb.AppendLine($"- `{e.Variant}#{e.Iteration}`: {e.Error}");
        }
        return sb.ToString();
    }

    private static string Pct(List<Sample> list, Func<Sample, double> pick, params int[] percentiles)
    {
        var values = list.Select(pick).Where(v => !double.IsNaN(v)).OrderBy(v => v).ToArray();
        if (values.Length == 0) return "-";
        return string.Join(" / ", percentiles.Select(p =>
        {
            int rank = (int)Math.Ceiling(p / 100.0 * values.Length);
            return values[Math.Clamp(rank - 1, 0, values.Length - 1)].ToString("0", CultureInfo.InvariantCulture);
        }));
    }

    private static string ToCsv(List<Sample> samples)
    {
        var sb = new StringBuilder("variant,iteration,outcome,total,gate,throttle,queue,resolve,layout,rects,bitmap,printWindow,printOk,crop,encode,base64,ui,uiPingMax,error\n");
        foreach (var s in samples)
        {
            var t = s.T;
            sb.Append(s.Variant).Append(',').Append(s.Iteration).Append(',').Append(t.Outcome);
            foreach (var v in new[] { t.TotalMs, t.GateWaitMs, t.ThrottleMs, t.QueueMs, t.ResolveMs, t.LayoutMs, t.RectsMs, t.BitmapMs, t.PrintWindowMs })
                sb.Append(',').Append(F(v));
            sb.Append(',').Append(t.PrintWindowOk ? "true" : "false");
            foreach (var v in new[] { t.CropMs, t.EncodeMs, t.Base64Ms, t.UiMs, s.UiPingMaxMs })
                sb.Append(',').Append(F(v));
            sb.Append(',').Append(s.Error?.Replace(',', ';').ReplaceLineEndings(" ") ?? "").Append('\n');
        }
        return sb.ToString();

        static string F(double v) => double.IsNaN(v) ? "" : v.ToString("0.00", CultureInfo.InvariantCulture);
    }

    // -- helpers -------------------------------------------------------------------

    private static UIElement BuildContent()
    {
        // Enough of a tree that a capture has real content to render: text, buttons and a list.
        var panel = new StackPanel { Spacing = 4, Padding = new Thickness(16) };
        panel.Children.Add(new TextBlock { Text = "Reactor screenshot probe", FontSize = 24 });
        for (int i = 0; i < 6; i++)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            row.Children.Add(new Button { Content = $"Button {i}" });
            row.Children.Add(new TextBox { Text = $"Text box {i}", Width = 200 });
            row.Children.Add(new CheckBox { Content = $"Check {i}", IsChecked = i % 2 == 0 });
            panel.Children.Add(row);
        }
        var list = new ListView { Height = 260 };
        for (int i = 0; i < 100; i++) list.Items.Add($"List item {i}");
        panel.Children.Add(list);
        return new ScrollViewer { Content = panel };
    }

    private static Options Parse(string[] args)
    {
        var o = new Options();
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--iterations": o.Iterations = ReadInt(args, ref i, "--iterations", min: 1); break;
                case "--cpu-burn": o.CpuBurn = ReadInt(args, ref i, "--cpu-burn", min: 0); break;
                case "--out" when i + 1 < args.Length: o.OutDir = args[++i]; break;
                case "--label" when i + 1 < args.Length:
                    var label = args[++i];
                    // Part of the output file names, so it must not carry a path.
                    if (label.Length == 0 || label.IndexOfAny(global::System.IO.Path.GetInvalidFileNameChars()) >= 0)
                    {
                        Console.Error.WriteLine($"{Flag}: --label must be a plain file-name fragment.");
                        Environment.Exit(2);
                    }
                    o.Label = "-" + label;
                    break;
                case "--variants" when i + 1 < args.Length:
                    var requested = args[++i].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                    var unknown = requested.Except(AllVariants).ToArray();
                    if (unknown.Length > 0)
                    {
                        Console.Error.WriteLine($"{Flag}: unknown variant(s) {string.Join(", ", unknown)}; known: {string.Join(", ", AllVariants)}");
                        Environment.Exit(2);
                    }
                    o.Variants = requested;
                    break;
            }
        }
        return o;
    }

    private static int ReadInt(string[] args, ref int i, string name, int min)
    {
        if (i + 1 < args.Length && int.TryParse(args[++i], out var value) && value >= min)
            return value;
        Console.Error.WriteLine($"{Flag}: {name} needs an integer >= {min}.");
        Environment.Exit(2);
        return 0;
    }

    /// <summary>Pings the UI thread every 5 ms from a worker and records the longest wait.</summary>
    private sealed class UiPinger : IDisposable
    {
        private readonly DispatcherQueue _dispatcher;
        private readonly Thread _thread;
        private volatile bool _stop;
        private double _maxMs;

        private UiPinger(DispatcherQueue dispatcher)
        {
            _dispatcher = dispatcher;
            _thread = new Thread(Loop) { IsBackground = true, Name = "ScreenshotProbe.UiPinger" };
        }

        public static UiPinger Start(DispatcherQueue dispatcher)
        {
            var p = new UiPinger(dispatcher);
            p._thread.Start();
            return p;
        }

        private void Loop()
        {
            while (!_stop)
            {
                // One completion per ping, nothing to dispose: a ping still queued when Stop()
                // returns completes a source nobody waits on any more.
                var ran = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                long start = Stopwatch.GetTimestamp();
                if (!_dispatcher.TryEnqueue(DispatcherQueuePriority.High, () => ran.TrySetResult())) return;
                // The UI thread is awaiting the capture, so a long wait here means the
                // capture's PrintWindow was serviced on it.
                while (!ran.Task.Wait(5))
                {
                    if (_stop) break;
                }
                var ms = ScreenshotTimings.Ms(start, Stopwatch.GetTimestamp());
                if (ms > _maxMs) _maxMs = ms;
                Thread.Sleep(5);
            }
        }

        public double Stop()
        {
            _stop = true;
            _thread.Join();
            return _maxMs;
        }

        public void Dispose()
        {
            if (!_stop) Stop();
        }
    }

    private sealed class CpuBurn : IDisposable
    {
        private volatile bool _stop;

        public static CpuBurn Start(int threads)
        {
            var burn = new CpuBurn();
            for (int i = 0; i < threads; i++)
            {
                new Thread(() =>
                {
                    double x = 1;
                    while (!burn._stop) x = Math.Sqrt(x + 1);
                    GC.KeepAlive(x);
                })
                { IsBackground = true, Name = $"ScreenshotProbe.CpuBurn{i}" }.Start();
            }
            return burn;
        }

        public void Dispose() => _stop = true;
    }

    private static void Terminate(int exitCode)
    {
        try { Console.Out.Flush(); } catch (IOException) { /* Best effort: the process ends next either way. */ }
        try { Console.Error.Flush(); } catch (IOException) { /* Best effort: the process ends next either way. */ }
        // Teardown-free exit, as the selftest runner does (issue #680).
        TerminateProcess(-1, unchecked((uint)exitCode));
        Environment.Exit(exitCode);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TerminateProcess(nint hProcess, uint uExitCode);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);
}
