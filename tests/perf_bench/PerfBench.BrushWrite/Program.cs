// BrushWrite.Reactor — spec 067 §13 Q5 benchmark: does comparing brushes by value on the
// modifier apply side (not just in the shallow-skip gate) pay for its colour reads?
//
// Every cell is a TextBlock with a fluent .Foreground("<name>"), which allocates a fresh
// SolidColorBrush per render (BrushHelper.Parse). Each frame one update re-renders every cell
// with a forced non-skipped update (its text or AutomationId changes), so the apply arm runs:
//   --brush equal      the colour never changes: fresh-but-equal brushes (the case Q5 targets)
//   --brush different  every cell flips colour every update: fresh-and-different brushes
//   --brush mixed      half the cells keep their colour, half flip
//   --force text       the forcing change is the text (the TextBlock re-renders anyway)
//   --force id         the forcing change is AutomationId (no layout or render on its own)
//   --probe            count Foreground DP changes (RegisterPropertyChangedCallback) per update
//
// Updates are driven from CompositionTarget.Rendering, one per frame, and only after the
// previous update finished reconciling, so with enough cells the UI thread saturates and
// updates/sec measures the whole per-update UI-thread cost (reconcile + layout + render walk).
// Results go to --out as one JSON line.

using System.Diagnostics;
using System.Globalization;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using static Microsoft.UI.Reactor.Factories;
using WinUI = Microsoft.UI.Xaml.Controls;

var o = BenchOptions.Parse(args);
BrushWriteApp.Opts = o;
ReactorApp.Run<BrushWriteApp>("BrushWrite.Reactor", fullScreen: true);

sealed class BenchOptions
{
    public string Brush = "equal";
    public string Force = "text";
    public int Cells = 4800;
    public double Warmup = 3;
    public double Duration = 15;
    public bool Probe;
    public string Out = "brushwrite.jsonl";
    public string Label = "";

    public static BenchOptions Parse(string[] args)
    {
        var o = new BenchOptions();
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--brush": o.Brush = args[++i]; break;
                case "--force": o.Force = args[++i]; break;
                case "--cells": o.Cells = int.Parse(args[++i], CultureInfo.InvariantCulture); break;
                case "--warmup": o.Warmup = double.Parse(args[++i], CultureInfo.InvariantCulture); break;
                case "--duration": o.Duration = double.Parse(args[++i], CultureInfo.InvariantCulture); break;
                case "--probe": o.Probe = true; break;
                case "--out": o.Out = args[++i]; break;
                case "--label": o.Label = args[++i]; break;
                default: throw new ArgumentException($"unknown argument {args[i]}");
            }
        }
        if (o.Brush is not ("equal" or "different" or "mixed")) throw new ArgumentException("--brush equal|different|mixed");
        if (o.Force is not ("text" or "id")) throw new ArgumentException("--force text|id");
        return o;
    }
}

sealed class BrushWriteApp : Component
{
    public static BenchOptions Opts { get; set; } = new();

    private static long s_foregroundChanges;
    private static readonly Action<FrameworkElement> s_probe = fe =>
        fe.RegisterPropertyChangedCallback(WinUI.TextBlock.ForegroundProperty, (_, _) => s_foregroundChanges++);

    public override Element Render()
    {
        var o = Opts;
        var (tick, setTick) = UseState(0);
        var started = UseRef(false);
        if (!started.Current)
        {
            started.Current = true;
            Start(setTick);
        }

        int cols = (int)Math.Ceiling(Math.Sqrt(o.Cells * 4.0 / 3.0));
        int rows = (o.Cells + cols - 1) / cols;
        var cells = new Element[o.Cells];
        string id = tick.ToString(CultureInfo.InvariantCulture);
        for (int i = 0; i < o.Cells; i++)
        {
            bool flips = o.Brush == "different" || (o.Brush == "mixed" && (i & 1) == 1);
            string color = flips && (tick & 1) == 1 ? "Red" : "Green";
            string text = o.Force == "text" ? (i + tick).ToString(CultureInfo.InvariantCulture) : "8888";
            Element cell = TextBlock(text).FontSize(8).Foreground(color);
            if (o.Force == "id") cell = cell.AutomationId(id);
            if (o.Probe) cell = cell.OnMount(s_probe);
            cells[i] = cell.Grid(row: i / cols, column: i % cols);
        }
        return Grid(
            Enumerable.Range(0, cols).Select(_ => GridSize.Star()).ToArray(),
            Enumerable.Range(0, rows).Select(_ => GridSize.Star()).ToArray(),
            cells);
    }

    private static void Start(Action<int> setTick)
    {
        var o = Opts;
        var wall = Stopwatch.StartNew();
        int next = 0;
        bool pending = false, measuring = false, done = false;
        double measureStart = 0;
        int updates = 0;
        var diffMs = new List<double>();
        var treeMs = new List<double>();
        long changesAtStart = 0, allocAtStart = 0;
        int gen0AtStart = 0;

        ReactorApp.PrimaryWindow!.Host.OnRenderComplete = (tree, diff, _) =>
        {
            if (!pending) return;
            pending = false;
            if (!measuring) return;
            updates++;
            diffMs.Add(diff);
            treeMs.Add(tree);
        };

        CompositionTarget.Rendering += (_, _) =>
        {
            if (done) return;
            double now = wall.Elapsed.TotalSeconds;
            if (!measuring && now >= o.Warmup)
            {
                measuring = true;
                measureStart = now;
                changesAtStart = s_foregroundChanges;
                allocAtStart = GC.GetTotalAllocatedBytes();
                gen0AtStart = GC.CollectionCount(0);
            }
            if (measuring && now - measureStart >= o.Duration)
            {
                done = true;
                double elapsed = now - measureStart;
                diffMs.Sort();
                string json = string.Format(CultureInfo.InvariantCulture,
                    "{{\"label\":\"{0}\",\"brush\":\"{1}\",\"force\":\"{2}\",\"cells\":{3},\"probe\":{4},\"seconds\":{5:F3},\"updates\":{6},"
                    + "\"updatesPerSec\":{7:F3},\"avgDiffMs\":{8:F4},\"medianDiffMs\":{9:F4},\"avgTreeMs\":{10:F4},"
                    + "\"foregroundChangesPerUpdate\":{11:F2},\"allocBytesPerUpdate\":{12:F0},\"gen0\":{13}}}",
                    o.Label, o.Brush, o.Force, o.Cells, o.Probe ? "true" : "false", elapsed, updates,
                    updates / elapsed, diffMs.Count > 0 ? diffMs.Average() : 0, diffMs.Count > 0 ? diffMs[diffMs.Count / 2] : 0,
                    treeMs.Count > 0 ? treeMs.Average() : 0,
                    updates > 0 ? (s_foregroundChanges - changesAtStart) / (double)updates : 0,
                    updates > 0 ? (GC.GetTotalAllocatedBytes() - allocAtStart) / (double)updates : 0,
                    GC.CollectionCount(0) - gen0AtStart);
                File.AppendAllText(o.Out, json + Environment.NewLine);
                Application.Current.Exit();
                return;
            }
            if (pending) return;
            pending = true;
            setTick(++next);
        };
    }
}
