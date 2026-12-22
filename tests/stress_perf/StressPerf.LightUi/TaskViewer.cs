// Port of windows-rs crates/tests/libs/reactor_perf/src/tasks.rs (`--workload tasks`).
//
// A virtualized task list with a filter, a detail editor, a toolbar and a background status
// component. A driver replays SCRIPT once as warmup and then --cycles more times, sending one
// component message per 33 ms tick and waiting for the target component's commit
// before advancing. Rust components receive messages; here each message is the component's
// UseReducer dispatch, which runs the reducer at once and queues the render.

using System.Globalization;
using System.Text;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using static Microsoft.UI.Reactor.Factories;

namespace StressPerf.LightUi;

internal enum TaskAction { Select, Type, Status, Filter, ClearFilter, UpdateRow, Reverse, Close, Open }

internal static class TaskViewer
{
    public const string Title = "Reactor task viewer benchmark";
    public const double ClientWidthDip = 1100;
    public const double ClientHeightDip = 750;

    public static LightUiOptions Options { get; set; } = new();

    public static readonly TaskAction[] Script =
    [
        TaskAction.Select,
        TaskAction.Type,
        TaskAction.Type,
        TaskAction.Status,
        TaskAction.Filter,
        TaskAction.ClearFilter,
        TaskAction.UpdateRow,
        TaskAction.Reverse,
        TaskAction.Reverse,
        TaskAction.Close,
        TaskAction.Open,
        TaskAction.Status,
    ];

    public static readonly TaskAction[] ReportOrder =
    [
        TaskAction.Select, TaskAction.Type, TaskAction.Status, TaskAction.Filter, TaskAction.ClearFilter,
        TaskAction.UpdateRow, TaskAction.Reverse, TaskAction.Close, TaskAction.Open,
    ];

    /// <summary>The component whose commit ends an action: 0 workspace, 2 detail, 3 status.</summary>
    public static int Target(TaskAction action) => action switch
    {
        TaskAction.Type => 2,
        TaskAction.Status => 3,
        _ => 0,
    };

    // View counters: workspace, list, detail, status, row.
    public const int WorkspaceView = 0, ListView = 1, DetailView = 2, StatusView = 3, RowView = 4;

    public sealed record TaskItem(int Id, string Title, bool Done)
    {
        // The list's key, cached so the key selector does not format the id on every call.
        public string Key { get; } = Id.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>tasks.rs Model: the workspace's mutable data, changed in place by <see cref="Apply"/>.</summary>
    public sealed class Model
    {
        public List<TaskItem> Tasks { get; }
        public IReadOnlyList<TaskItem> Visible { get; private set; }
        public int Selected { get; private set; }
        public string Filter { get; private set; } = "";
        // Reactor's keyed list diffs keys itself, so nothing reads KeyRevision. It is kept so
        // Apply does the same work as the Rust model, which hands it to its VirtualSource.
        public ulong KeyRevision { get; private set; }
        public bool DetailOpen { get; private set; } = true;

        public Model(int count)
        {
            Tasks = new List<TaskItem>(count);
            for (int id = 0; id < count; id++)
                Tasks.Add(new TaskItem(id, "Task " + id.ToString(CultureInfo.InvariantCulture), false));
            Visible = Tasks.ToArray();
        }

        public void Apply(TaskAction action)
        {
            switch (action)
            {
                case TaskAction.Select: Selected = 1 - Selected; break;
                case TaskAction.Filter: Filter = "Task 1"; break;
                case TaskAction.ClearFilter: Filter = ""; break;
                case TaskAction.UpdateRow:
                    int index = Tasks.FindIndex(static t => t.Id == 0);
                    Tasks[index] = Tasks[index] with { Done = !Tasks[index].Done };
                    break;
                case TaskAction.Reverse: Tasks.Reverse(); break;
                case TaskAction.Close: DetailOpen = false; break;
                case TaskAction.Open: DetailOpen = true; break;
                default: throw new InvalidOperationException($"{action} is not a workspace message");
            }
            if (action is TaskAction.Filter or TaskAction.ClearFilter or TaskAction.UpdateRow or TaskAction.Reverse)
            {
                var visible = new List<TaskItem>();
                foreach (var task in Tasks)
                    if (task.Title.Contains(Filter, StringComparison.Ordinal))
                        visible.Add(task);
                if (!SameIds(Visible, visible))
                    KeyRevision++;
                Visible = visible;
            }
        }

