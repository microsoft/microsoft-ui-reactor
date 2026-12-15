using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;

namespace Microsoft.UI.Reactor.Cli.Docs;

/// <summary>
/// Captures screenshots of a running Reactor doc app with the winapp UI Automation library.
/// Launches the app with <c>--devtools run --vscode</c> so the in-app preview host can switch
/// between the manifest's components (<c>POST /preview</c>), waits for the startup delay,
/// then captures the window's client area with Windows Graphics Capture
/// (<see cref="WinAppCapture"/>).
/// </summary>
internal static class ScreenshotCapture
{
    /// <summary>
    /// Outcome of one topic's capture pass. <see cref="Failed"/> counts
    /// screenshots that were requested but produced no written file — the
    /// caller turns a non-zero count into a compile error rather than letting
    /// a silent mass-failure look like a clean run.
    /// </summary>
    internal sealed record CaptureResult(int Written, int Failed)
    {
        public int Requested => Written + Failed;
    }

    /// <summary>
    /// Processes a captured frame and writes it to <paramref name="outputPath"/>.
    /// </summary>
    /// <remarks>
    /// The ordering here is the fix for issue #989 and is load-bearing:
    /// <see cref="ImageProcessor"/> throws <see cref="BlankFrameException"/> for a
    /// contentless frame <em>before</em> this method touches the filesystem, so a
    /// doc app that never painted can no longer replace a good committed
    /// screenshot with a solid-white stub. Any refactor that opens the output
    /// file first — or that catches the exception in here and writes anyway —
    /// reintroduces the bug, which is why this seam is tested directly rather
    /// than only through the (desktop-bound) capture loop.
    /// </remarks>
    /// <exception cref="BlankFrameException">
    /// The frame has no visible content. Nothing is written; the existing file,
    /// if any, is left exactly as it was.
    /// </exception>
    internal static void ProcessAndWrite(byte[] frameBytes, string outputPath, ScreenshotConfig screenshot)
    {        var isThumb = string.Equals(screenshot.Kind, "catalog-thumb", StringComparison.OrdinalIgnoreCase);        var processed = isThumb
            ? ImageProcessor.ProcessThumb(frameBytes, screenshot.ThumbWidth, screenshot.ThumbHeight)
            : ImageProcessor.Process(frameBytes, ImageProcessor.ParseCropMode(screenshot.Crop));

        // Write to a sibling temp file and move it into place, rather than
        // File.WriteAllBytes straight onto the destination.
        //
        // WriteAllBytes opens the destination with truncation, so a fault
        // *during* the write (disk full, a transient IO error, an antivirus
        // lock) leaves the committed screenshot destroyed and partially
        // rewritten — and the caller then reports a failed capture, which this
        // command advertises as leaving the existing file untouched. That
        // contradiction is the exact failure this whole change exists to
        // prevent, reached by a different door: a guard that refuses to write a
        // bad frame is worth little if the write itself can shred a good file.
        //
        // The temp file is a sibling so the move stays within one volume and is
        // a rename rather than a copy; a mid-write fault now destroys only the
        // temp, and the destination is either fully old or fully new.
        var dir = Path.GetDirectoryName(outputPath)!;
        var temp = Path.Join(dir, $".{Path.GetFileName(outputPath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllBytes(temp, processed);
            File.Move(temp, outputPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
            {
                try { File.Delete(temp); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // A leaked temp is untidy, not harmful, and must never mask
                    // the write fault that put us here.
                }
            }
        }
    }

    public static async Task<CaptureResult> CaptureAsync(
        string appDir,
        string topicId,
        DocManifest manifest,
        string outputImagesDir,
        IReadOnlySet<string>? screenshotFilter = null)
    {
        var screenshots = manifest.Screenshots
            .Where(s => screenshotFilter is null || screenshotFilter.Contains($"{topicId}/{s.Id}"))
            .ToList();

        if (screenshots.Count == 0)
        {
            Console.WriteLine("    No matching screenshots.");
            return new CaptureResult(0, 0);
        }

        var csprojFiles = Directory.GetFiles(appDir, "*.csproj");
        if (csprojFiles.Length == 0)
        {
            Console.Error.WriteLine($"    ✗ No .csproj found in {appDir}");
            return new CaptureResult(0, screenshots.Count);
        }

        var windowCapture = WinAppCapture.CreateWindowCapture();
        if (!windowCapture.IsFrameCaptureSupported)
        {
            Console.Error.WriteLine($"    ✗ {WinAppCapture.GraphicsCaptureUnavailable}");
            return new CaptureResult(0, screenshots.Count);
        }

        var csproj = csprojFiles[0];
        Console.WriteLine($"    Launching {Path.GetFileName(csproj)} for capture...");

        // WindowsAppSDK self-contained run requires an explicit architecture;
        // match the host so dotnet run picks up the matching build output.
        var platform = System.Runtime.InteropServices.RuntimeInformation.OSArchitecture switch
        {
            System.Runtime.InteropServices.Architecture.Arm64 => "ARM64",
            _ => "x64",
        };

        var psi = new ProcessStartInfo
        {
            FileName = "dotnet",
            Arguments = BuildPreviewArguments(
                csproj, platform, manifest.App.Width, manifest.App.Height,
                Environment.GetEnvironmentVariable(CaptureOriginEnvVar)),
            RedirectStandardOutput = true,
            RedirectStandardError = false,
            UseShellExecute = false,
            CreateNoWindow = false,
        };

        using var process = Process.Start(psi);
        if (process == null)
        {
            Console.Error.WriteLine("    ✗ Failed to start process");
            return new CaptureResult(0, screenshots.Count);
        }

        int written = 0, failed = 0;
        try
        {
            var (port, token) = await WaitForCaptureHandshake(process, TimeSpan.FromSeconds(30));
            if (port < 0 || token is null)
            {
                Console.Error.WriteLine("    ✗ Timed out waiting for capture port");
                return new CaptureResult(0, screenshots.Count);
            }

            Console.WriteLine($"    Capture server on port {port}");

            var delay = manifest.App.StartupDelay;
            Console.WriteLine($"    Waiting {delay}ms for app startup...");
            await Task.Delay(delay);

            // The app is a child of `dotnet run`, so its window is found by owning process.
            var hwnd = await WinAppCapture.WaitForAppWindowAsync(process.Id, TimeSpan.FromSeconds(10));
            if (hwnd == IntPtr.Zero)
            {
                Console.Error.WriteLine("    ✗ The doc app's window did not appear");
                return new CaptureResult(0, screenshots.Count);
            }

            // The file-level guard below decides whether a screenshot lands
            // inside topicDir — but that is only meaningful if topicDir is
            // itself inside outputImagesDir, and this line is what establishes
            // it. With Path.Combine a rooted topicId would relocate topicDir,
            // and the file guard would then compare an escaped path against an
            // escaped root and pass: the guard would run, be correct, and
            // answer the wrong question.
            //
            // Today topicId comes from Path.GetFileName over a directory
            // enumeration (CompileCommand.DiscoverApps), so it can be neither
            // rooted nor a traversal and this changes nothing at runtime. That
            // safety is a property of a function three call levels away, which
            // is exactly the coupling that holds until someone changes the other
            // end. Resolving it here costs one call and removes the dependency.
            // One asymmetry is worth stating here because it surprises: a rooted
            // segment is *contained* rather than rejected — Join keeps the base,
            // so there is nothing left to reject. Which inputs the helper
            // refuses is deliberately not enumerated here; that list lives with
            // DocPaths.ResolveContained and has already grown once since this
            // comment was written.
            var topicDir = DocPaths.ResolveContained(outputImagesDir, topicId, $"Topic id '{topicId}'");
            Directory.CreateDirectory(topicDir);

            using var http = new HttpClient();
            // SECURITY (TASK-018): the capture server requires a per-launch
            // bearer token on every request. We read it from the app's stdout
            // alongside CAPTURE_PORT.
            http.DefaultRequestHeaders.Authorization =
                new global::System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);

            foreach (var screenshot in screenshots)
            {
                Console.Write($"    Capturing {screenshot.Id}...");
                string? outputPath = null;
                try
                {
                    // Switch to the target component if specified
                    if (!string.IsNullOrEmpty(screenshot.Component))
                    {
                        var switchStatus = await SwitchComponent(
                            http, port, screenshot.Component, ComponentSwitchTimeout);
                        if ((int)switchStatus is < 200 or > 299)
                        {
                            ReportCaptureFailure(screenshot.Id,
                                $"Failed to switch to component '{screenshot.Component}' ({switchStatus})");
                            failed++;
                            continue;
                        }
                        // Wait for the switch to actually render (the request only queues
                        // it). Until it has, the window may still show the outgoing
                        // component, so a switch that doesn't render in time is refused
                        // without capturing: a later status read could already be clean.
                        var switchRefusal = await WaitForSwitchRendered(http, port, SwitchRenderTimeout);
                        if (switchRefusal is not null)
                        {
                            ReportCaptureFailure(screenshot.Id, switchRefusal);
                            failed++;
                            continue;
                        }
                        // Let the switch, layout and any entrance transition settle. Same
                        // settle time the old frame-timer capture used.
                        await Task.Delay(1000);
                    }

                    // A cold window's first frame is often still blank; keep capturing
                    // until one has content or the deadline expires (issue #989).
                    var frameBytes = await WinAppCapture.CaptureUntilContent(
                        ct => WinAppCapture.CaptureClientAreaAsync(windowCapture, hwnd, ct),
                        TimeSpan.FromSeconds(5));
                    if (frameBytes.Length == 0)
                    {
                        ReportCaptureFailure(screenshot.Id, "no frame produced within deadline");
                        failed++;
                        continue;
                    }

                    // Asked after the frame is taken, so an error raised any time up to the
                    // capture is seen. The frame guards only ask whether something painted,
                    // and Reactor's error panel paints plenty.
                    var refusal = await CheckRenderError(http, port, screenshot.Component, ComponentSwitchTimeout);
                    if (refusal is not null)
                    {
                        ReportCaptureFailure(screenshot.Id, refusal);
                        failed++;
                        continue;
                    }
                    // Catalog-thumb captures land at `<id>-thumb.<format>` so the
                    // controls-catalog index can refer to them without colliding with
                    // a full-size screenshot of the same id (spec 041 §6.3 + §12 Q7).
                    var isThumb = string.Equals(screenshot.Kind, "catalog-thumb", StringComparison.OrdinalIgnoreCase);
                    var fileBase = ImageProcessor.ThumbAwareFileBase(screenshot.Id, isThumb);
                    // A manifest-authored id reaches the filesystem here, so the
                    // join and the containment test must happen together — see
                    // DocPaths.ResolveContained for why either alone is
                    // defeatable.
                    outputPath = DocPaths.ResolveContained(
                        topicDir, $"{fileBase}.{screenshot.Format}", $"Screenshot id '{screenshot.Id}'");
                    ProcessAndWrite(frameBytes, outputPath, screenshot);
                    written++;
                    Console.WriteLine(" ✓");
                }
                catch (BlankFrameException ex)
                {
                    var existing = outputPath is not null && File.Exists(outputPath)
                        ? " — existing screenshot left untouched"
                        : "";
                    ReportCaptureFailure(screenshot.Id, $"{ex.Message}{existing}");
                    failed++;
                }
                catch (Exception ex) when (ex is HttpRequestException or IOException
                                             or InvalidOperationException or ArgumentException
                                             or TaskCanceledException or OutOfMemoryException
                                             or UnauthorizedAccessException
                                             or global::System.Runtime.InteropServices.ExternalException)
                {
                    // ArgumentException covers a malformed manifest (unknown
                    // crop mode) and a frame the processor rejects (non-image
                    // bytes, over the size/dimension cap). Those used to escape
                    // CaptureAsync entirely, aborting the pass mid-topic and
                    // leaving the remaining screenshots uncounted.
                    //
                    // ExternalException/OutOfMemoryException are the other two
                    // faces GDI+ shows for a corrupt frame — Bitmap.Save and the
                    // Graphics operations in ProcessAndWrite raise them, and the
                    // OOM one carries no memory-pressure meaning. Without them
                    // the Written/Failed contract this method now advertises
                    // would silently not hold for exactly the malformed input
                    // this PR exists to handle.
                    //
                    // UnauthorizedAccessException is the shape a blocked
                    // *replace* takes: ProcessAndWrite moves a temp file onto
                    // the destination, and File.Move raises it (not IOException)
                    // when the destination is locked or read-only. Omitting it
                    // would let one undeletable file abort the whole capture
                    // pass — which is the same silent-mass-failure shape the
                    // Written/Failed counters exist to prevent.
                    ReportCaptureFailure(screenshot.Id, ex.ToString());
                    failed++;
                }
            }

            return new CaptureResult(written, failed);
        }
        finally
        {
            await TerminateProcessTree(process);
        }
    }

