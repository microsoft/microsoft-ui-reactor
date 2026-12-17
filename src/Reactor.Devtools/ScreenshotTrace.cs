using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Microsoft.UI.Reactor.Hosting.Devtools;

/// <summary>
/// Per-stage timings of one <c>screenshot</c> request (issue #1769). Filled in by the tool
/// handler, the dispatcher callback and <see cref="ScreenshotCapture"/>; only allocated while
/// <see cref="ScreenshotTrace.Enabled"/>. Stage values are milliseconds; a stage the request never
/// reached stays <c>NaN</c>.
/// </summary>
internal sealed class ScreenshotTimings
{
    public long RequestStart;
    public long EnqueuedAt;

    public double GateWaitMs = double.NaN;
    public double ThrottleMs = double.NaN;
    public double QueueMs = double.NaN;
    public double ResolveMs = double.NaN;
    public double LayoutMs = double.NaN;
    public double RectsMs = double.NaN;
    public double BitmapMs = double.NaN;
    public double PrintWindowMs = double.NaN;
    public bool PrintWindowOk;
    public double CropMs = double.NaN;
    public double EncodeMs = double.NaN;
    public double Base64Ms = double.NaN;
    public double UiMs = double.NaN;
    public double TotalMs = double.NaN;
    public int Width;
    public int Height;

    /// <summary>Managed thread ids of the UI-thread half and of the PrintWindow call; 0 when not reached.</summary>
    public int UiThreadId;
    public int CaptureThreadId;

    /// <summary>Set once the UI-thread half starts running; false on a dispatcher timeout means the queue never reached it.</summary>
    public volatile bool UiStarted;

    /// <summary>
    /// <c>ok</c>, <c>timeout:dispatcher</c> (the UI-thread half didn't finish in time),
    /// <c>timeout:capture</c> (PrintWindow/encode didn't), <c>busy</c> (the deadline ran out
    /// waiting for another capture, possibly one that had already timed out), or
    /// <c>error:&lt;Type&gt;</c>.
    /// </summary>
    public string Outcome = "ok";

    public static double Ms(long from, long to) => (to - from) * 1000.0 / Stopwatch.Frequency;

    /// <summary>A copy, so a consumer isn't affected by a callback that is still running.</summary>
    public ScreenshotTimings Snapshot() => (ScreenshotTimings)MemberwiseClone();
}

/// <summary>
/// Opt-in stage tracing for the devtools <c>screenshot</c> tool. Set
/// <c>REACTOR_DEVTOOLS_TRACE_SCREENSHOT=1</c> to get one <c>[devtools:screenshot]</c> line on
/// stderr per request, which separates a busy dispatcher (<c>queue</c>) from a slow capture
/// (<c>printWindow</c>, <c>encode</c>). The <c>--screenshot-probe</c> host mode collects the same
/// records in-process through <see cref="Sink"/>.
/// </summary>
internal static class ScreenshotTrace
{
    internal const string EnvVar = "REACTOR_DEVTOOLS_TRACE_SCREENSHOT";
    internal const string Prefix = "[devtools:screenshot]";

    private static readonly bool s_envEnabled = Environment.GetEnvironmentVariable(EnvVar) == "1";
    private static Action<ScreenshotTimings>? s_sink;

    /// <summary>In-process consumer of every record, used by the screenshot probe.</summary>
    internal static Action<ScreenshotTimings>? Sink
    {
        get => Volatile.Read(ref s_sink);
        set => Volatile.Write(ref s_sink, value);
    }

    internal static bool Enabled => s_envEnabled || Sink is not null;

    internal static void Report(ScreenshotTimings t)
    {
        if (s_envEnabled)
        {
            try { Console.Error.WriteLine(Format(t)); }
            catch (IOException) { /* Tracing is best effort; a closed stderr must not fail the capture. */ }
        }
        Sink?.Invoke(t.Snapshot());
    }

    internal static string Format(ScreenshotTimings t)
    {
        var sb = new StringBuilder(Prefix);
        sb.Append(" outcome=").Append(t.Outcome);
        Append(sb, "total", t.TotalMs);
        Append(sb, "gate", t.GateWaitMs);
        Append(sb, "throttle", t.ThrottleMs);
        Append(sb, "queue", t.QueueMs);
        Append(sb, "resolve", t.ResolveMs);
        Append(sb, "layout", t.LayoutMs);
        Append(sb, "rects", t.RectsMs);
        Append(sb, "bitmap", t.BitmapMs);
        Append(sb, "printWindow", t.PrintWindowMs);
        if (!double.IsNaN(t.PrintWindowMs))
            sb.Append(" printOk=").Append(t.PrintWindowOk ? "true" : "false");
        Append(sb, "crop", t.CropMs);
        Append(sb, "encode", t.EncodeMs);
        Append(sb, "base64", t.Base64Ms);
        Append(sb, "ui", t.UiMs);
        sb.Append(" uiStarted=").Append(t.UiStarted ? "true" : "false");
        if (t.UiThreadId != 0 && t.CaptureThreadId != 0)
            sb.Append(" captureOnUiThread=").Append(t.UiThreadId == t.CaptureThreadId ? "true" : "false");
        if (t.Width > 0)
            sb.Append(" size=").Append(t.Width.ToString(CultureInfo.InvariantCulture))
              .Append('x').Append(t.Height.ToString(CultureInfo.InvariantCulture));
        return sb.ToString();
    }

    private static void Append(StringBuilder sb, string name, double ms)
    {
        if (double.IsNaN(ms)) return;
        sb.Append(' ').Append(name).Append('=').Append(ms.ToString("0.0", CultureInfo.InvariantCulture));
    }
}