        private static bool SameIds(IReadOnlyList<TaskItem> a, List<TaskItem> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
                if (a[i].Id != b[i].Id) return false;
            return true;
        }
    }

    // ── Measurement ──────────────────────────────────────────────────────────

    private sealed class Pending
    {
        public required TaskAction Action { get; init; }
        public required long Started { get; init; }
        public required long Bytes { get; init; }
        public required long[] Views { get; init; }
        public required bool Warmup { get; init; }
        public double AppMs { get; set; }
        public long AppBytes { get; set; }
        public bool EffectRan { get; set; }
        public (double Ms, long Bytes)? Committed { get; set; }
        public double? LayoutMs { get; set; }
    }

    private sealed record Sample(TaskAction Action, double CommitMs, double AppMs, long AppBytes, long Bytes, long[] Views, double? LayoutMs);

    /// <summary>tasks.rs Shared: the measurements plus each component's message sender.</summary>
    public sealed class Shared
    {
        public Action<TaskAction>? Root { get; set; }
        public Action<string>? Detail { get; set; }
        public Action? Status { get; set; }
        public long[] Views { get; } = new long[5];
        public int DetailMounts { get; set; }

        private Pending? _pending;
        private readonly List<Sample> _samples = [];
        private long? _lastFrame;
        private readonly List<double> _frameGaps = [];

        /// <summary>Brackets component work (reducer, render) the way tasks.rs's AppWork guard does.</summary>
        public AppWork Work() => new(this, Probe.Now(), Probe.Bytes());

        public readonly struct AppWork(Shared shared, long started, long bytes) : IDisposable
        {
            public void Dispose()
            {
                double ms = Probe.MsSince(started);
                long allocated = Probe.Bytes() - bytes;
                if (shared._pending is { Committed: null } pending)
                {
                    pending.AppMs += ms;
                    pending.AppBytes += allocated;
                }
            }
        }

        public void Begin(TaskAction action, bool warmup)
        {
            if (_pending is not null) throw new InvalidOperationException("an action is already pending");
            _pending = new Pending
            {
                Action = action,
                Started = Probe.Now(),
                Bytes = Probe.Bytes(),
                Views = (long[])Views.Clone(),
                Warmup = warmup,
            };
        }

        /// <summary>The target component's effect ran for the pending action (see <see cref="PassComplete"/>).</summary>
        public void Commit(int target)
        {
            if (_pending is { Committed: null } pending && Target(pending.Action) == target)
                pending.EffectRan = true;
        }

        /// <summary>
        /// Ends the interval at the end of the render pass whose effect matched. Reactor flushes a
        /// nested component's effects right after its Render(), before its output is reconciled
        /// onto WinUI (#1918), so stamping in the effect would stop the clock before the native
        /// property writes the Rust port's post-commit effect includes.
        /// </summary>
        public void PassComplete()
        {
            if (_pending is { Committed: null, EffectRan: true } pending)
            {
                pending.Committed = (Probe.MsSince(pending.Started), Probe.Bytes() - pending.Bytes);
                // Layout runs on a later frame, after an idle wait that would swamp it, so it is
                // forced here and timed on its own. It includes the rows the list realizes. The
                // second pass catches what LayoutUpdated handlers (which run inside the first)
                // invalidated, such as recycled containers parked after the realization.
                if (ReactorApp.PrimaryWindow?.NativeWindow.Content is UIElement root)
                {
                    long started = Probe.Now();
                    root.UpdateLayout();
                    root.UpdateLayout();
                    pending.LayoutMs = Probe.MsSince(started);
                }
            }
        }