    /// <summary>
    /// Best-effort teardown of the capture host and its children. Never throws.
    /// </summary>
    /// <remarks>
    /// Extracted from the <c>finally</c> it used to live in so the policy is
    /// reachable from a test rather than reimplemented by one — the exception
    /// filter below is the whole behaviour, and a filter that no test exercises
    /// is indistinguishable from a bare catch until the day it matters.
    /// </remarks>
    internal static async Task TerminateProcessTree(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync();
            }
        }
        // Teardown. The first arm is the only catch in this file that
        // discards what it caught: the goal is "this process is not running",
        // and every exception it admits means that already holds. HasExited
        // can report false and the process can exit before Kill lands — the
        // window is real and unavoidable, since the check and the kill cannot
        // be atomic — and Kill on an already-reaped tree raises rather than
        // no-oping.
        //
        // Filtered rather than bare for the reason this PR exists. A bare
        // catch here also swallows a NullReferenceException from a disposed
        // handle, or a TypeLoadException, and reports the same nothing for
        // both: a race that is expected and a bug that is not. The filter is
        // what keeps "the process is gone" from standing in for "something
        // unexamined went wrong during teardown".
        //
        // The expected races stay off stdout/stderr because they are
        // unactionable and would otherwise be the last word printed on a
        // successful capture pass. A failure that matters has already gone
        // through ReportCaptureFailure. Trace rather than nothing, so the
        // absorbed exception is still inspectable under a listener or a
        // debugger: the arm is silent on the user's streams, not blind.
        catch (Exception ex) when (ex is InvalidOperationException
                                      or Win32Exception
                                      or NotSupportedException)
        {
            Trace.WriteLine(
                $"capture teardown race absorbed: {ex.GetType().Name}: {ex.Message}");
        }
        catch (Exception ex)
        {
            // Anything else is unexamined, so it is reported — but not
            // rethrown. This runs in a finally after the result is computed,
            // so throwing here would replace a completed pass (every file
            // written, every failure counted) with a teardown error, losing
            // the counters that are the whole point of the return value.
            // Silence and a throw are both wrong for the same reason: one
            // hides the surprise, the other hides the result. Reporting
            // keeps both.
            //
            // Deliberately generic, and it must stay that way. This arm's
            // subject is the exception nobody anticipated — if it could be
            // enumerated it would belong in the filter above. An enumeration
            // is not exhaustive by construction, and the requirement here is
            // exhaustiveness: an admitted type is reported, an unlisted one
            // escapes a finally and destroys a completed pass. Measured
            // against the two types a review suggested in its place:
            // ObjectDisposedException derives from InvalidOperationException,
            // so it never reaches this arm at all — the filter above already
            // absorbs it; and SystemException excludes AggregateException,
            // whose base is Exception, so the await paths above could still
            // throw straight through. One suggestion was unreachable, the
            // other reopened the hole.
            Console.Error.WriteLine(
                $"    ⚠ capture teardown: {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>
    /// Reports a per-screenshot capture failure so that <em>each stream is
    /// independently readable</em>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The progress line <c>"    Capturing &lt;id&gt;..."</c> is written to stdout
    /// without a newline, and the success path completes it with <c>" ✓"</c> on the
    /// same stream. Every failure path used to complete it with <c>" ✗ ..."</c> on
    /// <em>stderr</em> — formatted as a continuation of a line living on a different
    /// stream. That is only legible when the two are interleaved into one console,
    /// which is not how CI captures them and not what a pipe does.
    /// </para>
    /// <para>
    /// Read separately it failed in both directions: stdout showed a
    /// <c>Capturing &lt;id&gt;...</c> that never resolved, with the next screenshot's
    /// text appended to the same visual line; and stderr showed a bare
    /// <c>✗ no frame produced within deadline</c> carrying <strong>no id at
    /// all</strong>, because the id only ever went to stdout. A capture diagnostic
    /// that cannot name which screenshot it is about is the silent-failure shape
    /// issue #989 exists to remove — so this terminates the stdout line and repeats
    /// the id on stderr rather than relying on the reader to splice the streams.
    /// </para>
    /// </remarks>
    internal static void ReportCaptureFailure(string id, string detail)
    {
        Console.WriteLine(" ✗");
        Console.Error.WriteLine($"    ✗ {id}: {detail}");
    }

    /// <summary>
    /// How long a component switch may take before it is abandoned.
    /// </summary>
    /// <remarks>
    /// A loopback POST that a healthy server answers in milliseconds. The value
    /// exists to bound the unhealthy case, so it is deliberately far below
    /// <see cref="HttpClient"/>'s 100-second default rather than tuned to the
    /// happy path.
    /// </remarks>
    private static readonly TimeSpan ComponentSwitchTimeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Asks the capture server to render <paramref name="component"/> and returns
    /// the status it answered with.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The request carries a token cancelled after <paramref name="timeout"/> for
    /// the same reason <see cref="WinAppCapture.CaptureUntilContent"/> bounds each attempt: an unbounded
    /// <see cref="HttpClient"/> call falls back to a 100-second default, and this
    /// one runs <em>once per screenshot</em>. A server that accepts the connection
    /// and never answers would spend that default on every entry in the manifest,
    /// turning a broken preview into a capture pass that looks like it is working
    /// for hours instead of failing in seconds.
    /// </para>
    /// <para>
    /// Cancellation surfaces as <see cref="TaskCanceledException"/>, which the
    /// per-screenshot handler in <c>CaptureAsync</c> already counts as a failure —
    /// so bounding the wait changes when that path is reached, not whether the
    /// Written/Failed contract holds.
    /// </para>
    /// </remarks>
    internal static async Task<global::System.Net.HttpStatusCode> SwitchComponent(
        HttpClient http, int port, string component, TimeSpan timeout)
    {
        var json = BuildComponentSwitchPayload(component);
        using var content = new StringContent(json, global::System.Text.Encoding.UTF8, "application/json");
        using var cts = new CancellationTokenSource(timeout);
        using var resp = await http.PostAsync(PreviewUrl(port), content, cts.Token);
        return resp.StatusCode;
    }

    /// <summary>
    /// Base address of the capture server, as an IP literal rather than a name.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>PreviewCaptureServer</c> binds <c>http://127.0.0.1:{port}/</c> — IPv4
    /// only. Asking for <c>localhost</c> instead made every request depend on
    /// how that name resolves: where it yields <c>::1</c> first and the IPv6
    /// connect stalls rather than being refused, each attempt burns the TCP
    /// connect timeout before falling back to IPv4.
    /// </para>
    /// <para>
    /// That was survivable only by accident. <see cref="HttpClient"/>'s 100-second
    /// default timeout was long enough to absorb the stall, so the mismatch was
    /// invisible until requests were bounded by a short deadline —
    /// at which point every request is cancelled during the doomed IPv6 attempt. The deadline did not cause that; it revealed
    /// it, and the same machine would have failed every real capture.
    /// </para>
    /// <para>
    /// Using the literal removes name resolution from the path entirely. It is
    /// also what the server's own Host-header check accepts.
    /// </para>
    /// </remarks>
    internal const string CaptureHost = "127.0.0.1";

    /// <summary>
    /// Environment variable naming the virtual-desktop origin, as <c>"X,Y"</c>, that
    /// capture windows should open at. Unset means "let the OS place the window",
    /// which is correct whenever the primary display already sits at the repo's
    /// documented capture scale.
    /// </summary>
    internal const string CaptureOriginEnvVar = "REACTOR_DOCS_CAPTURE_ORIGIN";

    /// <summary>
    /// Translates <see cref="CaptureOriginEnvVar"/> into <c>--x</c>/<c>--y</c> arguments,
    /// or an empty string when unset or unparseable.
    /// </summary>
    /// <remarks>
    /// Coordinates may be zero or negative — a monitor left of or above the primary has a
    /// negative origin — so this validates that both parts are finite numbers within the
    /// range a window position can actually represent. An oversized-but-finite value is
    /// rejected for the same reason the CLI parser rejects it: the downstream
    /// DIP→physical conversion overflows and the window lands off-screen.
    /// Malformed input degrades to OS placement rather than throwing: a mistyped
    /// environment variable should not abort a 200-screenshot run, and the resulting
    /// images differ visibly in scale if the origin silently failed to apply.
    /// </remarks>
    internal static string BuildCaptureOriginArgs(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;

        var parts = raw.Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length != 2) return string.Empty;
        if (!TryParseCoordinate(parts[0], out var x) || !TryParseCoordinate(parts[1], out var y))
            return string.Empty;

        return $" --x {x.ToString(CultureInfo.InvariantCulture)} --y {y.ToString(CultureInfo.InvariantCulture)}";
    }

    /// <summary>
    /// Mirrors the CLI parser's coordinate rule: finite, and small enough that the
    /// DIP→physical conversion at placement time cannot overflow.
    /// </summary>
    private static bool TryParseCoordinate(string raw, out double value)
    {
        if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out value))
            return false;
        if (!double.IsFinite(value) || Math.Abs(value) > MaxWindowCoordinateDip)
        {
            value = 0;
            return false;
        }
        return true;
    }

    /// <summary>
    /// Matches <c>DevtoolsCliParser</c>'s bound; see the constant there for the
    /// overflow this prevents. Duplicated rather than shared because
    /// <c>Reactor.Cli</c> does not reference the parser's internals.
    /// </summary>
    private const double MaxWindowCoordinateDip = 65_536;

    /// <summary>
    /// Assembles the full <c>dotnet run</c> command line for a doc app's capture process.
    /// </summary>
    /// <remarks>
    /// Extracted from <c>CaptureAsync</c> so the manifest-to-devtools size handoff is
    /// testable. That handoff is the single carrier of every doc screenshot's dimensions —
    /// the doc apps themselves no longer declare a size — so dropping
    /// <c>--width</c>/<c>--height</c> here would silently resize every image in the repo
    /// with nothing failing. Keep the assertion on this seam, not just on the pieces.
    /// <para>Widths and heights are formatted invariantly because they are machine-facing
    /// switches: a comma-decimal locale would otherwise emit <c>600,5</c>, which the
    /// receiving parser rejects.</para>
    /// </remarks>
    internal static string BuildPreviewArguments(
        string csproj,
        string platform,
        int width,
        int height,
        string? captureOrigin)
    {
        var sizeArgs =
            $" --width {width.ToString(CultureInfo.InvariantCulture)}" +
            $" --height {height.ToString(CultureInfo.InvariantCulture)}";

        return $"run --project \"{csproj}\" -p:Platform={platform} -- --devtools run --vscode --fps 5"
             + sizeArgs
             + BuildCaptureOriginArgs(captureOrigin);
    }

    internal static string PreviewUrl(int port) => $"http://{CaptureHost}:{port}/preview";

    internal static string StatusUrl(int port) => $"http://{CaptureHost}:{port}/status";

    /// <summary>Diagnostic code for a capture refused because the app showed a render error.</summary>
    internal const string RenderErrorDiagnosticCode = "REACTOR_DOC_SHOT_003";

    /// <summary>
    /// Prefix of the <c>renderError</c> the preview host reports while a component switch has
    /// not rendered yet (<c>PreviewRenderErrorRecorder.PendingDescription</c>).
    /// </summary>
    internal const string PendingRenderErrorPrefix = "Pending:";

    /// <summary>How long a component switch may take to render before capture goes ahead.</summary>
    private static readonly TimeSpan SwitchRenderTimeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Polls <c>/status</c> until the last component switch is no longer pending. Returns
    /// <c>null</c> once it isn't, otherwise the <see cref="RenderErrorDiagnosticCode"/> failure
    /// to report: the switch was still pending at <paramref name="timeout"/>, or the status
    /// could not be read. The caller must not capture in that case.
    /// </summary>
    /// <param name="time">
    /// Clock for the <paramref name="timeout"/> budget and the delay between polls;
    /// <see cref="TimeProvider.System"/> when null. A test seam: it decides how many polls fit
    /// before the timeout. Each status read is still bounded in real time.
    /// </param>
    internal static async Task<string?> WaitForSwitchRendered(
        HttpClient http, int port, TimeSpan timeout, TimeSpan? pollInterval = null, TimeProvider? time = null)
    {
        time ??= TimeProvider.System;
        var deadline = time.GetUtcNow() + timeout;
        var interval = pollInterval ?? TimeSpan.FromMilliseconds(100);
        while (true)
        {
            var remaining = deadline - time.GetUtcNow();
            if (remaining <= TimeSpan.Zero)
            {
                return $"{RenderErrorDiagnosticCode}: the component switch did not render within " +
                       $"{timeout.TotalSeconds:0.#} s, so the window may still show the previous component. " +
                       "Nothing was captured.";
            }
            try
            {
                var renderError = await ReadRenderError(http, port, remaining < ComponentSwitchTimeout ? remaining : ComponentSwitchTimeout);
                if (renderError is null || !renderError.StartsWith(PendingRenderErrorPrefix, StringComparison.Ordinal))
                    return null;
            }
            catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException
                                          or global::System.Text.Json.JsonException or TaskCanceledException)
            {
                return $"{RenderErrorDiagnosticCode}: could not check that the component switch rendered " +
                       $"({ex.Message}). Nothing was captured.";
            }
            await Task.Delay(interval, time);
        }
    }

    /// <summary>
    /// Asks the preview host whether the frame just captured can be trusted. Returns <c>null</c>
    /// when the requested component rendered cleanly, otherwise the
    /// <see cref="RenderErrorDiagnosticCode"/> failure to report. Fails closed: a status that
    /// cannot be read, or that does not report <c>renderError</c>, refuses the frame too.
    /// </summary>
    internal static async Task<string?> CheckRenderError(HttpClient http, int port, string? component, TimeSpan timeout)
    {
        string? renderError;
        try
        {
            renderError = await ReadRenderError(http, port, timeout);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException
                                      or global::System.Text.Json.JsonException or TaskCanceledException)
        {
            return $"{RenderErrorDiagnosticCode}: could not check the frame for a render error ({ex.Message}). " +
                   "Nothing was written.";
        }
        return renderError is null ? null : DescribeRenderErrorFailure(component, renderError);
    }

    /// <summary>
    /// Reads <c>renderError</c> from the preview host's <c>/status</c>: its description of the
    /// render error shown since the last component switch, or <c>null</c> when none was.
    /// </summary>
    internal static async Task<string?> ReadRenderError(HttpClient http, int port, TimeSpan timeout)
    {
        using var cts = new CancellationTokenSource(timeout);
        using var resp = await http.GetAsync(StatusUrl(port), cts.Token);
        resp.EnsureSuccessStatusCode();
        return ParseRenderError(await resp.Content.ReadAsStringAsync(cts.Token));
    }

    /// <summary>
    /// Reads <c>renderError</c> from a <c>/status</c> body.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The body is not a JSON object, has no <c>renderError</c> property, or it is not a
    /// string. A host that does not report render errors cannot vouch for the frame.
    /// </exception>
    internal static string? ParseRenderError(string statusJson)
    {
        var node = JsonNode.Parse(statusJson) as JsonObject
            ?? throw new InvalidOperationException("preview /status did not return a JSON object");
        if (!node.TryGetPropertyValue("renderError", out var value))
        {
            throw new InvalidOperationException(
                "preview /status does not report 'renderError'; rebuild the doc app against the current Reactor.Devtools");
        }
        if (value is null) return null;
        if (value is JsonValue v && v.TryGetValue<string>(out var text)) return text;
        throw new InvalidOperationException("preview /status reported a 'renderError' that is not a string");
    }

    internal static string DescribeRenderErrorFailure(string? component, string renderError)
    {
        var target = string.IsNullOrEmpty(component) ? "its root component" : $"'{component}'";
        var message = $"{RenderErrorDiagnosticCode}: the app did not show {target} cleanly ({renderError}). Nothing was written.";
        // The likeliest cause of a null reference in a docs sample: a Component<TProps> named
        // in the manifest is previewed on its own, with null Props.
        if (renderError.Contains(nameof(NullReferenceException), StringComparison.Ordinal))
        {
            message += $" If {target} is a Component<TProps>, it has null Props when previewed on its own; " +
                       "point the manifest at a component that renders it with props.";
        }
        return message;
    }

    /// <summary>
    /// Builds the <c>/preview</c> component-switch body for
    /// <paramref name="component"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This was string interpolation — <c>$"{{\"component\":\"{component}\"}}"</c> —
    /// which makes a manifest-authored value part of the JSON *grammar* rather
    /// than one of its values. A quote in a component name produces a body the
    /// server rejects with 400, and that arm is at least loud: the caller counts
    /// a failure and moves on.
    /// </para>
    /// <para>
    /// The quiet arm is the one worth naming. A value shaped like
    /// <c>A", "component": "B</c> interpolates into <em>valid</em> JSON with a
    /// duplicate key, so the switch succeeds against a component the manifest
    /// did not name and the capture proceeds normally. What lands on disk is a
    /// real, painted screenshot of the wrong control — and every blank/uniform
    /// guard in this pipeline passes it, because they ask whether the frame was
    /// painted, never whether it is the frame that was requested. That is the
    /// one way left to silently overwrite a committed asset with a wrong image,
    /// which is the failure this whole change exists to remove.
    /// </para>
    /// <para>
    /// <see cref="JsonObject"/> rather than <c>JsonSerializer.Serialize</c>:
    /// the node API is reflection-free, so it needs no source-generated context
    /// to stay trim/AOT-clean, and it is what
    /// <c>PreviewCaptureServer.HandleSwitchComponent</c> already uses to build
    /// its side of the same exchange.
    /// </para>
    /// </remarks>
    internal static string BuildComponentSwitchPayload(string component) =>
        new JsonObject { ["component"] = component }.ToJsonString();

    /// <summary>
    /// Reads the app's stdout for the <c>CAPTURE_PORT=</c> and <c>CAPTURE_TOKEN=</c>
    /// handshake lines emitted by <see cref="Reactor.Hosting.PreviewCaptureServer.Start"/>.
    /// Both must arrive within <paramref name="timeout"/> for the capture client to
    /// authenticate. Returns <c>(-1, null)</c> on timeout.
    /// </summary>
    private static async Task<(int Port, string? Token)> WaitForCaptureHandshake(Process process, TimeSpan timeout)
    {
        using var cts = new CancellationTokenSource(timeout);
        int port = -1;
        string? token = null;
        try
        {
            while (!cts.Token.IsCancellationRequested && (port < 0 || token is null))
            {
                var line = await process.StandardOutput.ReadLineAsync(cts.Token);
                if (line == null) break;

                if (port < 0 && line.StartsWith("CAPTURE_PORT=") &&
                    int.TryParse(line.AsSpan("CAPTURE_PORT=".Length), out var parsed))
                {
                    port = parsed;
                }
                else if (token is null && line.StartsWith("CAPTURE_TOKEN="))
                {
                    token = line.Substring("CAPTURE_TOKEN=".Length);
                }
            }
        }
        // Expected: the handshake read is bounded by a timeout token. A cancel just
        // means the child never announced its port/token, which the `port >= 0 &&
        // token is not null` check below already treats as a failed handshake.
        catch (OperationCanceledException) { }

        if (port >= 0 && token is not null)
        {
            // Drain stdout in background to prevent buffer deadlock
            _ = Task.Run(async () =>
            {
                while (await process.StandardOutput.ReadLineAsync() != null) { }
            });
            return (port, token);
        }
        return (-1, null);
    }
}