        public bool Settle()
        {
            if (_pending is not { } pending) return true;
            if (pending.Committed is not { } committed)
            {
                if (Probe.MsSince(pending.Started) >= 5_000)
                    throw new InvalidOperationException($"script action did not commit: {pending.Action}");
                return false;
            }
            _pending = null;
            if (!pending.Warmup)
            {
                var views = new long[Views.Length];
                for (int i = 0; i < views.Length; i++) views[i] = Views[i] - pending.Views[i];
                _samples.Add(new Sample(pending.Action, committed.Ms, pending.AppMs, pending.AppBytes, committed.Bytes, views, pending.LayoutMs));
            }
            return true;
        }

        public void Dispatch(TaskAction action, int step)
        {
            switch (action)
            {
                case TaskAction.Type: (Detail ?? throw new InvalidOperationException("detail is not mounted"))("Draft " + step.ToString(CultureInfo.InvariantCulture)); break;
                case TaskAction.Status: (Status ?? throw new InvalidOperationException("status is not mounted"))(); break;
                default: (Root ?? throw new InvalidOperationException("workspace is not mounted"))(action); break;
            }
        }

        public void Rendered()
        {
            long now = Probe.Now();
            if (_pending is { Warmup: false } && _lastFrame is { } previous)
                _frameGaps.Add(global::System.Diagnostics.Stopwatch.GetElapsedTime(previous, now).TotalMilliseconds);
            _lastFrame = now;
        }

        public string Report(LightUiOptions options)
        {
            if (_samples.Count != options.Cycles * Script.Length)
                throw new InvalidOperationException($"expected {options.Cycles * Script.Length} samples, got {_samples.Count}");
            var inv = CultureInfo.InvariantCulture;
            var report = new StringBuilder();
            report.Append(inv, $"Task viewer: {options.Count} items, {options.Cycles} cycles, {_samples.Count} actions (one warmup cycle excluded)\n");
            report.Append("Commit = dispatch through the render pass in which the target's effect ran; excludes later layout/rendering.\n");
            report.Append("App = component reducer/render time and bytes within that interval.\n");
            report.Append("Bytes = managed bytes allocated on the UI thread through that effect; .NET has no allocation-call counter (calls n/a).\n");
            report.Append("Views = workspace/list/detail/status/row calls through the following timer tick.\n");
            report.Append("action       samples   median_ms      p95_ms  mean_app_ms   mean_bytes   app_bytes  mean_calls  mean_views\n");
            foreach (var action in ReportOrder)
            {
                var samples = _samples.Where(s => s.Action == action).ToList();
                var times = samples.Select(s => s.CommitMs).ToList();
                double count = samples.Count;
                var views = Enumerable.Range(0, Views.Length).Select(i => (samples.Sum(s => s.Views[i]) / count).ToString("0.0", inv));
                report.Append(inv, $"{action,-12} {samples.Count,7} {Probe.Percentile(times, 50),11:0.0000} {Probe.Percentile(times, 95),11:0.0000} {samples.Sum(s => s.AppMs) / count,12:0.0000} {samples.Sum(s => s.Bytes) / count,12:0} {samples.Sum(s => s.AppBytes) / count,11:0} {"n/a",11} [{string.Join(", ", views)}]\n");
            }
            // Its own section: Read-LightUiReport's column regex (shared with the Rust port) skips these rows.
            report.Append("Layout = forced UpdateLayout() passes right after the commit, timed on their own (Rust port n/a).\n");
            report.Append("layout       action        samples   median_ms      p95_ms  commit+layout_median_ms\n");
            foreach (var action in ReportOrder)
            {
                var samples = _samples.Where(s => s.Action == action && s.LayoutMs is not null).ToList();
                if (samples.Count == 0) continue;
                var layout = samples.Select(s => s.LayoutMs!.Value).ToList();
                var total = samples.Select(s => s.CommitMs + s.LayoutMs!.Value).ToList();
                report.Append(inv, $"layout       {action,-12} {samples.Count,8} {Probe.Percentile(layout, 50),11:0.0000} {Probe.Percentile(layout, 95),11:0.0000} {Probe.Percentile(total, 50),24:0.0000}\n");
            }
            if (_frameGaps.Count > 0)
            {
                var gaps = new List<double>(_frameGaps);
                report.Append(inv, $"Rendering callback gaps: {gaps.Count} samples, p95 {Probe.Percentile(gaps, 95):0.00} ms, max {Probe.Percentile(gaps, 100):0.00} ms (not presentation latency)\n");
            }
            var (_, workingSet) = StressPerf.Shared.ProcessMemory.Read();
            report.Append(inv, $"Detail mounts: {DetailMounts} (expected {options.Cycles + 2}); final working set: {workingSet / (1024.0 * 1024.0):0.0} MB\n");
            if (DetailMounts != options.Cycles + 2)
                throw new InvalidOperationException($"expected {options.Cycles + 2} detail mounts, got {DetailMounts}");
            return report.ToString();
        }
    }

    // ── Components ───────────────────────────────────────────────────────────

    public sealed class Workspace : Component
    {
        private Shared? _shared;
        private Model? _model;
        private Func<int, TaskAction, int>? _reduce;
        private Action? _reverse;

        public override Element Render()
        {
            var shared = _shared ??= new Shared();
            var model = _model ??= new Model(Options.Count);
            if (_shared.Root is null)
                ReactorApp.PrimaryWindow!.Host.OnRenderComplete = (_, _, _) => shared.PassComplete();
            // Rust's Workspace::update: apply the message to the model, bump the revision.
            var (revision, dispatch) = UseReducer(_reduce ??= (rev, action) =>
            {
                using var _ = shared.Work();
                model.Apply(action);
                return rev + 1;
            }, 0);
            shared.Root ??= dispatch;

            using var work = shared.Work();
            shared.Views[WorkspaceView]++;
            UseEffect(() => shared.Commit(0), revision);

            var selected = model.Tasks.Find(t => t.Id == model.Selected)!;
            return Grid([GridSize.Star(), GridSize.Star()], [GridSize.Auto, GridSize.Star(), GridSize.Auto],
                HStack(12,
                    TextBox(model.Filter, header: "Filter tasks").IsReadOnly().Width(240),
                    Button("Reverse", _reverse ??= () => dispatch(TaskAction.Reverse)).ToolTip("Reverse task order"),
                    TextBlock(model.Visible.Count.ToString(CultureInfo.InvariantCulture) + " tasks")
                ).Grid(row: 0, columnSpan: 2),
                Border(Component<TaskList, ListProps>(new ListProps(model.Visible, model.KeyRevision, model.Selected, shared)).WithKey("list"))
                    .Grid(row: 1),
                Border(model.DetailOpen
                        ? Component<Detail, DetailProps>(new DetailProps(selected, shared)).WithKey("detail")
                        : TextBlock("Detail closed"))
                    .Padding(12).Grid(row: 1, column: 1),
                Border(Component<Status, Shared>(shared).WithKey("status"))
                    .Grid(row: 2, columnSpan: 2),
                Component<Driver, Shared>(shared).WithKey("driver")
            ).Margin(12);
        }
    }

    public sealed record ListProps(IReadOnlyList<TaskItem> Tasks, ulong KeyRevision, int Selected, Shared Shared);

    public sealed class TaskList : Component<ListProps>
    {
        public override Element Render()
        {
            var props = Props;
            using var work = props.Shared.Work();
            props.Shared.Views[ListView]++;
            var shared = props.Shared;
            int selected = props.Selected;
            // WinUI ItemsRepeater (StackLayout) in a ScrollViewer, like the Rust port's
            // ScrollViewer + ItemsRepeater; ItemsRepeater's StackLayout has no spacing.
            return LazyVStack(props.Tasks, static t => t.Key,
                (task, _) => Component<TaskRow, RowProps>(new RowProps(task, task.Id == selected, shared))) with { Spacing = 0 };
        }
    }

    public sealed record RowProps(TaskItem Task, bool Selected, Shared Shared);

    public sealed class TaskRow : Component<RowProps>
    {
        public override Element Render()
        {
            var (task, selected, shared) = Props;
            using var work = shared.Work();
            shared.Views[RowView]++;
            return VStack(2,
                TextBlock(task.Title),
                TextBlock("#" + task.Id.ToString(CultureInfo.InvariantCulture) + " - " + (task.Done ? "done" : "open") + (selected ? " - selected" : ""))
            ).Margin(6);
        }
    }

    public sealed record DetailProps(TaskItem Task, Shared Shared);

    public sealed class Detail : Component<DetailProps>
    {
        private int _id = -1;
        private string _draft = "";
        private Func<int, string, int>? _reduce;

        public override Element Render()
        {
            var (task, shared) = Props;
            using var work = shared.Work();
            // Detail::update: replace the draft, bump the revision.
            var (revision, dispatch) = UseReducer(_reduce ??= (rev, draft) =>
            {
                using var _ = shared.Work();
                _draft = draft;
                return rev + 1;
            }, 0);
            if (_id < 0)
            {
                // Detail::create.
                shared.Detail = dispatch;
                shared.DetailMounts++;
                _id = task.Id;
                _draft = task.Title;
            }
            else if (_id != task.Id)
            {
                // Detail::input_changed: a new selection resets the local draft.
                _id = task.Id;
                _draft = task.Title;
            }
            shared.Views[DetailView]++;
            UseEffect(() => shared.Commit(2), revision);
            return VStack(12,
                TextBlock("Details for #" + task.Id.ToString(CultureInfo.InvariantCulture)),
                TextBox(_draft, dispatch, header: "Draft title"),
                TextBlock("Draft edits stay local until the selection changes."),
                Button("Save").IsEnabled(false));
        }
    }

    public sealed class Status : Component<Shared>
    {
        private Action? _send;

        public override Element Render()
        {
            var shared = Props;
            var (count, update) = UseReducer(0);
            shared.Status ??= _send ??= () =>
            {
                using var _ = shared.Work();
                update(static n => n + 1);
            };
            using var work = shared.Work();
            shared.Views[StatusView]++;
            UseEffect(() => shared.Commit(3), count);
            return HStack(12,
                TextBlock("Background sync: " + count.ToString(CultureInfo.InvariantCulture)),
                Progress(count % 100).Width(200));
        }
    }

    /// <summary>tasks.rs Driver: replays the script, one message per 33 ms tick.</summary>
    public sealed class Driver : Component<Shared>
    {
        public override Element Render()
        {
            var shared = Props;
            UseEffect(() =>
            {
                var options = Options;
                int step = 0;
                bool finished = false;
                EventHandler<object> rendered = (_, _) => shared.Rendered();
                CompositionTarget.Rendering += rendered;
                var timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
                timer.Interval = Probe.Tick;
                timer.IsRepeating = false;
                timer.Tick += (t, _) => Probe.Guard("tasks", () =>
                {
                    if (finished) return;
                    t.Start();
                    if (!shared.Settle()) return;
                    if (step == (options.Cycles + 1) * Script.Length)
                    {
                        finished = true;
                        t.Stop();
                        CompositionTarget.Rendering -= rendered;
                        File.WriteAllText(Probe.ReportPath("tasks"), shared.Report(options));
                        Probe.Exit();
                        return;
                    }
                    var action = Script[step % Script.Length];
                    shared.Begin(action, step < Script.Length);
                    shared.Dispatch(action, step);
                    step++;
                });
                timer.Start();
                return () =>
                {
                    timer.Stop();
                    CompositionTarget.Rendering -= rendered;
                };
            }, Array.Empty<object>());
            return Border(null).Width(0).Height(0);
        }
    }
}
